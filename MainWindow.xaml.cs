using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using YandexMusicController.Models;
using YandexMusicController.Services;

namespace YandexMusicController;

public partial class MainWindow : Window
{
    private readonly MediaSessionService _media = new();
    private readonly HotkeyService _hotkeys;
    private readonly HistoryService _history = new();
    private readonly TrayService _tray;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly SemaphoreSlim _historyMaintenanceLock = new(1, 1);
    private readonly System.Windows.Threading.DispatcherTimer _historyMaintenanceTimer = new()
    {
        Interval = TimeSpan.FromHours(24)
    };

    private string _activeIdentity = "";
    private long _activeTrackId;
    private long _activeSessionId;
    private DateTime _lastSampleUtc;
    private DateTime _lastAnalyticsRefreshUtc;
    private DateTime _lastHistoryRefreshUtc;
    private readonly DispatcherTimer _progressClock = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private TimeSpan _clockPosition;
    private TimeSpan _clockDuration;
    private DateTime _clockSyncedUtc = DateTime.UtcNow;
    private bool _clockPlaying;
    private string _clockTrackKey = "";

    private int _calendarYear = DateTime.UtcNow.Year;
    private int _calendarMonth = DateTime.UtcNow.Month;
    private bool _wasPlaying;
    private bool _allowClose;
    private bool _updatingStartup;
    private bool _updatingSettings;
    private string _historySort = "time";
    private string _currentTitle = "";
    private string _currentArtist = "";
    private readonly List<(ScaleTransform Transform, DoubleAnimation Animation)> _visualizerBars = new();
    private bool _visualizerRunning;
    private bool _isSeeking;
    private bool _cleanedUp;

    public MainWindow()
    {
        InitializeComponent();
        InitializeVisualizer();
        SizeChanged += (_, _) => UpdateProgressWidths();
        _progressClock.Tick += (_, _) => TickLocalProgress();
        LocationChanged += (_, _) => { /* saved on close */ };
        _hotkeys = new HotkeyService(this);
        _historyMaintenanceTimer.Tick += async (_, _) => await RunHistoryMaintenanceAsync();

        YandexMusicController.Services.MediaCommands.PreviousHandler = _media.PreviousAsync;
        YandexMusicController.Services.MediaCommands.NextHandler = _media.NextAsync;
        YandexMusicController.Services.MediaCommands.ToggleHandler = _media.TogglePlayPauseAsync;
        YandexMusicController.Services.MediaCommands.VolumeUpHandler = _media.VolumeUpAsync;
        YandexMusicController.Services.MediaCommands.VolumeDownHandler = _media.VolumeDownAsync;
        YandexMusicController.Services.MediaCommands.ShuffleHandler = _media.ToggleShuffleAsync;
        YandexMusicController.Services.MediaCommands.RepeatHandler = _media.CycleRepeatAsync;
        YandexMusicController.Services.MediaCommands.ShowHideHandler = ToggleShowHide;

        _tray = new TrayService(
            show: () => Dispatcher.Invoke(ShowFromTray),
            exit: () => Dispatcher.Invoke(ForceExit),
            history: () => Dispatcher.Invoke(() => _ = ShowHistoryViewAsync()),
            previous: () => _ = Dispatcher.InvokeAsync(YandexMusicController.Services.MediaCommands.Previous),
            next: () => _ = Dispatcher.InvokeAsync(YandexMusicController.Services.MediaCommands.Next),
            toggle: () => _ = Dispatcher.InvokeAsync(YandexMusicController.Services.MediaCommands.Toggle),
            copyTrack: () => Dispatcher.Invoke(CopyCurrentTrack));

        Loaded += async (_, _) =>
        {
            try
            {
                LogService.Info("App started");
                RestoreWindowBounds();
                ApplyWindowChrome();

                _updatingStartup = true;
                StartupCheck.IsChecked = StartupService.IsEnabled();
                _updatingStartup = false;

                LoadSettingsIntoUi();
                ThemeService.ApplyAccent(SettingsService.Current.AccentTheme);
                ApplyUiScale(SettingsService.Current.UiScale);

                _hotkeys.Register();
                HotkeyStatus.Text = _hotkeys.Status;
                RefreshHotkeySideLabels();

                _media.MediaChanged += OnMediaChanged;
                await _media.InitializeAsync();
                MediaSourceStatus.Text = _media.Status;
                await RefreshTrackAsync();
                await RunHistoryMaintenanceAsync();
                _historyMaintenanceTimer.Start();
                _media.StartPolling();
                UpdateStatisticsCoverageHint();

                if (Environment.GetCommandLineArgs().Any(a => a.Equals("--background", StringComparison.OrdinalIgnoreCase)))
                    Hide();

                UpdateStatus.Text = "Автономный режим · данные хранятся на этом компьютере";
            }
            catch (Exception ex)
            {
                LogService.Error("Startup failed", ex);
                FooterStatus.Text = "Ошибка запуска: " + ex.Message;
            }
        };
    }

    private void ToggleShowHide()
    {
        if (IsVisible && WindowState != WindowState.Minimized)
            Hide();
        else
            ShowFromTray();
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
    }

    private void RestoreWindowBounds()
    {
        var s = SettingsService.Current;
        if (s.WindowWidth is > 400 and < 4000) Width = s.WindowWidth.Value;
        if (s.WindowHeight is > 200 and < 3000) Height = s.WindowHeight.Value;
        if (s.WindowLeft is not null && s.WindowTop is not null)
        {
            Left = s.WindowLeft.Value;
            Top = s.WindowTop.Value;
            // Keep on screen
            var wa = SystemParameters.WorkArea;
            if (Left > wa.Right - 80) Left = wa.Left + 40;
            if (Top > wa.Bottom - 80) Top = wa.Top + 40;
            if (Left + Width < wa.Left + 40) Left = wa.Left + 40;
            if (Top + Height < wa.Top + 40) Top = wa.Top + 40;
        }
    }

