using System.Windows;
using System.Windows.Media;

namespace YandexMusicController.Services;

/// <summary>
/// Theme engine for YandexMusicController.
/// Supports legacy accent themes + full Aether Theme Packs (Warhammer 40k / Crimson / Warface).
/// Designed so the same service can be reused when the player is embedded as a widget inside Aether.
/// </summary>
public static class ThemeService
{
    // Fully-qualified Color avoids CS0104 ambiguity with System.Drawing.Color
    // (project has both UseWPF and UseWindowsForms).
    public sealed record ThemePalette(
        string Id,
        string DisplayName,
        System.Windows.Media.Color Accent,
        System.Windows.Media.Color AccentHover,
        System.Windows.Media.Color WindowBg,
        System.Windows.Media.Color PanelBg,
        System.Windows.Media.Color PanelBgElevated,
        System.Windows.Media.Color TextMain,
        System.Windows.Media.Color TextMuted,
        System.Windows.Media.Color TextDim,
        System.Windows.Media.Color BorderSubtle,
        System.Windows.Media.Color ProgressTrack,
        System.Windows.Media.Color Success,
        System.Windows.Media.Color Danger);

    // Legacy simple accents (kept for backward compatibility)
    private static readonly Dictionary<string, System.Windows.Media.Color> LegacyAccents = new(StringComparer.OrdinalIgnoreCase)
    {
        ["yellow"] = System.Windows.Media.Color.FromRgb(0xFF, 0xCC, 0x00),
        ["blue"]   = System.Windows.Media.Color.FromRgb(0x4F, 0xA3, 0xFF),
        ["pink"]   = System.Windows.Media.Color.FromRgb(0xFF, 0x6B, 0x9D),
        ["green"]  = System.Windows.Media.Color.FromRgb(0x6B, 0xCB, 0x8A),
    };

