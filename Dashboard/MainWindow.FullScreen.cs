using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace CyberCenterDashboard;

public partial class MainWindow
{
    private const uint MonitorDefaultToNearest = 2;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    private WindowState? previousWindowState;
    private Rect previousWindowBounds;

    private void SetFullScreen(bool enabled)
    {
        if (enabled)
        {
            if (previousWindowState is not null)
                return;

            var handle = new WindowInteropHelper(this).Handle;
            var monitor = MonitorFromWindow(handle, MonitorDefaultToNearest);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            var hasMonitor = GetMonitorInfo(monitor, ref info);

            previousWindowState = WindowState;
            previousWindowBounds = RestoreBounds;
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            var bounds = info.Monitor;
            if (!hasMonitor || !SetWindowPos(handle, IntPtr.Zero, bounds.Left, bounds.Top,
                bounds.Right - bounds.Left, bounds.Bottom - bounds.Top, SwpNoZOrder | SwpNoActivate))
                WindowState = WindowState.Maximized;

            Root.Margin = new Thickness(0);
            FullScreenButton.Content = "Exit full screen";
        }
        else if (previousWindowState is { } state)
        {
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            if (!previousWindowBounds.IsEmpty)
            {
                Left = previousWindowBounds.Left;
                Top = previousWindowBounds.Top;
                Width = previousWindowBounds.Width;
                Height = previousWindowBounds.Height;
            }
            WindowState = state;
            previousWindowState = null;
            Root.Margin = new Thickness(18, 12, 18, 12);
            FullScreenButton.Content = "Full screen";
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PixelRect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public PixelRect Monitor;
        public PixelRect WorkArea;
        public uint Flags;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr insertAfter, int left, int top,
        int width, int height, uint flags);
}
