using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using YandexMusicController.Services;

namespace YandexMusicController;

/// <summary>
/// Always-on-top toast that does not steal focus.
/// Re-asserts HWND_TOPMOST while visible so borderless games are less likely to cover it.
/// Note: exclusive fullscreen (DirectX exclusive) still cannot show any external overlay.
/// </summary>
public partial class ToastWindow : Window
{
    private static ToastWindow? _current;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _topmostTimer;

    private const int GwlExstyle = -20;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTopmost = 0x00000008;
    private const int WsExLayered = 0x00080000;
    private const int WsExTransparent = 0x00000020;

    private const int SwpNoActivate = 0x0010;
    private const int SwpNoMove = 0x0002;
    private const int SwpNoSize = 0x0001;
    private const int SwpShowWindow = 0x0040;
    private const int SwpNoOwnerZOrder = 0x0200;
    private const int SwShowNoActivate = 4;

    private static readonly IntPtr HwndTopMost = new(-1);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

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

        // Assign both timers before attaching callbacks that capture the other timer.
        _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(80) };
        _topmostTimer.Tick += (_, _) => ForceTopmost();

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3.5) };
        _hideTimer.Tick += async (_, _) =>
        {
            _hideTimer.Stop();
            _topmostTimer.Stop();
            await FadeOutAndHideAsync();
        };
    }

    private IntPtr Handle
    {
        get
        {
            var h = new WindowInteropHelper(this).Handle;
            if (h == IntPtr.Zero)
            {
                var helper = new WindowInteropHelper(this);
                helper.EnsureHandle();
                h = helper.Handle;
            }
            return h;
        }
    }

    private void ApplyOverlayStyles()
    {
        var hwnd = Handle;
        if (hwnd == IntPtr.Zero) return;

        var ex = GetWindowLong(hwnd, GwlExstyle);
        ex |= WsExNoActivate | WsExToolWindow | WsExTopmost | WsExLayered | WsExTransparent;
        SetWindowLong(hwnd, GwlExstyle, ex);
        ForceTopmost();
    }

    private void ForceTopmost()
    {
        try
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;
            SetWindowPos(
                hwnd,
                HwndTopMost,
                0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder | SwpShowWindow);
        }
        catch { }
    }

    public static void ShowTrack(string title, string artist)
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            if (_current is null)
            {
                _current = new ToastWindow();
                _ = _current.Handle; // create HWND
                _current.ApplyOverlayStyles();
            }

            var toast = _current;
            toast._hideTimer.Stop();

            toast.TitleText.Text = string.IsNullOrWhiteSpace(title) ? "Неизвестный трек" : title;
            toast.ArtistText.Text = string.IsNullOrWhiteSpace(artist) ? "Исполнитель не указан" : artist;

            PlaceTopRight(toast);

            if (!toast.IsVisible)
            {
                var hwnd = toast.Handle;
                ShowWindow(hwnd, SwShowNoActivate);
                toast.Visibility = Visibility.Visible;
                toast.ApplyOverlayStyles();
            }

            toast.UpdateLayout();
            PlaceTopRight(toast);
            toast.ForceTopmost();
            toast.FadeIn();
            toast._topmostTimer.Start();
            toast._hideTimer.Start();
        });
    }

    private static void PlaceTopRight(ToastWindow toast)
    {
        toast.UpdateLayout();
        var hwnd = new WindowInteropHelper(toast).Handle;

        // Prefer a confirmed borderless-fullscreen game. Otherwise follow the
        // foreground application's monitor. This is important on mixed-DPI setups.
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
                // Moving the HWND can change its per-monitor DPI. Recalculate once
                // with the destination monitor's DPI to keep the right margin exact.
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
        var anim = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        RootBorder.BeginAnimation(UIElement.OpacityProperty, anim);
    }

    private async Task FadeOutAndHideAsync()
    {
        var tcs = new TaskCompletionSource();
        var anim = new DoubleAnimation(RootBorder.Opacity, 0, TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseIn }
        };
        anim.Completed += (_, _) => tcs.TrySetResult();
        RootBorder.BeginAnimation(UIElement.OpacityProperty, anim);
        await tcs.Task;
        try
        {
            _topmostTimer.Stop();
            Hide();
        }
        catch { }
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        ApplyOverlayStyles();
    }
}