    /// <summary>
    /// Full Aether Theme Packs as defined in Aether_docs/03_THEMES.md
    /// </summary>
    public static readonly IReadOnlyDictionary<string, ThemePalette> AetherThemes =
        new Dictionary<string, ThemePalette>(StringComparer.OrdinalIgnoreCase)
        {
            ["warhammer"] = new ThemePalette(
                Id: "warhammer",
                DisplayName: "Warhammer 40k",
                Accent: System.Windows.Media.Color.FromRgb(0xC9, 0xA2, 0x27),          // worn imperial gold
                AccentHover: System.Windows.Media.Color.FromRgb(0xE0, 0xB8, 0x3A),
                WindowBg: System.Windows.Media.Color.FromRgb(0x0A, 0x09, 0x08),         // charcoal black + warm undertone
                PanelBg: System.Windows.Media.Color.FromRgb(0x14, 0x12, 0x10),
                PanelBgElevated: System.Windows.Media.Color.FromRgb(0x1C, 0x18, 0x14),
                TextMain: System.Windows.Media.Color.FromRgb(0xE8, 0xE0, 0xD0),         // dirty white / ash
                TextMuted: System.Windows.Media.Color.FromRgb(0xA8, 0x9C, 0x88),
                TextDim: System.Windows.Media.Color.FromRgb(0x6E, 0x64, 0x54),
                BorderSubtle: System.Windows.Media.Color.FromRgb(0x3A, 0x32, 0x28),
                ProgressTrack: System.Windows.Media.Color.FromRgb(0x2A, 0x24, 0x1C),
                Success: System.Windows.Media.Color.FromRgb(0x6B, 0xCB, 0x8A),
                Danger: System.Windows.Media.Color.FromRgb(0x8B, 0x1A, 0x1A)            // dark blood red
            ),

            ["crimson"] = new ThemePalette(
                Id: "crimson",
                DisplayName: "Crimson",
                Accent: System.Windows.Media.Color.FromRgb(0xB0, 0x1A, 0x2A),           // deep blood red
                AccentHover: System.Windows.Media.Color.FromRgb(0xD0, 0x2A, 0x3A),
                WindowBg: System.Windows.Media.Color.FromRgb(0x08, 0x05, 0x06),         // almost black + dark red-brown
                PanelBg: System.Windows.Media.Color.FromRgb(0x12, 0x0A, 0x0C),
                PanelBgElevated: System.Windows.Media.Color.FromRgb(0x1A, 0x0E, 0x10),
                TextMain: System.Windows.Media.Color.FromRgb(0xE8, 0xDC, 0xD8),         // warm light gray
                TextMuted: System.Windows.Media.Color.FromRgb(0xA8, 0x90, 0x8C),
                TextDim: System.Windows.Media.Color.FromRgb(0x70, 0x58, 0x55),
                BorderSubtle: System.Windows.Media.Color.FromRgb(0x3A, 0x22, 0x24),
                ProgressTrack: System.Windows.Media.Color.FromRgb(0x28, 0x14, 0x16),
                Success: System.Windows.Media.Color.FromRgb(0x6B, 0xCB, 0x8A),
                Danger: System.Windows.Media.Color.FromRgb(0xE0, 0x40, 0x40)
            ),

            ["warface"] = new ThemePalette(
                Id: "warface",
                DisplayName: "Warface",
                Accent: System.Windows.Media.Color.FromRgb(0xE0, 0x8A, 0x2A),           // muted amber-orange
                AccentHover: System.Windows.Media.Color.FromRgb(0xF0, 0xA0, 0x40),
                WindowBg: System.Windows.Media.Color.FromRgb(0x0E, 0x10, 0x12),         // dark graphite / wet concrete
                PanelBg: System.Windows.Media.Color.FromRgb(0x16, 0x18, 0x1C),
                PanelBgElevated: System.Windows.Media.Color.FromRgb(0x1E, 0x22, 0x28),
                TextMain: System.Windows.Media.Color.FromRgb(0xF0, 0xF2, 0xF4),         // white / light gray
                TextMuted: System.Windows.Media.Color.FromRgb(0x9A, 0xA4, 0xB0),
                TextDim: System.Windows.Media.Color.FromRgb(0x6A, 0x74, 0x80),
                BorderSubtle: System.Windows.Media.Color.FromRgb(0x2E, 0x34, 0x3C),
                ProgressTrack: System.Windows.Media.Color.FromRgb(0x24, 0x28, 0x30),
                Success: System.Windows.Media.Color.FromRgb(0x6B, 0xCB, 0x8A),
                Danger: System.Windows.Media.Color.FromRgb(0xE5, 0x73, 0x73)
            ),
        };

    /// <summary>
    /// Current active Aether theme id (null / empty when using legacy accent only).
    /// </summary>
    public static string? CurrentAetherThemeId { get; private set; }

    /// <summary>
    /// Applies a full Aether theme pack. Falls back to legacy yellow if unknown.
    /// Safe to call from Aether host when the music widget is embedded.
    /// </summary>

    /// <summary>
    /// Keep SystemColors.* brushes in sync so default WPF chrome (dropdowns, grids, scroll hosts)
    /// never falls back to pure white when a theme changes.
    /// </summary>
    private static void ApplySystemChrome(System.Windows.ResourceDictionary resources,
        System.Windows.Media.Color windowBg,
        System.Windows.Media.Color panelBg,
        System.Windows.Media.Color panelElev,
        System.Windows.Media.Color textMain,
        System.Windows.Media.Color textMuted,
        System.Windows.Media.Color border,
        System.Windows.Media.Color accentSoft)
    {
        void Set(object key, System.Windows.Media.Color color)
            => resources[key] = new SolidColorBrush(color);

        Set(System.Windows.SystemColors.WindowBrushKey, panelBg);
        Set(System.Windows.SystemColors.WindowTextBrushKey, textMain);
        Set(System.Windows.SystemColors.ControlBrushKey, panelElev);
        Set(System.Windows.SystemColors.ControlTextBrushKey, textMain);
        Set(System.Windows.SystemColors.ControlLightBrushKey, panelElev);
        Set(System.Windows.SystemColors.ControlLightLightBrushKey, panelBg);
        Set(System.Windows.SystemColors.ControlDarkBrushKey, border);
        Set(System.Windows.SystemColors.ControlDarkDarkBrushKey, windowBg);
        Set(System.Windows.SystemColors.HighlightBrushKey, accentSoft);
        Set(System.Windows.SystemColors.HighlightTextBrushKey, textMain);
        Set(System.Windows.SystemColors.GrayTextBrushKey, textMuted);
        Set(System.Windows.SystemColors.MenuBrushKey, panelElev);
        Set(System.Windows.SystemColors.MenuTextBrushKey, textMain);
        Set(System.Windows.SystemColors.InactiveSelectionHighlightBrushKey, border);
    }

