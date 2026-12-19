using System.Runtime.InteropServices;

namespace YandexMusicController.Services;

/// <summary>
/// Detects borderless / near-fullscreen foreground windows and resolves the monitor
/// containing the foreground application. Win32 monitor coordinates are physical pixels.
/// </summary>
public static class FullscreenDetect
{
    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hWnd, out Rect lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr hMonitor, ref MonitorInfo lpmi);

    private const uint MonitorDefaultToNearest = 2;
    private const int EdgeTolerancePx = 8;
    // Borderless games often leave a few pixels or sit on the work area, not the full monitor.
    private const double NearFullscreenCoverage = 0.88;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public int Width => Right - Left;
        public int Height => Bottom - Top;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int cbSize;
        public Rect rcMonitor;
        public Rect rcWork;
        public uint dwFlags;
    }

    /// <summary>
    /// True when the foreground window belongs to another process (typically a game).
    /// </summary>
    public static bool IsOtherAppForeground()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return false;
            var threadId = GetWindowThreadProcessId(hwnd, out var processId);
            return threadId != 0 && processId != (uint)Environment.ProcessId;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Gets physical-pixel bounds for the monitor containing the foreground window.
    /// Returns null when the foreground window belongs to this application or Win32
    /// cannot resolve it.
    /// </summary>
    public static (int Left, int Top, int Right, int Bottom)? GetForegroundMonitorBounds()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return null;

            var threadId = GetWindowThreadProcessId(hwnd, out var processId);
            if (threadId == 0 || processId == (uint)Environment.ProcessId) return null;

            if (!TryGetMonitorRect(hwnd, out var monitorRect)) return null;
            return (monitorRect.Left, monitorRect.Top, monitorRect.Right, monitorRect.Bottom);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Gets monitor bounds when the foreground window belongs to another process and
    /// covers (almost) the entire monitor or work area — typical borderless fullscreen.
    /// </summary>
    public static (int Left, int Top, int Right, int Bottom)? GetForegroundFullscreenBounds()
    {
        try
        {
            var hwnd = GetForegroundWindow();
            if (hwnd == IntPtr.Zero) return null;

            var threadId = GetWindowThreadProcessId(hwnd, out var processId);
            if (threadId == 0 || processId == (uint)Environment.ProcessId) return null;
            if (!GetWindowRect(hwnd, out var windowRect)) return null;
            if (!TryGetMonitorInfo(hwnd, out var info)) return null;

            var monitorRect = info.rcMonitor;
            var workRect = info.rcWork;

            var exactMonitor =
                Math.Abs(windowRect.Left - monitorRect.Left) <= EdgeTolerancePx &&
                Math.Abs(windowRect.Top - monitorRect.Top) <= EdgeTolerancePx &&
                Math.Abs(windowRect.Right - monitorRect.Right) <= EdgeTolerancePx &&
                Math.Abs(windowRect.Bottom - monitorRect.Bottom) <= EdgeTolerancePx;

            var exactWork =
                Math.Abs(windowRect.Left - workRect.Left) <= EdgeTolerancePx &&
                Math.Abs(windowRect.Top - workRect.Top) <= EdgeTolerancePx &&
                Math.Abs(windowRect.Right - workRect.Right) <= EdgeTolerancePx &&
                Math.Abs(windowRect.Bottom - workRect.Bottom) <= EdgeTolerancePx;

            if (exactMonitor || exactWork)
                return (monitorRect.Left, monitorRect.Top, monitorRect.Right, monitorRect.Bottom);

            // Near-fullscreen by area coverage (handles slight offsets / non-integer DPI sizes).
            double monitorArea = Math.Max(1.0, (double)monitorRect.Width * monitorRect.Height);
            double workArea = Math.Max(1.0, (double)workRect.Width * workRect.Height);
            double windowArea = Math.Max(0.0, (double)windowRect.Width * windowRect.Height);

            if (windowArea / monitorArea >= NearFullscreenCoverage ||
                windowArea / workArea >= NearFullscreenCoverage)
            {
                return (monitorRect.Left, monitorRect.Top, monitorRect.Right, monitorRect.Bottom);
            }

            return null;
        }
        catch
        {
            return null;
        }
    }

    private static bool TryGetMonitorRect(IntPtr hwnd, out Rect rect)
    {
        rect = default;
        if (!TryGetMonitorInfo(hwnd, out var info)) return false;
        rect = info.rcMonitor;
        return rect.Right > rect.Left && rect.Bottom > rect.Top;
    }

    private static bool TryGetMonitorInfo(IntPtr hwnd, out MonitorInfo info)
    {
        info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero) return false;
        return GetMonitorInfo(monitor, ref info);
    }

    public static bool IsForegroundFullscreen() => GetForegroundFullscreenBounds() is not null;
}
