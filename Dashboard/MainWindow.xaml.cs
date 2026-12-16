using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace CyberCenterDashboard;

public partial class MainWindow : Window
{
    private long period = 30_000;
    private const int PreviewConnections = 8;
    private const long WorkstationInfoInterval = 60_000;
    private readonly CancellationTokenSource stopMonitoring = new();
    private Dictionary<string, Tile> managedTiles = new(StringComparer.OrdinalIgnoreCase);
    private Task? managementTask;
    private PatronIssueSource? issueSource;
    private long nextManagementCheck;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private Tile[] tiles = [];
    private Tile? liveTile;
    private CancellationTokenSource? liveCancellation;
    private Task? liveTask;
    private bool navigating;
    private bool closing;
    private bool readyToClose;

    public MainWindow()
    {
        InitializeComponent();

        Loaded += Start;
    }

    private void Start(object sender, RoutedEventArgs args)
    {
        Loaded -= Start;
        try
        {
            var roster = Roster.Load(Path.Combine(AppContext.BaseDirectory, "roster.json"));
            issueSource = PatronIssueSource.Load();
            var arguments = Environment.GetCommandLineArgs().Skip(1).ToArray();
            var pilot = arguments.Length > 0;
            if (pilot && (arguments.Length != 3 || arguments[0] != "--pilot" ||
                !roster.Any(station => station.Label.Equals(arguments[1], StringComparison.OrdinalIgnoreCase)) ||
                arguments[2].Equals(arguments[1], StringComparison.OrdinalIgnoreCase) ||
                !roster.Any(station => station.Label.Equals(arguments[2], StringComparison.OrdinalIgnoreCase))))
                throw new InvalidDataException("Use --pilot followed by two different workstation labels from the roster.");
            var pilotLabels = arguments.Skip(1).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var now = clock.ElapsedMilliseconds;
            tiles = roster.Select(station =>
                new Tile(station, !pilot || pilotLabels.Contains(station.Label), now)).ToArray();
            managedTiles = tiles.Where(tile => tile.Enabled)
                .ToDictionary(tile => tile.Workstation.Hostname, StringComparer.OrdinalIgnoreCase);
            PilotLabel.Visibility = pilot ? Visibility.Visible : Visibility.Collapsed;
            Tiles.ItemsSource = tiles;
            ResizeTiles();
            timer.Tick += (_, _) => Schedule();
            timer.Start();
            Schedule();
        }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException or UnauthorizedAccessException)
        {
            var message = error is InvalidDataException ? error.Message : "Check that roster.json is present and valid.";
            MessageBox.Show(this, message, "Dashboard setup", MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
        }
    }

    private void ViewportChanged(object sender, SizeChangedEventArgs args) => ResizeTiles();

    private void ResizeTiles()
    {
        var columns = GridViewport.ActualWidth >= 900 ? 5 : 4;
        var rows = (tiles.Length + columns - 1) / columns;
        Tiles.Tag = columns;
        Tiles.Height = Math.Max(GridViewport.ActualHeight, rows * 98);
    }

    private void UpdateOverview()
    {
        var ready = tiles.Count(tile => tile.IsReady);
        var enabled = tiles.Count(tile => tile.Enabled);
        var refreshing = tiles.Count(tile => tile.Attempt is not null);
        var text = $"{ready} of {enabled} ready";
        if (refreshing > 0)
            text += $"  ·  {refreshing} refreshing";
        if (Overview.Text != text)
            Overview.Text = text;
    }
    private void ScheduleWorkstationInfo(long now)
    {
        if (now < nextManagementCheck || managementTask is { IsCompleted: false })
            return;

        nextManagementCheck = now + WorkstationInfoInterval;
        managementTask = Task.Run(RefreshManagement);
    }

