using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using YandexMusicController.Services;

namespace YandexMusicController;

/// <summary>
/// Non-activating track toast with cover art. Intended to stay above desktop
/// windows and borderless games via HWND_TOPMOST + style flags.
/// </summary>
public partial class ToastWindow : Window
{
    private static ToastWindow? _current;
    private readonly DispatcherTimer _hideTimer;
    private readonly DispatcherTimer _topmostTimer;
    private long _displayVersion;
    private int _lastTopmostError;

    private const int GwlExstyle = -20;
    private const int WsExTopMost = 0x00000008;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTransparent = 0x00000020;

    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private const uint SwpAsyncWindowPos = 0x4000;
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
    private static extern bool BringWindowToTop(IntPtr hWnd);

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

        _topmostTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
        _topmostTimer.Tick += (_, _) => ForceTopmost();

        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.0) };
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

        var exStyle = GetWindowLong(hwnd, GwlExstyle);
        var required = exStyle | WsExTopMost | WsExNoActivate | WsExToolWindow | WsExTransparent;
        if (required != exStyle)
            SetWindowLong(hwnd, GwlExstyle, required);

        Topmost = true;
        ForceTopmost();
    }

    private void ForceTopmost()
    {
        try
        {
            Topmost = true;
            var hwnd = new WindowInteropHelper(this).Handle;
            if (hwnd == IntPtr.Zero) return;

            var exStyle = GetWindowLong(hwnd, GwlExstyle);
            var required = exStyle | WsExTopMost | WsExNoActivate | WsExToolWindow | WsExTransparent;
            if (required != exStyle)
                SetWindowLong(hwnd, GwlExstyle, required);

            var success = SetWindowPos(
                hwnd, HwndTopMost, 0, 0, 0, 0,
                SwpNoMove | SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder | SwpShowWindow | SwpAsyncWindowPos);
            BringWindowToTop(hwnd);
            SetWindowPos(
                hwnd, HwndTopMost, 0, 0, 0, 0,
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

    public static void ShowTrack(string title, string artist, ImageSource? cover = null)
    {
        try
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null)
            {
                LogService.Warn("Track toast skipped: WPF dispatcher is unavailable.");
                return;
            }

            Action show = () => ShowTrackOnUiThread(title, artist, cover);
            if (dispatcher.CheckAccess())
                show();
            else
                dispatcher.BeginInvoke(DispatcherPriority.Send, show);
        }
        catch (Exception ex)
        {
            LogService.Error("Track toast dispatch failed.", ex);
        }
    }

    private static void ShowTrackOnUiThread(string title, string artist, ImageSource? cover)
    {
        try
        {
            _current ??= new ToastWindow();
            var toast = _current;

            toast._displayVersion++;
            toast._hideTimer.Stop();

            toast.TitleText.Text = string.IsNullOrWhiteSpace(title) ? "Неизвестный трек" : title;
            toast.ArtistText.Text = string.IsNullOrWhiteSpace(artist) ? "Исполнитель не указан" : artist;

            if (cover is not null)
            {
                toast.CoverImage.Source = cover;
                toast.CoverPlaceholder.Visibility = Visibility.Collapsed;
            }
            else
            {
                toast.CoverImage.Source = null;
                toast.CoverPlaceholder.Visibility = Visibility.Visible;
            }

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

        var fullscreen = FullscreenDetect.GetForegroundFullscreenBounds();
        var monitor = fullscreen ?? FullscreenDetect.GetForegroundMonitorBounds();

        if (fullscreen is { } gameBounds && System.Windows.Forms.Screen.AllScreens.Length > 1)
        {
            foreach (var screen in System.Windows.Forms.Screen.AllScreens)
            {
                var b = screen.Bounds;
                var same =
                    Math.Abs(b.Left - gameBounds.Left) <= 4 &&
                    Math.Abs(b.Top - gameBounds.Top) <= 4 &&
                    Math.Abs(b.Right - gameBounds.Right) <= 4 &&
                    Math.Abs(b.Bottom - gameBounds.Bottom) <= 4;
                if (!same)
                {
                    monitor = (b.Left, b.Top, b.Right, b.Bottom);
                    LogService.Info("Toast redirected to secondary monitor while game is fullscreen.");
                    break;
                }
            }
        }

        if (monitor is { } bounds && hwnd != IntPtr.Zero)
        {
            var dpi = GetDpiForWindow(hwnd);
            var scale = dpi > 0 ? dpi / 96.0 : 1.0;
            var margin = (int)Math.Ceiling(16 * scale);
            var toastWidth = toast.ActualWidth > 50 ? toast.ActualWidth : 340;
            var widthPx = (int)Math.Ceiling(toastWidth * scale);
            var x = Math.Max(bounds.Left + margin, bounds.Right - widthPx - margin);
            var y = bounds.Top + margin;

            try
            {
                var source = PresentationSource.FromVisual(toast);
                var transform = source?.CompositionTarget?.TransformFromDevice;
                if (transform is { } t)
                {
                    var dip = t.Transform(new System.Windows.Point(x, y));
                    toast.Left = dip.X;
                    toast.Top = dip.Y;
                }
            }
            catch { }

            if (SetWindowPos(hwnd, HwndTopMost, x, y, 0, 0,
                    SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder | SwpShowWindow))
                return;

            LogService.Warn($"Toast monitor placement failed (Win32 error {Marshal.GetLastWin32Error()}); using desktop fallback.");
        }

        var work = SystemParameters.WorkArea;
        var width = toast.ActualWidth > 50 ? toast.ActualWidth : 340;
        toast.Left = Math.Max(work.Left + 8, work.Right - width - 16);
        toast.Top = work.Top + 16;
    }

    private void FadeIn()
    {
        RootBorder.BeginAnimation(UIElement.OpacityProperty, null);
        RootBorder.Opacity = 0;
        var animation = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        RootBorder.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    private void FadeOutAndHide(long displayVersion)
    {
        if (displayVersion != _displayVersion) return;

        RootBorder.BeginAnimation(UIElement.OpacityProperty, null);
        var animation = new DoubleAnimation(RootBorder.Opacity, 0, TimeSpan.FromMilliseconds(200))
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
