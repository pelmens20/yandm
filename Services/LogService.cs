using System.IO;

namespace YandexMusicController.Services;

public static class LogService
{
    private static readonly object Gate = new();
    private static readonly string LogDir = Path.Combine(SettingsService.AppDir, "logs");
    private static readonly string LogPath = Path.Combine(LogDir, "app.log");

    public static void Info(string message) => Write("INFO", message, null);
    public static void Warn(string message) => Write("WARN", message, null);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            Directory.CreateDirectory(LogDir);
            var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} [{level}] {message}";
            if (ex is not null)
                line += $" | {ex.GetType().Name}: {ex.Message}";
            lock (Gate)
            {
                File.AppendAllText(LogPath, line + Environment.NewLine);
                TrimIfHuge();
            }
        }
        catch { /* never throw from logger */ }
    }

    private static void TrimIfHuge()
    {
        try
        {
            var fi = new FileInfo(LogPath);
            if (!fi.Exists || fi.Length < 2_000_000) return;
            var lines = File.ReadAllLines(LogPath);
            if (lines.Length > 2000)
                File.WriteAllLines(LogPath, lines.Skip(lines.Length - 1500));
        }
        catch { }
    }

    public static string GetLogPath() => LogPath;
}
