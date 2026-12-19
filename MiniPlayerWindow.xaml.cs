using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using YandexMusicController.Models;
using YandexMusicController.Services;

namespace YandexMusicController;

public partial class MiniPlayerWindow : Window
{
    private readonly Func<Task> _previous;
    private readonly Func<Task> _toggle;
    private readonly Func<Task> _next;
    private readonly Action _hideRequested;
    private bool _ownerClosing;

    public MiniPlayerWindow(Func<Task> previous, Func<Task> toggle, Func<Task> next, Action hideRequested)
    {
        InitializeComponent();
        _previous = previous;
        _toggle = toggle;
        _next = next;
        _hideRequested = hideRequested;
        RestorePlacement();
        Closing += (_, e) =>
        {
            SavePlacement();
            if (_ownerClosing) return;
            e.Cancel = true;
            Hide();
            _hideRequested();
        };
        SizeChanged += (_, _) =>
        {
            // Keep progress bar width correct after resize.
            if (MiniProgressHost.ActualWidth > 0 && MiniProgress.Width > 0)
            {
                var ratio = MiniProgress.Width / Math.Max(1, MiniProgressHost.ActualWidth);
                // no-op placeholder — full percent is applied on next UpdateTrack
            }
        };
    }

    public void UpdateTrack(TrackInfo? track)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => UpdateTrack(track));
            return;
        }

        if (track is null)
        {
            MiniTitle.Text = "Нет воспроизведения";
            MiniArtist.Text = "Откройте Яндекс Музыку";
            MiniStatus.Text = "Ожидание медиасеанса";
            MiniPlayButton.Content = "▶";
            MiniCover.Source = null;
            MiniProgress.Width = 0;
            MiniTime.Text = "0:00 / --:--";
            return;
        }

        MiniTitle.Text = string.IsNullOrWhiteSpace(track.Title) ? "Неизвестный трек" : track.Title;
        MiniArtist.Text = string.IsNullOrWhiteSpace(track.Artist) ? "Исполнитель не указан" : track.Artist;
        MiniStatus.Text = track.IsPlaying ? "Воспроизводится" : "На паузе";
        MiniPlayButton.Content = track.IsPlaying ? "Ⅱ" : "▶";
        MiniCover.Source = track.Thumbnail;
        MiniTime.Text = track.PositionText + " / " + track.DurationText;
        UpdateProgressBar(track.ProgressPercent);
    }

    private void UpdateProgressBar(double percent)
    {
        void Apply()
        {
            var host = MiniProgressHost;
            if (host is null) return;
            var w = host.ActualWidth;
            if (w <= 1)
                w = host.RenderSize.Width;
            if (w <= 1) return;
            MiniProgress.Width = Math.Max(0, Math.Min(w, w * Math.Clamp(percent, 0, 100) / 100.0));
        }

        if (Dispatcher.CheckAccess())
            Apply();
        else
            Dispatcher.Invoke(Apply);

        Dispatcher.InvokeAsync(Apply, DispatcherPriority.Loaded);
    }

    public void HideAndSave()
    {
        SavePlacement();
        Hide();
    }

    public void CloseFromOwner()
    {
        SavePlacement();
        _ownerClosing = true;
        Close();
    }

    private void RestorePlacement()
    {
        var settings = SettingsService.Current;
        Width = Math.Clamp(settings.MiniPlayerWidth, MinWidth, MaxWidth);
        Height = Math.Clamp(settings.MiniPlayerHeight, MinHeight, MaxHeight);
        Topmost = settings.MiniPlayerTopmost;
        UpdatePinButton();

        var left = settings.MiniPlayerLeft;
        var top = settings.MiniPlayerTop;
        var screenLeft = SystemParameters.VirtualScreenLeft;
        var screenTop = SystemParameters.VirtualScreenTop;
        var screenRight = screenLeft + SystemParameters.VirtualScreenWidth;
        var screenBottom = screenTop + SystemParameters.VirtualScreenHeight;

        Left = left is not null ? left.Value : screenRight - Width - 18;
        Top = top is not null ? top.Value : screenBottom - Height - 18;
        if (Left + Width < screenLeft + 48 || Left > screenRight - 48)
            Left = Math.Max(screenLeft, screenRight - Width - 18);
        if (Top + Height < screenTop + 48 || Top > screenBottom - 48)
            Top = Math.Max(screenTop, screenBottom - Height - 18);
    }

    private void SavePlacement()
    {
        if (!IsLoaded || !double.IsFinite(Left) || !double.IsFinite(Top) ||
            !double.IsFinite(Width) || !double.IsFinite(Height)) return;
        var settings = SettingsService.Current;
        settings.MiniPlayerLeft = Left;
        settings.MiniPlayerTop = Top;
        settings.MiniPlayerWidth = Math.Clamp(Width, MinWidth, MaxWidth);
        settings.MiniPlayerHeight = Math.Clamp(Height, MinHeight, MaxHeight);
        settings.MiniPlayerTopmost = Topmost;
        SettingsService.Save(settings);
    }

    private void UpdatePinButton()
    {
        MiniPinButton.Content = Topmost ? "⌖" : "⌗";
        MiniPinButton.ToolTip = Topmost ? "Закреплено поверх остальных окон" : "Не закреплено поверх окон";
        MiniPinButton.Background = Topmost ? (System.Windows.Media.Brush)FindResource("Accent") :
            new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(37, 45, 59));
        MiniPinButton.Foreground = Topmost ? new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(17, 19, 24)) :
            new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(214, 220, 230));
    }

    private void PinButton_Click(object sender, RoutedEventArgs e)
    {
        Topmost = !Topmost;
        UpdatePinButton();
        SavePlacement();
    }

    private async void PreviousButton_Click(object sender, RoutedEventArgs e) => await _previous();
    private async void PlayButton_Click(object sender, RoutedEventArgs e) => await _toggle();
    private async void NextButton_Click(object sender, RoutedEventArgs e) => await _next();
    private void CloseButton_Click(object sender, RoutedEventArgs e) => HideAndSave();

    private void DragArea_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton == MouseButton.Left)
            DragMove();
    }

    protected override void OnLocationChanged(EventArgs e)
    {
        base.OnLocationChanged(e);
        if (IsLoaded) SavePlacement();
    }
}