    private async Task RefreshManagement()
    {
        var token = stopMonitoring.Token;
        var source = issueSource;
        await WorkstationMonitor.Read(managedTiles.Keys.ToArray(), info =>
            Dispatcher.InvokeAsync(() =>
            {
                if (!closing)
                    managedTiles[info.Hostname].UpdateInfo(info, source);
            }, DispatcherPriority.Background).Task, token);

        if (source is null || token.IsCancellationRequested)
            return;

        var requests = await Dispatcher.InvokeAsync(() => managedTiles.Values
            .Select(tile => (Tile: tile, Login: tile.UncheckedPatron))
            .Where(request => request.Login is not null)
            .ToLookup(request => request.Login!.UserId, StringComparer.OrdinalIgnoreCase));
        if (requests.Count == 0)
            return;

        await source.ReadFlags(requests.Select(request => request.Key).ToArray(), result =>
            Dispatcher.InvokeAsync(() =>
            {
                if (!closing)
                    foreach (var request in requests[result.UserId])
                        request.Tile.SetPriorIssue(request.Login!, result.HasPriorIssue);
            }, DispatcherPriority.Background).Task, token);
    }

    private void RefreshRateChanged(object sender, SelectionChangedEventArgs args)
    {
        if (RefreshRate?.SelectedItem is not ComboBoxItem { Tag: string seconds } ||
            !int.TryParse(seconds, out var interval))
            return;
        var newPeriod = interval * 1000L;
        var now = clock.ElapsedMilliseconds;
        foreach (var tile in tiles.Where(tile => tile.NextAttempt > now))
            tile.NextAttempt = Math.Max(now, tile.NextAttempt + newPeriod - period);
        period = newPeriod;
    }

    private void RefreshNow(object sender, RoutedEventArgs args)
    {
        var now = clock.ElapsedMilliseconds;
        foreach (var tile in tiles.Where(tile => tile.Enabled && tile != liveTile && tile.Attempt is null))
            tile.NextAttempt = now;
        if (managementTask is not { IsCompleted: false })
            nextManagementCheck = now;
        Schedule();
    }

    private void Schedule()
    {
        if (closing)
            return;

        var now = clock.ElapsedMilliseconds;
        var slots = PreviewConnections - tiles.Count(tile => tile.Attempt is not null);
        foreach (var tile in tiles)
            tile.CheckStaleness();

        foreach (var tile in tiles.OrderBy(tile => tile.NextAttempt))
        {
            if (slots <= 0 || tile.NextAttempt > now)
                break;
            if (!tile.Enabled || tile.Attempt is not null || tile == liveTile)
                continue;

            tile.NextAttempt = now + period;
            tile.Cancellation = new();
            tile.Attempt = Capture(tile, tile.Cancellation.Token);
            slots--;
        }
        UpdateOverview();
        ScheduleWorkstationInfo(now);
    }

    private async Task Capture(Tile tile, CancellationToken token)
    {
        // Let the scheduler register the attempt before the helper can complete.
        await Task.Yield();
        System.Windows.Media.Imaging.BitmapSource? snapshot = null;
        try
        {
            var result = await Task.Run(() => ViewerSession.Run(tile.Workstation, false, frame =>
            {
                snapshot = frame;
                return Task.CompletedTask;
            }, token));
            if (!token.IsCancellationRequested)
                tile.Update(result, result == SessionResult.Success ? snapshot : null);
        }
        finally
        {
            tile.Cancellation?.Dispose();
            tile.Cancellation = null;
            tile.Attempt = null;
        }
    }

    private async void OpenTile(object sender, RoutedEventArgs args)
    {
        if (closing || navigating || liveTile is not null ||
            ((Button)sender).DataContext is not Tile { CanOpen: true } tile)
            return;
        navigating = true;
        liveTile = tile;
        GridViewport.Visibility = Visibility.Collapsed;
        LivePanel.DataContext = tile;
        LivePanel.Visibility = Visibility.Visible;
        GridHeader.Visibility = Visibility.Collapsed;
        BackButton.IsEnabled = false;
        SetFullScreen(true);
        UpdateLive("Connecting");
        tile.Cancellation?.Cancel();
        if (tile.Attempt is { } attempt)
            await attempt;
        navigating = false;
        if (!closing)
            BeginLive();
    }

    private void ToggleFullScreen(object sender, RoutedEventArgs args) =>
        SetFullScreen(previousWindowState is null);

