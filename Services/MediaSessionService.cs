using System.IO;
using System.Windows.Media.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;
using YandexMusicController.Models;

namespace YandexMusicController.Services;

public sealed class MediaSessionService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private CancellationTokenSource? _pollCts;
    private Task? _pollTask;
    private volatile bool _disposed;
    private string _lastSignature = "";
    private GlobalSystemMediaTransportControlsSession? _selectedSession;
    private GlobalSystemMediaTransportControlsSession? _subscribedSession;
    private string _lastThumbKey = "";
    private BitmapImage? _cachedThumb;

    public event EventHandler? MediaChanged;
    public string Status { get; private set; } = "Инициализация медиасеансов Windows…";

    public async Task InitializeAsync()
    {
        if (_disposed) return;

        try
        {
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            // Dispose may run while the WinRT manager request is in flight.
            // Do not attach callbacks or resurrect state after shutdown has begun.
            if (_disposed) return;

            _manager = manager;
            manager.CurrentSessionChanged += (_, _) =>
            {
                Resubscribe();
                RaiseChanged();
            };
            manager.SessionsChanged += (_, _) =>
            {
                Resubscribe();
                RaiseChanged();
            };
            Resubscribe();
            Status = "Медиасеансы Windows доступны";
        }
        catch (UnauthorizedAccessException)
        {
            Status = "Нет доступа к медиасеансам (запустите приложение обычным пользователем, не из повышенных прав)";
        }
        catch (Exception ex)
        {
            Status = "Не удалось подключить медиасеансы: " + ex.Message;
        }
    }

    private void Resubscribe()
    {
        if (_disposed) return;

        try
        {
            if (_subscribedSession is not null)
            {
                _subscribedSession.MediaPropertiesChanged -= OnSessionMediaChanged;
                _subscribedSession.PlaybackInfoChanged -= OnSessionPlaybackChanged;
                _subscribedSession.TimelinePropertiesChanged -= OnSessionTimelineChanged;
                _subscribedSession = null;
            }

            var session = SelectSession();
            if (session is not null)
            {
                session.MediaPropertiesChanged += OnSessionMediaChanged;
                session.PlaybackInfoChanged += OnSessionPlaybackChanged;
                session.TimelinePropertiesChanged += OnSessionTimelineChanged;
                _subscribedSession = session;
            }
        }
        catch { /* best-effort */ }
    }

    private void OnSessionMediaChanged(GlobalSystemMediaTransportControlsSession sender, object args) => RaiseChanged();
    private void OnSessionPlaybackChanged(GlobalSystemMediaTransportControlsSession sender, object args) => RaiseChanged();
    private void OnSessionTimelineChanged(GlobalSystemMediaTransportControlsSession sender, object args) => RaiseChanged();

    private GlobalSystemMediaTransportControlsSession? SelectSession()
    {
        if (_disposed || _manager is null) return null;

        var sessions = _manager.GetSessions();
        bool IsYandexSession(GlobalSystemMediaTransportControlsSession candidate)
        {
            var id = candidate.SourceAppUserModelId ?? "";
            return id.Contains("Yandex.Music", StringComparison.OrdinalIgnoreCase)
                || id.Contains("YandexMusic", StringComparison.OrdinalIgnoreCase)
                || id.Contains("yandex", StringComparison.OrdinalIgnoreCase);
        }

        // Prefer the active Yandex Music session when both the desktop client and
        // another Yandex media source have registered with Windows.
        _selectedSession = sessions.FirstOrDefault(s => IsYandexSession(s)
            && s.GetPlaybackInfo()?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing)
            ?? sessions.FirstOrDefault(IsYandexSession);

        return _selectedSession;
    }

    public void StartPolling()
    {
        if (_disposed || _pollCts is not null) return;

        var cts = new CancellationTokenSource();
        var token = cts.Token; // Capture before the source can be disposed.
        _pollCts = cts;

        _pollTask = Task.Run(async () =>
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    var track = await GetCurrentTrackAsync();
                    var signature = track is null
                        ? ""
                        : $"{track.SourceAppId}|{track.Title}|{track.Artist}|{track.IsPlaying}|{(int)(track.Position.TotalMilliseconds / 250)}|{(int)track.Duration.TotalSeconds}";
                    // While playing, always push UI updates so the progress bar can move.
                    if (signature != _lastSignature || track?.IsPlaying == true)
                    {
                        _lastSignature = signature;
                        RaiseChanged();
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch { }

                try { await Task.Delay(500, token); }
                catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            }
        });
    }

    public async Task<TrackInfo?> GetCurrentTrackAsync()
    {
        if (_disposed) return null;

        try
        {
            var session = SelectSession();
            if (session is null)
            {
                Status = "Медиасеанс не найден. Запустите Яндекс Музыку.";
                return null;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            var playbackInfo = session.GetPlaybackInfo();
            var state = playbackInfo?.PlaybackStatus;
            var timeline = session.GetTimelineProperties();

            var title = props?.Title ?? "";
            var artist = props?.Artist ?? "";
            var startTime = timeline?.StartTime ?? TimeSpan.Zero;
            var endTime = timeline?.EndTime ?? TimeSpan.Zero;
            var maxSeek = timeline?.MaxSeekTime ?? TimeSpan.Zero;
            var position = timeline?.Position ?? TimeSpan.Zero;

            // Duration: prefer EndTime-StartTime, then MaxSeekTime (some players only expose this).
            var duration = TimeSpan.Zero;
            if (endTime > startTime)
                duration = endTime - startTime;
            else if (maxSeek > TimeSpan.Zero)
                duration = maxSeek;

            // Never wipe position when duration is unknown — Yandex often omits EndTime.
            if (position < startTime)
                position = TimeSpan.Zero;
            else
                position = position - startTime;

            if (duration > TimeSpan.Zero && position > duration)
                position = duration;
            if (position < TimeSpan.Zero)
                position = TimeSpan.Zero;

            BitmapImage? thumb = null;
            var thumbKey = $"{title}|{artist}";
            if (thumbKey == _lastThumbKey && _cachedThumb is not null)
            {
                thumb = _cachedThumb;
            }
            else if (props?.Thumbnail is not null)
            {
                var loaded = await LoadThumbnailAsync(props.Thumbnail);
                if (loaded is not null)
                {
                    thumb = loaded;
                    _lastThumbKey = thumbKey;
                    _cachedThumb = loaded;
                }
                else if (thumbKey == _lastThumbKey)
                {
                    // Keep previous cover if a transient load failed.
                    thumb = _cachedThumb;
                }
            }
            else if (thumbKey == _lastThumbKey)
            {
                // Session sometimes returns null thumbnail between updates — keep cache.
                thumb = _cachedThumb;
            }

            Status = "Источник: " + (session.SourceAppUserModelId ?? "unknown");
            bool? shuffle = playbackInfo is null ? null : playbackInfo.IsShuffleActive;
            var repeat = playbackInfo?.AutoRepeatMode?.ToString();

            return new TrackInfo
            {
                Title = title,
                Artist = artist,
                IsPlaying = state == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                SourceAppId = session.SourceAppUserModelId ?? "",
                Position = position,
                Duration = duration,
                Thumbnail = thumb,
                ShuffleActive = shuffle,
                RepeatMode = repeat
            };
        }
        catch (Exception ex)
        {
            Status = "Ошибка чтения медиасеанса: " + ex.Message;
            return null;
        }
    }

    private static async Task<BitmapImage?> LoadThumbnailAsync(IRandomAccessStreamReference reference)
    {
        try
        {
            using var stream = await reference.OpenReadAsync();
            var streamSize = stream.Size;
            if (streamSize == 0 || streamSize > 8_000_000) return null;
            var size = checked((uint)streamSize);

            using var reader = new DataReader(stream);
            await reader.LoadAsync(size);
            var bytes = new byte[checked((int)size)];
            reader.ReadBytes(bytes);

            using var ms = new MemoryStream(bytes);
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public async Task PreviousAsync() => await SendAsync(s => s.TrySkipPreviousAsync());
    public async Task NextAsync() => await SendAsync(s => s.TrySkipNextAsync());
    public async Task TogglePlayPauseAsync() => await SendAsync(s => s.TryTogglePlayPauseAsync());

    public async Task SeekAsync(double progress01)
    {
        try
        {
            var session = SelectSession();
            if (session is null) return;
            var timeline = session.GetTimelineProperties();
            var start = timeline?.StartTime ?? TimeSpan.Zero;
            var end = timeline?.EndTime ?? TimeSpan.Zero;
            var duration = end > start ? end - start : TimeSpan.Zero;
            if (duration <= TimeSpan.Zero) return;
            var target = start + TimeSpan.FromSeconds(duration.TotalSeconds * Math.Clamp(progress01, 0, 1));
            await session.TryChangePlaybackPositionAsync(target.Ticks);
        }
        catch { }
        RaiseChanged();
    }

    public async Task ToggleShuffleAsync()
    {
        try
        {
            var session = SelectSession();
            if (session is null) return;
            var info = session.GetPlaybackInfo();
            var current = info?.IsShuffleActive == true;
            await session.TryChangeShuffleActiveAsync(!current);
        }
        catch (Exception ex) { LogService.Error("Shuffle failed", ex); }
        RaiseChanged();
    }

    public async Task CycleRepeatAsync()
    {
        try
        {
            var session = SelectSession();
            if (session is null) return;
            var info = session.GetPlaybackInfo();
            var mode = info?.AutoRepeatMode ?? Windows.Media.MediaPlaybackAutoRepeatMode.None;
            var next = mode switch
            {
                Windows.Media.MediaPlaybackAutoRepeatMode.None => Windows.Media.MediaPlaybackAutoRepeatMode.Track,
                Windows.Media.MediaPlaybackAutoRepeatMode.Track => Windows.Media.MediaPlaybackAutoRepeatMode.List,
                _ => Windows.Media.MediaPlaybackAutoRepeatMode.None
            };
            await session.TryChangeAutoRepeatModeAsync(next);
        }
        catch (Exception ex) { LogService.Error("Repeat failed", ex); }
        RaiseChanged();
    }

    public async Task VolumeUpAsync() => await Task.Run(() => SimulateKey(0xAF));
    public async Task VolumeDownAsync() => await Task.Run(() => SimulateKey(0xAE));

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    private static void SimulateKey(byte vk)
    {
        const uint KeyeventfExtendedkey = 0x0001;
        const uint KeyeventfKeyup = 0x0002;
        keybd_event(vk, 0, KeyeventfExtendedkey, UIntPtr.Zero);
        keybd_event(vk, 0, KeyeventfExtendedkey | KeyeventfKeyup, UIntPtr.Zero);
    }

    private async Task SendAsync(Func<GlobalSystemMediaTransportControlsSession, Windows.Foundation.IAsyncOperation<bool>> command)
    {
        if (_disposed) return;

        try
        {
            var session = SelectSession();
            if (session is null)
            {
                Status = "Нет доступного медиасеанса";
                RaiseChanged();
                return;
            }

            var success = await command(session);
            Status = success
                ? "Команда отправлена: " + (session.SourceAppUserModelId ?? "")
                : "Приложение не приняло команду";
        }
        catch (Exception ex)
        {
            Status = "Ошибка команды: " + ex.Message;
        }
        RaiseChanged();
    }

    private void RaiseChanged()
    {
        if (!_disposed) MediaChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            if (_subscribedSession is not null)
            {
                _subscribedSession.MediaPropertiesChanged -= OnSessionMediaChanged;
                _subscribedSession.PlaybackInfoChanged -= OnSessionPlaybackChanged;
                _subscribedSession.TimelinePropertiesChanged -= OnSessionTimelineChanged;
            }
        }
        catch { }
        _subscribedSession = null;
        _selectedSession = null;
        _cachedThumb = null;
        _manager = null;

        // Cancel now, but do not dispose the source while the polling task may still
        // be unwinding. The token was captured before the task started, and disposal
        // is deferred until that task has completed.
        var cts = _pollCts;
        var pollTask = _pollTask;
        _pollCts = null;
        _pollTask = null;

        if (cts is null) return;

        try { cts.Cancel(); } catch (ObjectDisposedException) { }

        if (pollTask is null || pollTask.IsCompleted)
        {
            cts.Dispose();
        }
        else
        {
            _ = pollTask.ContinueWith(
                completed =>
                {
                    _ = completed.Exception; // Observe a possible background fault.
                    cts.Dispose();
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }
}
