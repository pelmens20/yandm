using System.Windows;
using System.Windows.Media;

namespace YandexMusicController.Services;

public static class ThemeService
{
    private static readonly Dictionary<string, System.Windows.Media.Color> Accents = new(StringComparer.OrdinalIgnoreCase)
    {
        ["yellow"] = System.Windows.Media.Color.FromRgb(0xFF, 0xCC, 0x00),
        ["blue"] = System.Windows.Media.Color.FromRgb(0x4F, 0xA3, 0xFF),
        ["pink"] = System.Windows.Media.Color.FromRgb(0xFF, 0x6B, 0x9D),
        ["green"] = System.Windows.Media.Color.FromRgb(0x6B, 0xCB, 0x8A),
    };

    public static void ApplyAccent(string theme)
    {
        try
        {
            if (!Accents.TryGetValue(theme, out var c))
                c = Accents["yellow"];
            var app = System.Windows.Application.Current;
            if (app?.Resources is null) return;
            app.Resources["AccentColor"] = c;
            app.Resources["Accent"] = new SolidColorBrush(c);
            app.Resources["AccentHover"] = new SolidColorBrush(System.Windows.Media.Color.FromRgb(
                (byte)Math.Min(255, c.R + 20),
                (byte)Math.Min(255, c.G + 20),
                (byte)Math.Min(255, c.B + 10)));
            app.Resources["AccentSoft"] = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x33, c.R, c.G, c.B));
            app.Resources["ProgressFill"] = new SolidColorBrush(c);
        }
        catch (Exception ex)
        {
            LogService.Error("Theme apply failed", ex);
        }
    }
}
