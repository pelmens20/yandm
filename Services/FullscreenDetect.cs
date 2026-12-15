using System.Runtime.InteropServices;

namespace YandexMusicController.Services;

/// <summary>
/// Detects borderless fullscreen foreground windows and resolves the monitor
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
    private const int EdgeTolerancePx = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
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
    /// Gets physical-pixel bounds for the monitor containing the foreground window.
    /// Returns null when the foreground window belongs to this application or Win32
    /// cannot resolve it. This method intentionally works for ordinary foreground
    /// applications too, so notifications follow the display currently in use.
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
    /// Gets monitor bounds only when the foreground window belongs to another
    /// process and covers the entire monitor (borderless fullscreen).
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
            if (!TryGetMonitorRect(hwnd, out var monitorRect)) return null;

            var matchesMonitor =
                Math.Abs(windowRect.Left - monitorRect.Left) <= EdgeTolerancePx &&
                Math.Abs(windowRect.Top - monitorRect.Top) <= EdgeTolerancePx &&
                Math.Abs(windowRect.Right - monitorRect.Right) <= EdgeTolerancePx &&
                Math.Abs(windowRect.Bottom - monitorRect.Bottom) <= EdgeTolerancePx;

            if (!matchesMonitor) return null;

            return (monitorRect.Left, monitorRect.Top, monitorRect.Right, monitorRect.Bottom);
        }
        catch
        {
            // Detection is best-effort and must never block playback/history updates.
            return null;
        }
    }

    private static bool TryGetMonitorRect(IntPtr hwnd, out Rect rect)
    {
        rect = default;
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero) return false;

        var info = new MonitorInfo { cbSize = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return false;

        rect = info.rcMonitor;
        return rect.Right > rect.Left && rect.Bottom > rect.Top;
    }

    public static bool IsForegroundFullscreen() => GetForegroundFullscreenBounds() is not null;
}
