using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace YandexMusicController.Services;

public sealed class AppSettings
{
    public string HotkeyPrevious { get; set; } = "Ctrl+Alt+Left";
    public string HotkeyNext { get; set; } = "Ctrl+Alt+Right";
    public string HotkeyToggle { get; set; } = "Ctrl+Alt+Space";
    public string HotkeyVolumeUp { get; set; } = "Ctrl+Alt+Up";
    public string HotkeyVolumeDown { get; set; } = "Ctrl+Alt+Down";
    public string HotkeyShowHide { get; set; } = "Ctrl+Alt+M";

    public bool CloseToTray { get; set; } = true;
    public bool ShowToastOnTrackChange { get; set; } = true;
    public bool ShowBalloonOnTrackChange { get; set; } = true;
    public bool SuppressNotificationsWhenFullscreen { get; set; } = true;
    public bool AlwaysOnTop { get; set; } = false;
    /// <summary>
/// Accent / theme id.
/// Legacy: yellow | blue | pink | green
/// Aether Theme Packs: warhammer | crimson | warface
/// </summary>
public string AccentTheme { get; set; } = "yellow";
    public double UiScale { get; set; } = 1.0;

    public double? WindowLeft { get; set; }
    public double? WindowTop { get; set; }
    public double? WindowWidth { get; set; }
    public double? WindowHeight { get; set; }

    public double? MiniPlayerLeft { get; set; }
    public double? MiniPlayerTop { get; set; }
    public double MiniPlayerWidth { get; set; } = 430;
    public double MiniPlayerHeight { get; set; } = 150;
    public bool MiniPlayerTopmost { get; set; } = true;

    public double VolumeStep { get; set; } = 0.05;
}

public static class SettingsService
{
    public static string AppDir { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "YandexMusicController");

    private static readonly string PathFile = Path.Combine(AppDir, "settings.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    private static AppSettings? _cached;

    public static AppSettings Current
    {
        get
        {
            if (_cached is not null) return _cached;
            _cached = Load();
            return _cached;
        }
    }

    public static AppSettings Load()
    {
        try
        {
            Directory.CreateDirectory(AppDir);
            foreach (var candidate in new[] { PathFile, PathFile + ".bak" })
            {
                if (!File.Exists(candidate)) continue;
                try
                {
                    var json = File.ReadAllText(candidate);
                    var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOpts);
                    if (loaded is not null)
                    {
                        _cached = loaded;
                        return loaded;
                    }
                }
                catch (Exception ex)
                {
                    LogService.Warn($"Settings file '{Path.GetFileName(candidate)}' could not be loaded: {ex.Message}");
                    if (candidate == PathFile)
                    {
                        var quarantine = PathFile + ".corrupt-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
                        try { File.Move(PathFile, quarantine, true); } catch { /* keep the original if it cannot be moved */ }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            LogService.Error("Settings load failed", ex);
        }

        var defaults = new AppSettings();
        _cached = defaults;
        return defaults;
    }

    public static void Save(AppSettings? settings = null)
    {
        try
        {
            Directory.CreateDirectory(AppDir);
            var s = settings ?? Current;
            var temporary = PathFile + ".tmp";
            var backup = PathFile + ".bak";
            var json = JsonSerializer.Serialize(s, JsonOpts);
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            using (var writer = new StreamWriter(stream))
            {
                writer.Write(json);
                writer.Flush();
                stream.Flush(true);
            }
            if (File.Exists(PathFile))
            {
                try { File.Replace(temporary, PathFile, backup, true); }
                catch (PlatformNotSupportedException) { File.Copy(PathFile, backup, true); File.Move(temporary, PathFile, true); }
                catch (IOException) { File.Copy(PathFile, backup, true); File.Move(temporary, PathFile, true); }
            }
            else File.Move(temporary, PathFile);
            _cached = s;
        }
        catch (Exception ex)
        {
            LogService.Error("Settings save failed", ex);
        }
    }

    public static void Reload()
    {
        _cached = null;
        _ = Current;
    }
}