    private void OnPreviewKeyDown(object sender, KeyEventArgs args)
    {
        if (liveTile is null)
            return;

        if (ControlPrompt.Visibility == Visibility.Visible)
        {
            if (args.Key == Key.Escape)
            {
                CancelControl(sender, args);
                args.Handled = true;
            }
            return;
        }
        if (args.Key == Key.Escape && controlling)
        {
            StopControl();
            args.Handled = true;
        }
        else if (args.Key == Key.Escape && previousWindowState is not null)
        {
            SetFullScreen(false);
            args.Handled = true;
        }
        else if (args.Key == Key.F11)
        {
            ToggleFullScreen(sender, args);
            args.Handled = true;
        }
        else
        {
            SendRemoteKey(args, down: true);
        }
    }

    private void BeginLive()
    {
        var tile = liveTile!;
        liveCancellation?.Dispose();
        remoteInput?.Dispose();
        liveCancellation = new();
        remoteInput = new();
        liveReady = false;
        SetControlDisplay();
        BackButton.IsEnabled = true;
        RetryButton.Visibility = Visibility.Collapsed;
        UpdateLive("Connecting");
        liveTask = ShowLive(tile, remoteInput, liveCancellation.Token);
    }

    private async Task ShowLive(Tile tile, RemoteInput input, CancellationToken token)
    {
        var result = await Task.Run(() => ViewerSession.Run(tile.Workstation, true, frame =>
            Dispatcher.InvokeAsync(() =>
            {
                if (token.IsCancellationRequested)
                    return;
                LiveImage.Source = frame;
                if (!liveReady)
                {
                    liveReady = true;
                    SetControlDisplay();
                }
            }, DispatcherPriority.Background, token).Task, token, input));

        if (token.IsCancellationRequested)
            return;
        liveReady = false;
        StopControl();
        SetControlDisplay();
        LiveImage.Source = null;
        tile.Update(result);
        UpdateLive(ConnectionStatus.Detail(result));
        RetryButton.Visibility = Visibility.Visible;
    }

    private void UpdateLive(string status) => LiveTitle.Text = $"{liveTile!.Label}  ·  {status}";

    private void RetryLive(object sender, RoutedEventArgs args)
    {
        if (!closing && !navigating && liveTask is { IsCompleted: true })
            BeginLive();
    }

    private async void BackToGrid(object sender, RoutedEventArgs args)
    {
        if (closing || navigating || liveTile is not { } tile)
            return;
        navigating = true;
        liveReady = false;
        StopControl();
        SetControlDisplay();
        BackButton.IsEnabled = false;
        RetryButton.Visibility = Visibility.Collapsed;
        liveCancellation?.Cancel();
        if (liveTask is { } task)
            await task;
        liveCancellation?.Dispose();
        liveCancellation = null;
        remoteInput?.Dispose();
        remoteInput = null;
        liveTask = null;
        liveTile = null;
        LiveImage.Source = null;
        tile.Update(SessionResult.Waiting);
        tile.NextAttempt = clock.ElapsedMilliseconds;
        LivePanel.Visibility = Visibility.Collapsed;
        LivePanel.DataContext = null;
        GridViewport.Visibility = Visibility.Visible;
        GridHeader.Visibility = Visibility.Visible;
        SetFullScreen(false);
        navigating = false;
        Schedule();
    }

    private async void OnClosing(object? sender, CancelEventArgs args)
    {
        if (readyToClose)
            return;
        args.Cancel = true;
        if (closing)
            return;

        closing = true;
        StopControl();
        IsEnabled = false;
        timer.Stop();
        stopMonitoring.Cancel();
        liveCancellation?.Cancel();
        foreach (var tile in tiles)
            tile.Cancellation?.Cancel();

        await Task.WhenAll(tiles.Select(tile => tile.Attempt ?? Task.CompletedTask)
            .Append(liveTask ?? Task.CompletedTask)
            .Append(managementTask ?? Task.CompletedTask));
        await Dispatcher.Yield();
        stopMonitoring.Dispose();
        liveCancellation?.Dispose();
        remoteInput?.Dispose();
        readyToClose = true;
        Close();
    }
}