    private void SaveWindowBounds()
    {
        var s = SettingsService.Current;
        if (WindowState == WindowState.Normal)
        {
            s.WindowLeft = Left;
            s.WindowTop = Top;
            s.WindowWidth = Width;
            s.WindowHeight = Height;
            SettingsService.Save(s);
        }
    }

    private void ApplyWindowChrome()
    {
        Topmost = SettingsService.Current.AlwaysOnTop;
    }

    private void ApplyUiScale(double scale)
    {
        scale = Math.Clamp(scale, 0.85, 1.5);
        if (Content is not FrameworkElement root) return;

        // Prefer high-quality scaling: Ideal text mode + high-quality bitmaps when scaled.
        // LayoutTransform still scales the tree, but with proper rendering options it stays sharp.
        if (Math.Abs(scale - 1.0) < 0.01)
        {
            root.LayoutTransform = Transform.Identity;
            TextOptions.SetTextFormattingMode(root, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(root, TextRenderingMode.ClearType);
            RenderOptions.SetBitmapScalingMode(root, BitmapScalingMode.NearestNeighbor);
            RenderOptions.SetEdgeMode(root, EdgeMode.Aliased);
        }
        else
        {
            root.LayoutTransform = new ScaleTransform(scale, scale);
            TextOptions.SetTextFormattingMode(root, TextFormattingMode.Ideal);
            TextOptions.SetTextRenderingMode(root, TextRenderingMode.ClearType);
            TextOptions.SetTextHintingMode(root, TextHintingMode.Fixed);
            RenderOptions.SetBitmapScalingMode(root, BitmapScalingMode.HighQuality);
            RenderOptions.SetEdgeMode(root, EdgeMode.Unspecified);
            RenderOptions.SetClearTypeHint(root, ClearTypeHint.Enabled);
        }
    }

    private void RefreshHotkeySideLabels()
    {
        var s = SettingsService.Current;
        HotkeySidePrevNext.Text = $"{s.HotkeyPrevious} / {s.HotkeyNext}";
        HotkeySideToggle.Text = s.HotkeyToggle;
        HotkeySideVol.Text = $"{s.HotkeyVolumeUp} / {s.HotkeyVolumeDown}";
        if (HotkeySideShowHide is not null)
            HotkeySideShowHide.Text = s.HotkeyShowHide;
    }

    private void LoadSettingsIntoUi()
    {
        _updatingSettings = true;
        try
        {
            var s = SettingsService.Current;
            CloseToTrayCheck.IsChecked = s.CloseToTray;
            ToastCheck.IsChecked = s.ShowToastOnTrackChange;
            BalloonCheck.IsChecked = s.ShowBalloonOnTrackChange;
            FullscreenSuppressCheck.IsChecked = s.SuppressNotificationsWhenFullscreen;
            AlwaysOnTopCheck.IsChecked = s.AlwaysOnTop;
            HotkeyPrevBox.Text = s.HotkeyPrevious;
            HotkeyNextBox.Text = s.HotkeyNext;
            HotkeyToggleBox.Text = s.HotkeyToggle;
            HotkeyVolUpBox.Text = s.HotkeyVolumeUp;
            HotkeyVolDownBox.Text = s.HotkeyVolumeDown;
            HotkeyShowHideBox.Text = s.HotkeyShowHide;
            ThemeCombo.SelectedIndex = s.AccentTheme.ToLowerInvariant() switch
            {
                "blue" => 1,
                "pink" => 2,
                "green" => 3,
                "warhammer" => 4,
                "crimson" => 5,
                "warface" => 6,
                _ => 0
            };
            ScaleCombo.SelectedIndex = s.UiScale switch
            {
                <= 0.9 => 0,
                >= 1.2 => 2,
                _ => 1
            };
        }
        finally { _updatingSettings = false; }
    }

    private void SaveSettingsFromUi()
    {
        if (_updatingSettings) return;
        var s = SettingsService.Current;
        s.CloseToTray = CloseToTrayCheck.IsChecked == true;
        s.ShowToastOnTrackChange = ToastCheck.IsChecked == true;
        s.ShowBalloonOnTrackChange = BalloonCheck.IsChecked == true;
        s.SuppressNotificationsWhenFullscreen = FullscreenSuppressCheck.IsChecked == true;
        s.AlwaysOnTop = AlwaysOnTopCheck.IsChecked == true;
        s.HotkeyPrevious = string.IsNullOrWhiteSpace(HotkeyPrevBox.Text) ? "Ctrl+Alt+Left" : HotkeyPrevBox.Text.Trim();
        s.HotkeyNext = string.IsNullOrWhiteSpace(HotkeyNextBox.Text) ? "Ctrl+Alt+Right" : HotkeyNextBox.Text.Trim();
        s.HotkeyToggle = string.IsNullOrWhiteSpace(HotkeyToggleBox.Text) ? "Ctrl+Alt+Space" : HotkeyToggleBox.Text.Trim();
        s.HotkeyVolumeUp = string.IsNullOrWhiteSpace(HotkeyVolUpBox.Text) ? "Ctrl+Alt+Up" : HotkeyVolUpBox.Text.Trim();
        s.HotkeyVolumeDown = string.IsNullOrWhiteSpace(HotkeyVolDownBox.Text) ? "Ctrl+Alt+Down" : HotkeyVolDownBox.Text.Trim();
        s.HotkeyShowHide = string.IsNullOrWhiteSpace(HotkeyShowHideBox.Text) ? "Ctrl+Alt+M" : HotkeyShowHideBox.Text.Trim();
        s.AccentTheme = ThemeCombo.SelectedIndex switch
        {
            1 => "blue",
            2 => "pink",
            3 => "green",
            4 => "warhammer",
            5 => "crimson",
            6 => "warface",
            _ => "yellow"
        };
        s.UiScale = ScaleCombo.SelectedIndex switch { 0 => 0.9, 2 => 1.25, _ => 1.0 };
        SettingsService.Save(s);
        ThemeService.ApplyAccent(s.AccentTheme);
        ApplyUiScale(s.UiScale);
        ApplyWindowChrome();
        _hotkeys.Register();
        HotkeyStatus.Text = _hotkeys.Status;
        RefreshHotkeySideLabels();
        FooterStatus.Text = "Настройки сохранены · " + DateTime.Now.ToString("HH:mm:ss");
    }

    private async void OnMediaChanged(object? sender, EventArgs e)
    {
        try { await Dispatcher.InvokeAsync(() => RefreshTrackAsync()).Task.Unwrap(); } catch { }
    }

    private async Task RefreshTrackAsync()
    {
        if (!await _refreshLock.WaitAsync(0)) return;
        try
        {
            var info = await _media.GetCurrentTrackAsync();
            var now = DateTime.UtcNow;
            // Ignore half-populated GSMTC metadata: it must not be attributed to the previous track.
            var metadataIncomplete = info is not null && string.IsNullOrWhiteSpace(info.Title);
            var identity = info is null || metadataIncomplete
                ? ""
                : $"{info.SourceAppId}|{info.Title}|{info.Artist}";
            var trackChanged = identity.Length > 0 && identity != _activeIdentity;

            if (_wasPlaying && _activeTrackId > 0 && _activeSessionId > 0)
            {
                var elapsed = (int)Math.Clamp((now - _lastSampleUtc).TotalSeconds, 0, 10);
                if (elapsed > 0)
                    await _history.AddSessionListeningTimeAsync(_activeSessionId, _activeTrackId, elapsed, _lastSampleUtc);
            }

            if (trackChanged)
            {
                if (_activeSessionId > 0)
                {
                    await _history.EndListeningSessionAsync(_activeSessionId, now);
                    _activeSessionId = 0;
                }
                _activeIdentity = identity;
                _activeTrackId = await _history.TouchTrackAsync(info!.Title, info.Artist, now);
                _currentTitle = info.Title;
                _currentArtist = info.Artist;

                var settings = SettingsService.Current;
                var isFullscreen = FullscreenDetect.IsForegroundFullscreen();
                var otherAppFocused = FullscreenDetect.IsOtherAppForeground();
                var gameLikely = otherAppFocused || isFullscreen;
                var suppressBalloon = settings.SuppressNotificationsWhenFullscreen && isFullscreen;

                if (settings.ShowToastOnTrackChange)
                {
                    // One overlay only. Never activate other windows (no focus steal).
                    try { GameOverlayToast.Show(info.Title, info.Artist, info.Thumbnail); }
                    catch (Exception ex) { LogService.Warn("Overlay toast failed: " + ex.Message); }
                }
                else
                    LogService.Info("Track toast skipped: disabled in settings.");

                // Balloon on desktop only (gamesLikely skipped to avoid focus/attention steal).
                if (settings.ShowBalloonOnTrackChange && !suppressBalloon)
                {
                    if (!gameLikely)
                        _tray.ShowTrack(info.Title, info.Artist);
                }

                AnimateTrackChange();
                if (HistoryView.Visibility == Visibility.Visible)
                {
                    await LoadHistoryAsync();
                    _lastHistoryRefreshUtc = now;
                }
                if (StatisticsView.Visibility == Visibility.Visible)
                {
                    await LoadStatisticsAsync();
                    _lastAnalyticsRefreshUtc = now;
                }
            }
            else if (identity.Length == 0)
            {
                if (_activeSessionId > 0)
                {
                    await _history.EndListeningSessionAsync(_activeSessionId, now);
                    _activeSessionId = 0;
                }
                _wasPlaying = false;
                _currentTitle = "";
                _currentArtist = "";

                // A transient empty title is not a new track. Keep its identity/ID so
                // the same song does not get counted twice when GSMTC metadata returns.
                if (info is null)
                {
                    _activeIdentity = "";
                    _activeTrackId = 0;
                }
            }
            else if (info is not null)
            {
                _currentTitle = info.Title;
                _currentArtist = info.Artist;
            }

            var isPlaying = info?.IsPlaying == true && !metadataIncomplete;
            if (isPlaying && identity.Length > 0 && _activeTrackId > 0 && _activeSessionId == 0)
                _activeSessionId = await _history.StartListeningSessionAsync(_activeTrackId, now);
            else if (!isPlaying && _activeSessionId > 0)
            {
                await _history.EndListeningSessionAsync(_activeSessionId, now);
                _activeSessionId = 0;
            }

            _wasPlaying = isPlaying;
            _lastSampleUtc = now;
            MediaSourceStatus.Text = _media.Status;
            ApplyTrackToUi(metadataIncomplete ? null : info);

            // Keep the visible history and analytics screens current without requiring manual refresh.
            if (HistoryView.Visibility == Visibility.Visible &&
                now - _lastHistoryRefreshUtc >= TimeSpan.FromSeconds(15))
            {
                _lastHistoryRefreshUtc = now;
                await LoadHistoryAsync();
            }

            if (StatisticsView.Visibility == Visibility.Visible &&
                now - _lastAnalyticsRefreshUtc >= TimeSpan.FromSeconds(15))
            {
                _lastAnalyticsRefreshUtc = now;
                await LoadStatisticsAsync();
            }
        }
        catch (Exception ex)
        {
            LogService.Error("RefreshTrack failed", ex);
            FooterStatus.Text = "Ошибка обновления: " + ex.Message;
        }
        finally { _refreshLock.Release(); }
    }

    private async Task RunHistoryMaintenanceAsync()
    {
        if (!await _historyMaintenanceLock.WaitAsync(0)) return;
        try
        {
            var result = await _history.CleanupExpiredDataAsync();
            var removed = result.Tracks + result.Sessions + result.DailyEntries;
            if (removed == 0) return;

            var backupName = string.IsNullOrWhiteSpace(result.BackupPath)
                ? "не создана"
                : Path.GetFileName(result.BackupPath);
            LogService.Info($"Automatic history cleanup: tracks={result.Tracks}, sessions={result.Sessions}, daily={result.DailyEntries}; backup={backupName}");
            FooterStatus.Text = $"Автоочистка: треков — {result.Tracks}, сеансов — {result.Sessions}, дневных записей — {result.DailyEntries}. Копия: {backupName}";

            if (HistoryView.Visibility == Visibility.Visible) await LoadHistoryAsync();
            if (StatisticsView.Visibility == Visibility.Visible) await LoadStatisticsAsync();
        }
        catch (Exception ex)
        {
            // Failed backup or cleanup must not prevent startup or playback tracking.
            LogService.Error("Automatic history cleanup failed", ex);
            FooterStatus.Text = "Автоочистка истории не выполнена: " + ex.Message;
        }
        finally
        {
            _historyMaintenanceLock.Release();
        }
    }

    private void AnimateTrackChange()
    {
        try
        {
            if (Resources["TrackFadeIn"] is System.Windows.Media.Animation.Storyboard sb)
            {
                sb.Begin(this, true);
            }
        }
        catch
        {
            // Animation is optional polish.
        }
    }

    private void ApplyTrackToUi(TrackInfo? info)
    {
        SetVisualizerPlaying(info?.IsPlaying == true);
        if (info is null)
        {
            TrackTitle.Text = "Нет активного медиасеанса";
            TrackArtist.Text = "Запустите Яндекс Музыку и начните воспроизведение";
            PlaybackStatus.Text = "Ожидание медиасеанса";
            PlayingDot.Opacity = 0;
            PlayPauseBtn.Content = "▶";
            CoverArt.Source = null;
            SyncLocalProgressClock(null);
            SetProgress(0, "0:00", "--:--");
            ShuffleBtn.Opacity = 0.45;
            RepeatBtn.Opacity = 0.45;
            _tray.UpdateTooltip("", "", false);
            return;
        }

        TrackTitle.Text = string.IsNullOrWhiteSpace(info.Title) ? "Неизвестный трек" : info.Title;
        TrackArtist.Text = string.IsNullOrWhiteSpace(info.Artist) ? "Исполнитель не указан" : info.Artist;

        if (info.IsPlaying)
        {
            PlaybackStatus.Text = "▶ Воспроизводится";
            PlayingDot.Opacity = 1;
            PlayPauseBtn.Content = "⏸";
        }
        else
        {
            PlaybackStatus.Text = "Ⅱ На паузе";
            PlayingDot.Opacity = 0.35;
            PlayPauseBtn.Content = "▶";
        }

        CoverArt.Source = info.Thumbnail;

        ShuffleBtn.Opacity = info.ShuffleActive == true ? 1.0 : 0.45;
        RepeatBtn.Opacity = string.IsNullOrEmpty(info.RepeatMode) || info.RepeatMode == "None" ? 0.45 : 1.0;
        RepeatBtn.ToolTip = "Повтор: " + (info.RepeatMode ?? "None");

        SyncLocalProgressClock(info);
        ApplyClockToUi();
        FooterStatus.Text = "Обновлено " + DateTime.Now.ToString("HH:mm:ss");
        _tray.UpdateTooltip(info.Title, info.Artist, info.IsPlaying);
    }

    private void InitializeVisualizer()
    {
        if (VisualizerHost is null || _visualizerBars.Count > 0) return;
        for (var i = 0; i < 24; i++)
        {
            var transform = new ScaleTransform(1, 0.14);
            var bar = new Border
            {
                Width = 4,
                Height = 18,
                Margin = new Thickness(2, 0, 2, 0),
                CornerRadius = new CornerRadius(2),
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new System.Windows.Point(0.5, 0.5),
                RenderTransform = transform,
                Opacity = 0.82
            };
            var target = 0.35 + ((i * 7) % 9) / 12.0;
            var animation = new DoubleAnimation
            {
                From = 0.12,
                To = target,
                Duration = TimeSpan.FromMilliseconds(260 + (i % 5) * 95),
                BeginTime = TimeSpan.FromMilliseconds(i * 38),
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
            };
            bar.SetResourceReference(Border.BackgroundProperty, "Accent");
            VisualizerHost.Children.Add(bar);
            _visualizerBars.Add((transform, animation));
        }
    }

    private void SetVisualizerPlaying(bool playing)
    {
        if (_visualizerRunning == playing) return;
        _visualizerRunning = playing;
        foreach (var item in _visualizerBars)
        {
            if (playing)
                item.Transform.BeginAnimation(ScaleTransform.ScaleYProperty, item.Animation, HandoffBehavior.SnapshotAndReplace);
            else
            {
                item.Transform.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                item.Transform.ScaleY = 0.14;
            }
        }
    }

    private void SetProgress(double percent, string pos, string dur)
    {
        PositionText.Text = pos;
        DurationText.Text = dur;
        if (!_isSeeking)
            ProgressSlider.Value = Math.Clamp(percent, 0, 100);
        UpdateProgressWidths();
    }

    private void UpdateProgressWidths()
    {
        var percent = ProgressSlider.Value;
        if (ProgressSlider.ActualWidth > 0)
            ProgressFill.Width = ProgressSlider.ActualWidth * (percent / 100.0);
    }

    private static string FormatClock(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalHours >= 1)
            return $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}";
        return $"{(int)t.TotalMinutes}:{t.Seconds:D2}";
    }

    private void SyncLocalProgressClock(TrackInfo? info)
    {
        if (info is null)
        {
            _clockPlaying = false;
            _clockPosition = TimeSpan.Zero;
            _clockDuration = TimeSpan.Zero;
            _clockTrackKey = "";
            _progressClock.Stop();
            return;
        }

        var key = $"{info.SourceAppId}|{info.Title}|{info.Artist}";
        var trackChanged = key != _clockTrackKey;

        if (info.Duration > TimeSpan.Zero)
            _clockDuration = info.Duration;

        if (trackChanged)
        {
            _clockTrackKey = key;
            // Start from session position if available, otherwise zero.
            _clockPosition = info.Position > TimeSpan.Zero ? info.Position : TimeSpan.Zero;
            _clockSyncedUtc = DateTime.UtcNow;
            _clockPlaying = info.IsPlaying;
            if (_clockPlaying) _progressClock.Start();
            else _progressClock.Stop();
            ApplyClockToUi();
            return;
        }

        // --- same track ---
        var predicted = CurrentClockPosition();
        var reported = info.Position;

        if (info.IsPlaying)
        {
            // While playing the local clock is authoritative and ONLY moves forward.
            // GSMTC for Yandex often lags by 1–5s; never snap backward to it.
            if (reported > TimeSpan.Zero)
            {
                var ahead = (reported - predicted).TotalSeconds;
                // User seeked forward (or session jumped ahead significantly).
                if (ahead >= 2.0)
                {
                    _clockPosition = reported;
                    _clockSyncedUtc = DateTime.UtcNow;
                }
                // Hard rewind / restart only (e.g. scrubbed far back or track looped).
                else if (ahead <= -15.0)
                {
                    _clockPosition = reported;
                    _clockSyncedUtc = DateTime.UtcNow;
                }
                // else: ignore lagging GSMTC completely
            }

            _clockPlaying = true;
            if (!_progressClock.IsEnabled)
                _progressClock.Start();
            // Do not ApplyClockToUi here every poll — timer drives smooth motion.
            return;
        }

        // Paused / stopped: freeze, take the max so we don't lose local progress.
        if (_clockPlaying)
        {
            var frozen = predicted;
            if (reported > frozen)
                frozen = reported;
            if (_clockDuration > TimeSpan.Zero && frozen > _clockDuration)
                frozen = _clockDuration;
            _clockPosition = frozen < TimeSpan.Zero ? TimeSpan.Zero : frozen;
            _clockSyncedUtc = DateTime.UtcNow;
        }
        else if (reported > _clockPosition)
        {
            _clockPosition = reported;
            _clockSyncedUtc = DateTime.UtcNow;
        }

        _clockPlaying = false;
        _progressClock.Stop();
        ApplyClockToUi();
    }

    private TimeSpan CurrentClockPosition()
    {
        var pos = _clockPlaying
            ? _clockPosition + (DateTime.UtcNow - _clockSyncedUtc)
            : _clockPosition;
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        if (_clockDuration > TimeSpan.Zero && pos > _clockDuration)
            pos = _clockDuration;
        return pos;
    }

    private void TickLocalProgress()
    {
        if (_isSeeking) return;
        if (!_clockPlaying)
        {
            _progressClock.Stop();
            return;
        }

        var pos = CurrentClockPosition();
        // Commit forward motion into the base occasionally so long tracks stay accurate.
        if ((DateTime.UtcNow - _clockSyncedUtc).TotalSeconds >= 5)
        {
            _clockPosition = pos;
            _clockSyncedUtc = DateTime.UtcNow;
        }

        ApplyPositionToUi(pos);
    }

    private void ApplyClockToUi()
    {
        ApplyPositionToUi(CurrentClockPosition());
    }

    private void ApplyPositionToUi(TimeSpan pos)
    {
        if (pos < TimeSpan.Zero) pos = TimeSpan.Zero;
        if (_clockDuration > TimeSpan.Zero && pos > _clockDuration)
            pos = _clockDuration;

        var percent = _clockDuration.TotalSeconds > 0
            ? Math.Clamp(pos.TotalSeconds / _clockDuration.TotalSeconds * 100.0, 0, 100)
            : 0;

        PositionText.Text = FormatClock(pos);
        DurationText.Text = _clockDuration > TimeSpan.Zero ? FormatClock(_clockDuration) : "--:--";
        if (!_isSeeking)
        {
            ProgressSlider.Value = percent;
            UpdateProgressWidths();
        }
    }

    private void ProgressSlider_BeginSeek(object sender, MouseButtonEventArgs e) => _isSeeking = true;

    private async void ProgressSlider_Seek(object sender, MouseButtonEventArgs e)
    {
        try
        {
            await _media.SeekAsync(ProgressSlider.Value / 100.0);
            await RefreshTrackAsync();
        }
        catch (Exception ex)
        {
            LogService.Warn("Seek failed: " + ex.Message);
            FooterStatus.Text = "Не удалось перемотать трек: " + ex.Message;
        }
        finally { _isSeeking = false; }
    }

    private void CopyCurrentTrack()
    {
        var text = string.IsNullOrWhiteSpace(_currentTitle) ? ""
            : string.IsNullOrWhiteSpace(_currentArtist) ? _currentTitle : $"{_currentArtist} — {_currentTitle}";
        if (string.IsNullOrEmpty(text)) return;
        try
        {
            System.Windows.Clipboard.SetText(text);
            FooterStatus.Text = "Скопировано: " + text;
        }
        catch { }
    }


    private void NavPlayer_Click(object sender, RoutedEventArgs e) => ShowPlayerView();

    private async void NavHistory_Click(object sender, RoutedEventArgs e) => await ShowHistoryViewAsync();

    private async void NavStatistics_Click(object sender, RoutedEventArgs e) => await ShowStatisticsViewAsync();

    private void NavSettings_Click(object sender, RoutedEventArgs e) => ShowSettingsView();

    private void ShowPlayerView()
    {
        PlayerView.Visibility = Visibility.Visible;
        HistoryView.Visibility = Visibility.Collapsed;
        StatisticsView.Visibility = Visibility.Collapsed;
        SettingsView.Visibility = Visibility.Collapsed;
        SetNavActive(NavPlayerBtn, NavHistoryBtn, NavStatisticsBtn, NavSettingsBtn);
    }

    private async Task ShowHistoryViewAsync()
    {
        PlayerView.Visibility = Visibility.Collapsed;
        HistoryView.Visibility = Visibility.Visible;
        StatisticsView.Visibility = Visibility.Collapsed;
        SettingsView.Visibility = Visibility.Collapsed;
        SetNavActive(NavHistoryBtn, NavPlayerBtn, NavStatisticsBtn, NavSettingsBtn);
        await LoadHistoryAsync();
        _lastHistoryRefreshUtc = DateTime.UtcNow;
    }

    private async Task ShowStatisticsViewAsync()
    {
        PlayerView.Visibility = Visibility.Collapsed;
        HistoryView.Visibility = Visibility.Collapsed;
        StatisticsView.Visibility = Visibility.Visible;
        SettingsView.Visibility = Visibility.Collapsed;
        SetNavActive(NavStatisticsBtn, NavPlayerBtn, NavHistoryBtn, NavSettingsBtn);
        await LoadStatisticsAsync();
        _lastAnalyticsRefreshUtc = DateTime.UtcNow;
    }

    private void ShowSettingsView()
    {
        PlayerView.Visibility = Visibility.Collapsed;
        HistoryView.Visibility = Visibility.Collapsed;
        StatisticsView.Visibility = Visibility.Collapsed;
        SettingsView.Visibility = Visibility.Visible;
        SetNavActive(NavSettingsBtn, NavPlayerBtn, NavHistoryBtn, NavStatisticsBtn);
        LoadSettingsIntoUi();
    }

    private static void SetNavActive(System.Windows.Controls.Button active, params System.Windows.Controls.Button[] inactive)
    {
        active.Style = (Style)System.Windows.Application.Current.Resources["AccentButton"];
        foreach (var b in inactive)
            b.Style = (Style)System.Windows.Application.Current.Resources["GhostButton"];
    }

    private async Task LoadHistoryAsync()
    {
        try
        {
            var items = await _history.GetTracksAsync(_historySort, 500);
            foreach (var item in items)
                item.IsCurrent = item.Title == _currentTitle && item.Artist == _currentArtist;
            HistoryGrid.ItemsSource = items;
            HistoryGrid.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            HistoryEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var (tracks, plays, totalSec) = await _history.GetSummaryAsync();
            HistorySummary.Text = $"Треков: {tracks:N0}   •   Прослушиваний: {plays:N0}   •   Время: {HistoryItem.FormatDuration(totalSec)}";
            UpdateHistorySortButtons();
        }
        catch (Exception ex)
        {
            LogService.Error("LoadHistory failed", ex);
            HistorySummary.Text = "Ошибка загрузки истории: " + ex.Message;
        }
    }

    private async Task LoadStatisticsAsync()
    {
        try
        {
            var days = await _history.GetDailyStatsAsync(30);
            var max = Math.Max(1, days.Select(x => x.TotalSeconds).DefaultIfEmpty(0).Max());
            DailyChartItems.ItemsSource = days.Select(x => new DailyChartItem
            {
                DayLabel = DateTime.ParseExact(x.Day, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture).ToString("dd.MM"),
                DurationLabel = x.TotalSeconds <= 0 ? "0" : x.TotalSeconds < 60
                    ? $"{x.TotalSeconds}с"
                    : x.TotalSeconds >= 3600 ? $"{x.TotalSeconds / 3600}ч" : (x.TotalSeconds / 60) + "м",
                TotalSeconds = x.TotalSeconds,
                BarHeight = x.TotalSeconds <= 0 ? 3 : Math.Max(8, 126.0 * x.TotalSeconds / max)
            }).ToList();

            var recent = days.Sum(x => x.TotalSeconds);
            var recentPlays = days.Sum(x => x.PlayCount);
            var activeDays = days.Count(x => x.TotalSeconds > 0);
            StatsTimeValue.Text = HistoryItem.FormatDuration(recent);
            StatsPlaysValue.Text = recentPlays.ToString("N0");
            StatsDaysValue.Text = activeDays + " / 30";
            AnalyticsCoverageText.Text = activeDays == 0
                ? "Точная дневная статистика начнёт заполняться после начала воспроизведения в этой версии. Старая суммарная история сохранена."
                : "Дневная статистика учитывает только фактические интервалы воспроизведения, зафиксированные после обновления.";

            var calendar = await _history.GetCalendarDaysAsync(_calendarYear, _calendarMonth);
            CalendarMonthLabel.Text = new DateTime(_calendarYear, _calendarMonth, 1).ToString("MMMM yyyy", System.Globalization.CultureInfo.GetCultureInfo("ru-RU"));
            CalendarItems.ItemsSource = calendar;
            ArtistsGrid.ItemsSource = await _history.GetTopArtistsAsync(20);
        }
        catch (Exception ex)
        {
            LogService.Error("LoadStatistics failed", ex);
            AnalyticsCoverageText.Text = "Не удалось загрузить статистику: " + ex.Message;
        }
    }

    private void UpdateStatisticsCoverageHint()
    {
        AnalyticsCoverageText.Text = "Статистика строится локально по сеансам воспроизведения. Старые накопленные секунды сохранены отдельно и не распределяются задним числом по датам.";
    }

    private void UpdateHistorySortButtons()
    {
        HistorySortTimeBtn.Style = (Style)System.Windows.Application.Current.Resources[
            _historySort == "time" ? "AccentButton" : "GhostButton"];
        HistorySortPlaysBtn.Style = (Style)System.Windows.Application.Current.Resources[
            _historySort == "plays" ? "AccentButton" : "GhostButton"];
        HistorySortNameBtn.Style = (Style)System.Windows.Application.Current.Resources[
            _historySort == "name" ? "AccentButton" : "GhostButton"];
    }

    private async void CalendarNavigate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button button && int.TryParse(button.Tag?.ToString(), out var delta))
        {
            var next = new DateTime(_calendarYear, _calendarMonth, 1).AddMonths(delta);
            _calendarYear = next.Year;
            _calendarMonth = next.Month;
            await LoadStatisticsAsync();
        }
    }

    private async void HistorySortTime_Click(object sender, RoutedEventArgs e)
    {
        _historySort = "time";
        await LoadHistoryAsync();
    }

    private async void HistorySortPlays_Click(object sender, RoutedEventArgs e)
    {
        _historySort = "plays";
        await LoadHistoryAsync();
    }

    private async void HistorySortName_Click(object sender, RoutedEventArgs e)
    {
        _historySort = "name";
        await LoadHistoryAsync();
    }

    private async void HistoryClear_Click(object sender, RoutedEventArgs e)
    {
        var result = System.Windows.MessageBox.Show(
            "Удалить всю историю прослушиваний? Перед очисткой приложение автоматически создаст резервную копию.",
            "Очистка истории", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning);
        if (result != System.Windows.MessageBoxResult.Yes) return;
        string backupPath;
        try
        {
            var backupDir = Path.Combine(SettingsService.AppDir, "backups");
            Directory.CreateDirectory(backupDir);
            backupPath = Path.Combine(backupDir, $"before-clear-{DateTime.Now:yyyyMMdd-HHmmss-fff}.db");
            await _history.CreateBackupAsync(backupPath);
        }
        catch (Exception ex)
        {
            FooterStatus.Text = "Очистка отменена: не удалось создать резервную копию. " + ex.Message;
            System.Windows.MessageBox.Show(FooterStatus.Text, "История не очищена",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            return;
        }
        if (_activeSessionId > 0)
        {
            try { await _history.EndListeningSessionAsync(_activeSessionId, DateTime.UtcNow); }
            catch (Exception ex) { LogService.Warn("Could not close active session before history clear: " + ex.Message); }
            _activeSessionId = 0;
        }
        try
        {
            await _history.ClearAllAsync();
        }
        catch (Exception ex)
        {
            FooterStatus.Text = "Не удалось очистить историю: " + ex.Message;
            System.Windows.MessageBox.Show(FooterStatus.Text, "Ошибка очистки",
                System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
            return;
        }

        // Keep the currently displayed song identity but detach it from the cleared database.
        // This avoids immediately recreating the just-cleared row or showing a false track-change toast.
        TrackInfo? current = null;
        try { current = await _media.GetCurrentTrackAsync(); }
        catch (Exception ex) { LogService.Warn("Could not refresh current media after history clear: " + ex.Message); }
        var now = DateTime.UtcNow;
        _activeIdentity = current is not null && !string.IsNullOrWhiteSpace(current.Title)
            ? $"{current.SourceAppId}|{current.Title}|{current.Artist}"
            : "";
        _currentTitle = current?.Title ?? "";
        _currentArtist = current?.Artist ?? "";
        _activeTrackId = 0;
        _activeSessionId = 0;
        _wasPlaying = false;
        _lastSampleUtc = now;
        ApplyTrackToUi(current);
        await LoadHistoryAsync();
        _lastHistoryRefreshUtc = DateTime.UtcNow;
        if (StatisticsView.Visibility == Visibility.Visible)
        {
            await LoadStatisticsAsync();
            _lastAnalyticsRefreshUtc = DateTime.UtcNow;
        }
        FooterStatus.Text = "История очищена. Резервная копия сохранена: " + backupPath;
    }

    private async void BackupDatabase_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "Резервная копия SQLite (*.db)|*.db",
                FileName = $"yandex-music-backup-{DateTime.Now:yyyyMMdd-HHmm}.db",
                AddExtension = true
            };
            if (dialog.ShowDialog() != true) return;
            await _history.CreateBackupAsync(dialog.FileName);
            FooterStatus.Text = "Резервная копия создана: " + dialog.FileName;
        }
        catch (Exception ex) { FooterStatus.Text = "Ошибка резервного копирования: " + ex.Message; }
    }

    private async void RestoreDatabase_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = "Резервная копия SQLite (*.db)|*.db", CheckFileExists = true };
        if (dialog.ShowDialog() != true) return;
        var answer = System.Windows.MessageBox.Show(
            "Восстановить выбранную базу? Текущая история будет предварительно сохранена в папку резервных копий.",
            "Восстановление истории", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning);
        if (answer != System.Windows.MessageBoxResult.Yes) return;

        try
        {
            var backupDir = Path.Combine(SettingsService.AppDir, "backups");
            Directory.CreateDirectory(backupDir);
            var safetyCopy = Path.Combine(backupDir, $"before-restore-{DateTime.Now:yyyyMMdd-HHmmss}.db");
            await _history.CreateBackupAsync(safetyCopy);
            if (_activeSessionId > 0)
            {
                try { await _history.EndListeningSessionAsync(_activeSessionId, DateTime.UtcNow); } catch { }
                _activeSessionId = 0;
            }
            await _history.RestoreBackupAsync(dialog.FileName);
            _activeIdentity = "";
            _activeTrackId = 0;
            _wasPlaying = false;
            await RefreshTrackAsync();
            await LoadHistoryAsync();
            FooterStatus.Text = "История восстановлена. Предыдущая база сохранена: " + safetyCopy;
        }
        catch (Exception ex) { FooterStatus.Text = "Ошибка восстановления: " + ex.Message; }
    }

    private async void Previous_Click(object sender, RoutedEventArgs e) => await _media.PreviousAsync();
    private async void Next_Click(object sender, RoutedEventArgs e) => await _media.NextAsync();
    private async void PlayPause_Click(object sender, RoutedEventArgs e) => await _media.TogglePlayPauseAsync();
    private async void Shuffle_Click(object sender, RoutedEventArgs e) => await _media.ToggleShuffleAsync();
    private async void Repeat_Click(object sender, RoutedEventArgs e) => await _media.CycleRepeatAsync();
    private void CopyTrack_Click(object sender, RoutedEventArgs e) => CopyCurrentTrack();

    private void StartupCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (_updatingStartup) return;
        try
        {
            StartupService.SetEnabled(StartupCheck.IsChecked == true);
            FooterStatus.Text = StartupCheck.IsChecked == true ? "Автозапуск включён" : "Автозапуск выключен";
        }
        catch (Exception ex)
        {
            FooterStatus.Text = "Не удалось изменить автозапуск: " + ex.Message;
            _updatingStartup = true;
            StartupCheck.IsChecked = StartupService.IsEnabled();
            _updatingStartup = false;
        }
    }

    private void SettingsChanged(object sender, EventArgs e)
    {
        if (_updatingSettings) return;
        SaveSettingsFromUi();
    }

    private void ApplyHotkeys_Click(object sender, RoutedEventArgs e) => SaveSettingsFromUi();
    private void MinimizeToTray_Click(object sender, RoutedEventArgs e) => Hide();
    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var path = LogService.GetLogPath();
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (!File.Exists(path)) File.WriteAllText(path, "");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex) { FooterStatus.Text = ex.Message; }
    }

    internal void AllowCloseForShutdown() => _allowClose = true;

    protected override void OnStateChanged(EventArgs e)
    {
        base.OnStateChanged(e);
        if (WindowState == WindowState.Minimized) Hide();
    }

    private void Cleanup()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        _historyMaintenanceTimer.Stop();

        try { SaveWindowBounds(); }
        catch (Exception ex) { LogService.Warn("Window bounds save during shutdown failed: " + ex.Message); }

        if (_activeSessionId > 0)
        {
            try { _history.EndListeningSessionAsync(_activeSessionId, DateTime.UtcNow).GetAwaiter().GetResult(); }
            catch (Exception ex) { LogService.Warn("Could not close active listening session: " + ex.Message); }
            _activeSessionId = 0;
        }
        try { _media.MediaChanged -= OnMediaChanged; } catch { }
        try { _hotkeys.Dispose(); } catch { }
        try { _media.Dispose(); } catch { }
        try { _tray.Dispose(); } catch { }

        // Do not dispose _refreshLock here: a queued media callback may still be unwinding.
        YandexMusicController.Services.MediaCommands.PreviousHandler = null;
        YandexMusicController.Services.MediaCommands.NextHandler = null;
        YandexMusicController.Services.MediaCommands.ToggleHandler = null;
        YandexMusicController.Services.MediaCommands.VolumeUpHandler = null;
        YandexMusicController.Services.MediaCommands.VolumeDownHandler = null;
        YandexMusicController.Services.MediaCommands.ShowHideHandler = null;
        YandexMusicController.Services.MediaCommands.ShuffleHandler = null;
        YandexMusicController.Services.MediaCommands.RepeatHandler = null;
    }

    private void ForceExit()
    {
        _allowClose = true;
        Cleanup();
        System.Windows.Application.Current.Shutdown();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_allowClose && SettingsService.Current.CloseToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        Cleanup();
        base.OnClosing(e);
        System.Windows.Application.Current.Shutdown();
    }
}