    public static void ApplyAetherTheme(string themeId)
    {
        try
        {
            if (!AetherThemes.TryGetValue(themeId, out var palette))
            {
                // fallback
                ApplyAccent("yellow");
                CurrentAetherThemeId = null;
                return;
            }

            CurrentAetherThemeId = palette.Id;
            var app = System.Windows.Application.Current;
            if (app?.Resources is null) return;

            // Core palette
            app.Resources["AccentColor"]       = palette.Accent;
            app.Resources["Accent"]            = new SolidColorBrush(palette.Accent);
            app.Resources["AccentHover"]       = new SolidColorBrush(palette.AccentHover);
            app.Resources["AccentSoft"]        = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x33, palette.Accent.R, palette.Accent.G, palette.Accent.B));
            app.Resources["ProgressFill"]      = new SolidColorBrush(palette.Accent);

            app.Resources["WindowBg"]          = new SolidColorBrush(palette.WindowBg);
            app.Resources["PanelBg"]           = new SolidColorBrush(palette.PanelBg);
            app.Resources["PanelBgElevated"]   = new SolidColorBrush(palette.PanelBgElevated);
            app.Resources["TextMain"]          = new SolidColorBrush(palette.TextMain);
            app.Resources["TextMuted"]         = new SolidColorBrush(palette.TextMuted);
            app.Resources["TextDim"]           = new SolidColorBrush(palette.TextDim);
            app.Resources["BorderSubtle"]      = new SolidColorBrush(palette.BorderSubtle);
            app.Resources["ProgressTrack"]     = new SolidColorBrush(palette.ProgressTrack);
            app.Resources["Success"]           = new SolidColorBrush(palette.Success);
            app.Resources["Danger"]            = new SolidColorBrush(palette.Danger);
            app.Resources["ControlBg"] = new SolidColorBrush(palette.PanelBgElevated);
            app.Resources["ControlBorder"] = new SolidColorBrush(palette.BorderSubtle);
            app.Resources["CardInset"] = new SolidColorBrush(palette.PanelBg);
            app.Resources["TableAlt"] = new SolidColorBrush(palette.WindowBg);
            app.Resources["AccentForeground"] = new SolidColorBrush(palette.WindowBg);
            app.Resources["TextSoft"] = new SolidColorBrush(palette.TextMuted);

            ApplySystemChrome(
                app.Resources,
                palette.WindowBg,
                palette.PanelBg,
                palette.PanelBgElevated,
                palette.TextMain,
                palette.TextMuted,
                palette.BorderSubtle,
                System.Windows.Media.Color.FromArgb(0x33, palette.Accent.R, palette.Accent.G, palette.Accent.B));

