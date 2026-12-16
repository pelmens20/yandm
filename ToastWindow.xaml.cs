using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using YandexMusicController.Services;

namespace YandexMusicController;

/// <summary>
/// Non-activating track toast intended to remain visible above normal desktop
/// windows and borderless-fullscreen games. WPF owns the window show/hide
/// lifecycle; Win32 is used only for topmost ordering and monitor placement.
/// </summary>
public partial class ToastWindow : Window
{
    private static ToastWindow? _current;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _topmostTimer;
    private long _displayVersion;
    private int _lastTopmostError;

    private const int GwlExstyle = -20;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTransparent = 0x00000020;

    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private static readonly IntPtr HwndTopMost = new(-1);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr hWndInsertAfter,
        int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hWnd);

    public ToastWindow()
    {
        InitializeComponent();
        ShowActivated = false;
        Focusable = false;
        IsHitTestVisible = false;
        Topmost = true;

        SourceInitialized += (_, _) => ApplyOverlayStyles();

        _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _topmostTimer.Tick += (_, _) => ForceTopmost();

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            _topmostTimer.Stop();
            FadeOutAndHide(_displayVersion);
        };
    }

    private IntPtr Handle
    {
        get
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd != IntPtr.Zero) return hwnd;

            var helper = new WindowInteropHelper(this);
            helper.EnsureHandle();
            return helper.Handle;
        }
    }

    private void ApplyOverlayStyles()
    {
        var hwnd = Handle;
        if (hwnd == IntPtr.Zero) return;

        // AllowsTransparency already makes this WPF window layered. Do not
        // force WS_EX_LAYERED manually; only add non-activation/tool-window
        // behaviour and click-through so game input is never intercepted.
        var exStyle = GetWindowLong(hwnd, GwlExstyle);
        var required = exStyle | WsExNoActivate | WsExToolWindow | WsExTransparent;
        if (required != exStyle)
            SetWindowLong(hwnd, GwlExstyle, required);

        Topmost = true;
        ForceTopmost();
    }

    private void ForceTopmost()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            var success = SetWindowPos(
                hwnd,
                HwndTopMost,
                0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder | SwpShowWindow);

            if (success)
            {
                _lastTopmostError = 0;
                return;
            }

            var error = Marshal.GetLastWin32Error();
            if (error != _lastTopmostError)
            {
                _lastTopmostError = error;
                LogService.Warn($"Toast HWND_TOPMOST update failed (Win32 error {error}).");
            }
        }
        catch (Exception ex)
        {
            LogService.Error("Toast topmost update failed.", ex);
        }
    }

    public static void ShowTrack(string title, string artist)
    {
        try
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null)
            {
                LogService.Warn("Track toast skipped: WPF dispatcher is unavailable.");
                return;
            }

            Action show = () => ShowTrackOnUiThread(title, artist);
            if (dispatcher.CheckAccess())
                show();
            else
                dispatcher.BeginInvoke(DispatcherPriority.Normal, show);
        }
        catch (Exception ex)
        {
            LogService.Error("Track toast dispatch failed.", ex);
        }
    }

    private static void ShowTrackOnUiThread(string title, string artist)
    {
        try
        {
            _current ??= new ToastWindow();
            var toast = _current;

            // A generation number prevents an older fade-out animation from
            // hiding a newer notification when tracks change rapidly.
            toast._displayVersion++;
            toast._hideTimer.Stop();

            toast.TitleText.Text = string.IsNullOrWhiteSpace(title) ? "Неизвестный трек" : title;
            toast.ArtistText.Text = string.IsNullOrWhiteSpace(artist) ? "Исполнитель не указан" : artist;

            // Important: use WPF Window.Show() so its internal visibility
            // and lifetime state stay synchronized with the native window.
            if (!toast.IsVisible)
                toast.Show();

            toast.Topmost = true;
            toast.ApplyOverlayStyles();
            toast.UpdateLayout();
            PlaceTopRight(toast);
            toast.ForceTopmost();
            toast.FadeIn();

            toast._topmostTimer.Start();
            toast._hideTimer.Start();
            LogService.Info("Track toast displayed using the WPF window lifecycle.");
        }
        catch (Exception ex)
        {
            LogService.Error("Track toast could not be displayed.", ex);
        }
    }

    private static void PlaceTopRight(ToastWindow toast)
    {
        toast.UpdateLayout();
        var hwnd = new WindowInteropHelper(toast).Handle;

        // Prefer a confirmed borderless-fullscreen game. Otherwise follow the
        // foreground application's monitor (also supports negative monitor X/Y).
        var monitor = FullscreenDetect.GetForegroundFullscreenBounds()
                      ?? FullscreenDetect.GetForegroundMonitorBounds();

        if (monitor is { } bounds && hwnd != IntPtr.Zero)
        {
            var dpi = GetDpiForWindow(hwnd);
            var scale = dpi > 0 ? dpi / 96.0 : 1.0;
            var margin = (int)Math.Ceiling(16 * scale);
            var toastWidth = toast.ActualWidth > 50 ? toast.ActualWidth : 320;
            var widthPx = (int)Math.Ceiling(toastWidth * scale);
            var x = Math.Max(bounds.Left + margin, bounds.Right - widthPx - margin);
            var y = bounds.Top + margin;

            if (SetWindowPos(hwnd, HwndTopMost, x, y, 0, 0,
                    SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder))
            {
                var targetDpi = GetDpiForWindow(hwnd);
                if (targetDpi > 0 && targetDpi != dpi)
                {
                    var targetScale = targetDpi / 96.0;
                    var targetMargin = (int)Math.Ceiling(16 * targetScale);
                    var targetWidthPx = (int)Math.Ceiling(toastWidth * targetScale);
                    var targetX = Math.Max(bounds.Left + targetMargin, bounds.Right - targetWidthPx - targetMargin);
                    var targetY = bounds.Top + targetMargin;
                    SetWindowPos(hwnd, HwndTopMost, targetX, targetY, 0, 0,
                        SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder);
                }
                return;
            }

            LogService.Warn($"Toast monitor placement failed (Win32 error {Marshal.GetLastWin32Error()}); using desktop fallback.");
        }

        // Desktop fallback if the foreground monitor cannot be resolved.
        var work = SystemParameters.WorkArea;
        var width = toast.ActualWidth > 50 ? toast.ActualWidth : 320;
        toast.Left = Math.Max(work.Left + 8, work.Right - width - 16);
        toast.Top = work.Top + 16;
    }

    private void FadeIn()
    {
        RootBorder.BeginAnimation(UIElement.OpacityProperty, null);
        RootBorder.Opacity = 0;
        var animation = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        RootBorder.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    private void FadeOutAndHide(long displayVersion)
    {
        if (displayVersion != _displayVersion) return;

        RootBorder.BeginAnimation(UIElement.OpacityProperty, null);
        var animation = new DoubleAnimation(RootBorder.Opacity, 0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };
        animation.Completed += (_, _) =>
        {
            if (displayVersion != _displayVersion) return;
            _topmostTimer.Stop();
            Hide();
        };
        RootBorder.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyOverlayStyles();
    }
}
