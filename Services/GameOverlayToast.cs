using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Media.Imaging;

namespace YandexMusicController.Services;

/// <summary>
/// Track toast: always fixed to the primary screen top-right corner.
/// Never steals focus. Modern glass-card design.
/// </summary>
public static class GameOverlayToast
{
    private static OverlayForm? _form;
    private static System.Windows.Forms.Timer? _hideTimer;
    private static int _showGeneration;

    private const int GwlExstyle = -20;
    private const int WsExTopMost = 0x00000008;
    private const int WsExNoActivate = 0x08000000;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExTransparent = 0x00000020;
    private const int WsExLayered = 0x00080000;

    private const uint SwpNoActivate = 0x0010;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpNoOwnerZOrder = 0x0200;
    private const uint SwpNoMove = 0x0002;

    private const int SwShowNoActivate = 4;
    private const int SwHide = 0;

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
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    public static void Show(string title, string artist, BitmapImage? cover)
    {
        try
        {
            void Run()
            {
                EnsureHost();
                if (_form is null) return;

                var gen = Interlocked.Increment(ref _showGeneration);
                _hideTimer?.Stop();

                _form.SetContent(title, artist, cover);
                ApplyChrome(_form.Handle);
                PlaceTopRightPrimary(_form);

                ShowWindow(_form.Handle, SwShowNoActivate);
                SetWindowPos(_form.Handle, HwndTopMost, _form.Left, _form.Top, 0, 0,
                    SwpNoSize | SwpNoActivate | SwpShowWindow | SwpNoOwnerZOrder);

                _hideTimer ??= new System.Windows.Forms.Timer { Interval = 4200 };
                void OnHide(object? s, EventArgs e) => HideGeneration(gen);
                _hideTimer.Tick -= OnHide;
                _hideTimer.Tick += OnHide;
                _hideTimer.Start();
            }

            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is null) { Run(); return; }
            if (dispatcher.CheckAccess()) Run();
            else dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Send, Run);
        }
        catch (Exception ex)
        {
            LogService.Warn("Overlay toast failed: " + ex.Message);
        }
    }

    private static void HideGeneration(int gen)
    {
        if (gen != _showGeneration) return;
        _hideTimer?.Stop();
        try
        {
            if (_form is { IsDisposed: false })
                ShowWindow(_form.Handle, SwHide);
        }
        catch { }
    }

    private static void EnsureHost()
    {
        if (_form is { IsDisposed: false }) return;
        _form = new OverlayForm();
        _ = _form.Handle;
        ApplyChrome(_form.Handle);
    }

    private static void ApplyChrome(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero) return;
        var ex = GetWindowLong(hwnd, GwlExstyle);
        var required = ex | WsExTopMost | WsExNoActivate | WsExToolWindow | WsExTransparent | WsExLayered;
        if (required != ex)
            SetWindowLong(hwnd, GwlExstyle, required);
    }

    /// <summary>
    /// Always primary screen working area — top-right. Independent of focused window.
    /// </summary>
    private static void PlaceTopRightPrimary(Form form)
    {
        var area = Screen.PrimaryScreen?.WorkingArea
                   ?? new Rectangle(0, 0, 1920, 1080);
        const int margin = 20;
        var x = area.Right - form.Width - margin;
        var y = area.Top + margin;
        form.Left = x;
        form.Top = y;
        SetWindowPos(form.Handle, HwndTopMost, x, y, 0, 0,
            SwpNoSize | SwpNoActivate | SwpNoOwnerZOrder);
    }

    private sealed class OverlayForm : Form
    {
        private string _title = "";
        private string _artist = "";
        private Image? _cover;

        public OverlayForm()
        {
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = false; // Z-order via Win32 only — avoids focus steal
            StartPosition = FormStartPosition.Manual;
            Width = 400;
            Height = 108;
            BackColor = Color.FromArgb(12, 12, 16);
            Opacity = 0.97;
            DoubleBuffered = true;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= WsExTopMost | WsExNoActivate | WsExToolWindow | WsExTransparent | WsExLayered;
                return cp;
            }
        }

        public void SetContent(string title, string artist, BitmapImage? cover)
        {
            _title = string.IsNullOrWhiteSpace(title) ? "Неизвестный трек" : title;
            _artist = string.IsNullOrWhiteSpace(artist) ? "Яндекс Музыка" : artist;

            Image? next = null;
            if (cover is not null)
            {
                try { next = BitmapImageToBitmap(cover); } catch { next = null; }
            }
            var old = _cover;
            _cover = next;
            old?.Dispose();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

            var bounds = new Rectangle(0, 0, Width - 1, Height - 1);

            // Soft dark card
            using (var path = Rounded(bounds, 20))
            using (var bg = new LinearGradientBrush(bounds,
                       Color.FromArgb(250, 22, 24, 32),
                       Color.FromArgb(250, 14, 16, 22), 90f))
                g.FillPath(bg, path);

            // Subtle border
            using (var path = Rounded(bounds, 20))
            using (var pen = new Pen(Color.FromArgb(40, 255, 255, 255), 1f))
                g.DrawPath(pen, path);

            // Accent bar
            using (var path = new GraphicsPath())
            {
                path.AddArc(0, 12, 12, 12, 90, 90);
                path.AddArc(0, Height - 24, 12, 12, 180, 90);
                path.CloseFigure();
                using var accent = new LinearGradientBrush(
                    new Rectangle(0, 0, 6, Height),
                    Color.FromArgb(255, 255, 200, 40),
                    Color.FromArgb(255, 255, 140, 20), 90f);
                g.FillRectangle(accent, 0, 16, 4, Height - 32);
            }

            // Cover
            var coverRect = new Rectangle(20, 18, 72, 72);
            using (var path = Rounded(coverRect, 14))
            using (var slot = new SolidBrush(Color.FromArgb(255, 32, 36, 48)))
                g.FillPath(slot, path);

            if (_cover is not null)
            {
                using var path = Rounded(coverRect, 14);
                var st = g.Save();
                g.SetClip(path);
                g.DrawImage(_cover, coverRect);
                g.Restore(st);

                // Soft inner ring on cover
                using var path2 = Rounded(coverRect, 14);
                using var ring = new Pen(Color.FromArgb(35, 255, 255, 255), 1f);
                g.DrawPath(ring, path2);
            }
            else
            {
                using var f = new Font("Segoe UI", 22f, FontStyle.Regular);
                using var br = new SolidBrush(Color.FromArgb(100, 110, 130));
                var sz = g.MeasureString("♪", f);
                g.DrawString("♪", f, br,
                    coverRect.Left + (coverRect.Width - sz.Width) / 2f,
                    coverRect.Top + (coverRect.Height - sz.Height) / 2f);
            }

            float textX = 106f;
            using var labelFont = new Font("Segoe UI", 7.5f, FontStyle.Bold);
            using var titleFont = new Font("Segoe UI Semibold", 12.5f, FontStyle.Bold);
            using var artistFont = new Font("Segoe UI", 10f, FontStyle.Regular);

            using var labelBrush = new SolidBrush(Color.FromArgb(255, 230, 180, 50));
            using var titleBrush = new SolidBrush(Color.FromArgb(255, 245, 246, 250));
            using var artistBrush = new SolidBrush(Color.FromArgb(200, 160, 168, 185));

            g.DrawString("NOW PLAYING", labelFont, labelBrush, textX, 22);
            g.DrawString(Truncate(_title, 30), titleFont, titleBrush, textX, 42);
            g.DrawString(Truncate(_artist, 34), artistFont, artistBrush, textX, 68);
        }

        private static string Truncate(string s, int max)
            => s.Length <= max ? s : s[..(max - 1)] + "…";

        private static GraphicsPath Rounded(Rectangle bounds, int radius)
        {
            int d = Math.Max(1, radius * 2);
            var path = new GraphicsPath();
            path.AddArc(bounds.X, bounds.Y, d, d, 180, 90);
            path.AddArc(bounds.Right - d, bounds.Y, d, d, 270, 90);
            path.AddArc(bounds.Right - d, bounds.Bottom - d, d, d, 0, 90);
            path.AddArc(bounds.X, bounds.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        private static Bitmap? BitmapImageToBitmap(BitmapImage src)
        {
            try
            {
                if (src.StreamSource is Stream stream && stream.CanSeek)
                {
                    stream.Position = 0;
                    using var tmp = new Bitmap(stream);
                    return new Bitmap(tmp);
                }

                using var ms = new MemoryStream();
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(src));
                encoder.Save(ms);
                ms.Position = 0;
                using var tmp2 = new Bitmap(ms);
                return new Bitmap(tmp2);
            }
            catch
            {
                return null;
            }
        }
    }
}