            LogService.Info($"Aether theme applied: {palette.DisplayName}");
        }
        catch (Exception ex)
        {
            LogService.Error("Aether theme apply failed", ex);
        }
    }

    /// <summary>
    /// Legacy accent-only theme (yellow / blue / pink / green).
    /// Always restores the full Classic Premium Dark palette so switching
    /// away from Warhammer / Crimson / Warface does not leave their backgrounds.
    /// </summary>
    public static void ApplyAccent(string theme)
    {
        try
        {
            // If the string matches an Aether theme — prefer full palette
            if (AetherThemes.ContainsKey(theme))
            {
                ApplyAetherTheme(theme);
                return;
            }

            if (!LegacyAccents.TryGetValue(theme, out var c))
                c = LegacyAccents["yellow"];

            CurrentAetherThemeId = null;
            var app = System.Windows.Application.Current;
            if (app?.Resources is null) return;

            // Full classic dark base (must reset every surface when leaving Aether packs)
            var windowBg     = System.Windows.Media.Color.FromRgb(0x08, 0x0A, 0x0E);
            var panelBg      = System.Windows.Media.Color.FromRgb(0x12, 0x16, 0x1E);
            var panelElev    = System.Windows.Media.Color.FromRgb(0x1A, 0x20, 0x30);
            var textMain     = System.Windows.Media.Color.FromRgb(0xF3, 0xF4, 0xF6);
            var textMuted    = System.Windows.Media.Color.FromRgb(0x9A, 0xA3, 0xB2);
            var textDim      = System.Windows.Media.Color.FromRgb(0x6B, 0x73, 0x80);
            var borderSubtle = System.Windows.Media.Color.FromRgb(0x2A, 0x31, 0x40);
            var progressTrack= System.Windows.Media.Color.FromRgb(0x2A, 0x31, 0x40);

            app.Resources["AccentColor"]       = c;
            app.Resources["Accent"]            = new SolidColorBrush(c);
            app.Resources["AccentHover"]       = new SolidColorBrush(System.Windows.Media.Color.FromRgb(
                (byte)Math.Min(255, c.R + 20),
                (byte)Math.Min(255, c.G + 20),
                (byte)Math.Min(255, c.B + 10)));
            app.Resources["AccentSoft"]        = new SolidColorBrush(System.Windows.Media.Color.FromArgb(0x33, c.R, c.G, c.B));
            app.Resources["ProgressFill"]      = new SolidColorBrush(c);

            app.Resources["WindowBg"]          = new SolidColorBrush(windowBg);
            app.Resources["PanelBg"]           = new SolidColorBrush(panelBg);
            app.Resources["PanelBgElevated"]   = new SolidColorBrush(panelElev);
            app.Resources["TextMain"]          = new SolidColorBrush(textMain);
            app.Resources["TextMuted"]         = new SolidColorBrush(textMuted);
            app.Resources["TextDim"]           = new SolidColorBrush(textDim);
            app.Resources["BorderSubtle"]      = new SolidColorBrush(borderSubtle);
            app.Resources["ProgressTrack"]     = new SolidColorBrush(progressTrack);
            app.Resources["Success"]           = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0x6B, 0xCB, 0x8A));
            app.Resources["Danger"]            = new SolidColorBrush(System.Windows.Media.Color.FromRgb(0xE5, 0x73, 0x73));

            app.Resources["ControlBg"]         = new SolidColorBrush(panelElev);
            app.Resources["ControlBorder"]     = new SolidColorBrush(borderSubtle);
            app.Resources["CardInset"]         = new SolidColorBrush(panelBg);
            app.Resources["TableAlt"]          = new SolidColorBrush(windowBg);
            app.Resources["AccentForeground"]  = new SolidColorBrush(windowBg);
            app.Resources["TextSoft"]          = new SolidColorBrush(textMuted);

            ApplySystemChrome(
                app.Resources,
                windowBg,
                panelBg,
                panelElev,
                textMain,
                textMuted,
                borderSubtle,
                System.Windows.Media.Color.FromArgb(0x33, c.R, c.G, c.B));

            LogService.Info($"Classic accent theme applied: {theme}");
        }
        catch (Exception ex)
        {
            LogService.Error("Theme apply failed", ex);
        }
    }

    /// <summary>
    /// Returns all available theme ids for UI (legacy + Aether).
    /// </summary>
    public static IReadOnlyList<string> GetAvailableThemeIds()
    {
        var list = new List<string>(LegacyAccents.Keys);
        list.AddRange(AetherThemes.Keys);
        return list;
    }

    public static string GetDisplayName(string themeId)
    {
        if (AetherThemes.TryGetValue(themeId, out var p))
            return p.DisplayName;
        return themeId switch
        {
            "yellow" => "Жёлтый",
            "blue"   => "Синий",
            "pink"   => "Розовый",
            "green"  => "Зелёный",
            _        => themeId
        };
    }
}
