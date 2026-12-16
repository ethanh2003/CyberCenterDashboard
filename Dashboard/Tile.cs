using System.ComponentModel;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CyberCenterDashboard;

public sealed class Tile(Workstation workstation, bool enabled, long nextAttempt) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Label => Workstation.Label;
    public bool CanOpen => Enabled && Preview is not null && Result == SessionResult.Success;
    public BitmapSource? Preview { get; private set; }
    public string Status => !Enabled ? "Pilot paused" :
        IsStale && Result == SessionResult.Success ? "Stale" : ConnectionStatus.Name(Result);
    public bool HasPriorIssue => priorIssue == true;
    public string UserText => !Enabled ? "" : Info?.UserText ?? "Checking sign-in…";
    public string HoverText
    {
        get
        {
            if (!Enabled)
                return $"{Label}\nThis workstation is outside the current pilot.";

            var preview = $"{Label}  ·  Preview {Status.ToLowerInvariant()}\n{ConnectionStatus.Detail(Result)}";
            if (LastSuccess is { } last)
                preview += $"\nLast preview  {last.ToLocalTime():g}";

            if (HasPriorIssue)
                preview += "\nPrior issue on file";
            else if (CurrentPatron is not null)
                preview += priorIssue is false ? "\nNo prior issue on file" : "\nPrior issue status unknown";

            return preview + "\n\n" + (Info?.FormatDetails() ?? "Checking workstation details…");
        }
    }
    public string Refreshed => LastSuccess is { } last
        ? $"Last {last.ToLocalTime():HH:mm:ss}" + (IsStale && Result != SessionResult.Success ? " · stale" : "")
        : "";
    public Brush StatusColor => !Enabled ? Brushes.LightSlateGray :
        IsStale || Result == SessionResult.Unsupported ? Brushes.Khaki :
        Result == SessionResult.Success ? Brushes.PaleGreen :
        Result is SessionResult.Unavailable or SessionResult.Timeout ? Brushes.LightSalmon :
        Brushes.LightSteelBlue;
    private WorkstationInfo? Info { get; set; }
    private PatronLogin? CurrentPatron { get; set; }
    private bool? priorIssue;
    internal PatronLogin? UncheckedPatron => priorIssue is null ? CurrentPatron : null;
    internal Workstation Workstation { get; } = workstation;
    internal bool Enabled { get; } = enabled;
    internal long NextAttempt { get; set; } = nextAttempt;
    internal Task? Attempt { get; set; }
    internal CancellationTokenSource? Cancellation { get; set; }
    internal DateTimeOffset? LastSuccess { get; private set; }
    internal SessionResult Result { get; private set; } = SessionResult.Waiting;
    private bool reportedStale;
    internal bool IsReady => CanOpen && !IsStale;
    private bool IsStale => LastSuccess is { } last && DateTimeOffset.UtcNow - last > TimeSpan.FromMinutes(2);

    internal void Update(SessionResult result, BitmapSource? frame = null)
    {
        Result = result;
        Preview = frame;
        if (frame is not null)
            LastSuccess = DateTimeOffset.UtcNow;
        Notify(IsStale);
    }

    internal void UpdateInfo(WorkstationInfo info, PatronIssueSource? source)
    {
        Info = info;
        var userId = info.ConsoleKnown ? source?.GetUserId(info.Username)?.ToUpperInvariant() : null;
        var previous = CurrentPatron;
        PatronLogin? login = null;
        if (userId is not null)
        {
            var sameUser = previous?.UserId == userId;
            login = new PatronLogin(userId, info.SessionId ?? (sameUser ? previous?.SessionId : null),
                info.SignIn ?? (sameUser ? previous?.SignIn : null));
        }
        if (login != previous)
        {
            CurrentPatron = login;
            priorIssue = null;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasPriorIssue)));
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(UserText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HoverText)));
    }

    internal void SetPriorIssue(PatronLogin login, bool hasPriorIssue)
    {
        if (CurrentPatron != login)
            return;

        priorIssue = hasPriorIssue;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasPriorIssue)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HoverText)));
    }

    internal void CheckStaleness()
    {
        var stale = IsStale;
        if (reportedStale != stale)
            Notify(stale);
    }

    private void Notify(bool stale)
    {
        reportedStale = stale;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
    }
}
