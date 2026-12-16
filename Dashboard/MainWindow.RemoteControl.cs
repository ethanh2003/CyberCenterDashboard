using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CyberCenterDashboard;

public partial class MainWindow
{
    private RemoteInput? remoteInput;
    private bool liveReady;
    private bool controlling;
    private int buttons;
    private long lastMove;

    private void ChangeControl(object sender, RoutedEventArgs args)
    {
        if (controlling)
        {
            StopControl();
            return;
        }
        if (!liveReady || liveTile is not { } tile)
            return;
        ControlPromptText.Text = $"Send your keyboard and mouse input to {tile.Label}?";
        ControlPrompt.Visibility = Visibility.Visible;
        CancelControlButton.Focus();
    }

    private void ConfirmControl(object sender, RoutedEventArgs args)
    {
        if (ControlPrompt.Visibility != Visibility.Visible)
            return;
        DismissControlPrompt();
        if (!liveReady || remoteInput is not { } input || closing)
            return;

        controlling = input.Send(RemoteCommand.Enable);
        SetControlDisplay();
        if (controlling)
            LiveSurface.Focus();
    }

    private void CancelControl(object sender, RoutedEventArgs args)
    {
        DismissControlPrompt();
        ControlButton.Focus();
    }

    private void DismissControlPrompt() => ControlPrompt.Visibility = Visibility.Collapsed;

    private void StopControl()
    {
        DismissControlPrompt();
        if (!controlling)
            return;
        controlling = false;
        remoteInput?.Send(RemoteCommand.Disable);
        ClearPointer();
        SetControlDisplay();
    }

    private void SetControlDisplay()
    {
        ControlButton.IsEnabled = liveReady;
        ControlButton.Content = controlling ? "Stop control" : "Take control";
        LiveSurface.Cursor = controlling ? Cursors.Cross : Cursors.Arrow;
        LiveTitle.Foreground = controlling ? Brushes.Khaki : Foreground;
        if (liveReady)
            UpdateLive(controlling ? "Live · Controlling" : "Live · View only");
    }

    private void OnDeactivated(object? sender, EventArgs args) => StopControl();

    private void ClearPointer()
    {
        buttons = 0;
        if (Mouse.Captured == LiveSurface)
            Mouse.Capture(null);
    }

    private void OnSurfaceLostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs args)
    {
        if (!controlling)
            return;
        remoteInput?.Send(RemoteCommand.Reset);
        ClearPointer();
    }

    private void SendRemoteKey(KeyEventArgs args, bool down)
    {
        if (!controlling || !LiveSurface.IsKeyboardFocused)
            return;
        var key = args.Key == Key.System ? args.SystemKey : args.Key;
        var code = RemoteKey.Translate(key);
        if (code != 0)
            remoteInput?.Send(RemoteCommand.Key, code, down ? 1 : 0);
        args.Handled = true;
    }

    private void OnPreviewKeyUp(object sender, KeyEventArgs args)
    {
        if (args.Key is not (Key.F11 or Key.Escape))
            SendRemoteKey(args, down: false);
    }

    private void OnRemoteMove(object sender, MouseEventArgs args)
    {
        if (!controlling || !LiveSurface.IsKeyboardFocused ||
            Stopwatch.GetElapsedTime(lastMove) < TimeSpan.FromMilliseconds(16))
            return;

        if (TryGetRemotePoint(args.GetPosition(LiveSurface), buttons != 0, out var x, out var y))
        {
            lastMove = Stopwatch.GetTimestamp();
            remoteInput?.Send(RemoteCommand.Pointer, x, y, buttons);
            args.Handled = true;
        }
    }

    private void OnRemoteDown(object sender, MouseButtonEventArgs args) => SendRemoteButton(args, down: true);

    private void OnRemoteUp(object sender, MouseButtonEventArgs args) => SendRemoteButton(args, down: false);

    private void SendRemoteButton(MouseButtonEventArgs args, bool down)
    {
        if (!controlling || !TryGetRemotePoint(args.GetPosition(LiveSurface), buttons != 0, out var x, out var y))
            return;

        var bit = args.ChangedButton switch
        {
            MouseButton.Left => 1,
            MouseButton.Middle => 2,
            MouseButton.Right => 4,
            _ => 0
        };
        if (bit == 0)
            return;

        if (down)
        {
            LiveSurface.Focus();
            LiveSurface.CaptureMouse();
            buttons |= bit;
        }
        else
        {
            buttons &= ~bit;
        }

        remoteInput?.Send(RemoteCommand.Pointer, x, y, buttons);
        if (buttons == 0)
            ClearPointer();
        args.Handled = true;
    }

    private void OnRemoteWheel(object sender, MouseWheelEventArgs args)
    {
        if (!controlling || args.Delta == 0 ||
            !TryGetRemotePoint(args.GetPosition(LiveSurface), false, out var x, out var y))
            return;
        var steps = Math.Clamp(Math.Abs(args.Delta / Mouse.MouseWheelDeltaForOneLine), 1, 10);
        for (var step = 0; step < steps; step++)
            remoteInput?.Send(RemoteCommand.Wheel, x, y, args.Delta > 0 ? 1 : 0);
        args.Handled = true;
    }

    private bool TryGetRemotePoint(Point point, bool clamp, out int x, out int y)
    {
        x = y = 0;
        if (LiveImage.Source is not BitmapSource frame)
            return false;
        var scale = Math.Min(LiveSurface.ActualWidth / frame.PixelWidth, LiveSurface.ActualHeight / frame.PixelHeight);
        if (scale <= 0)
            return false;
        var left = (LiveSurface.ActualWidth - frame.PixelWidth * scale) / 2;
        var top = (LiveSurface.ActualHeight - frame.PixelHeight * scale) / 2;
        var remoteX = (point.X - left) / scale;
        var remoteY = (point.Y - top) / scale;
        if (!clamp && (remoteX < 0 || remoteX >= frame.PixelWidth || remoteY < 0 || remoteY >= frame.PixelHeight))
            return false;
        x = Math.Clamp((int)remoteX, 0, frame.PixelWidth - 1);
        y = Math.Clamp((int)remoteY, 0, frame.PixelHeight - 1);
        return true;
    }
}
