from pathlib import Path
import re
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
APP = (ROOT / "App.xaml").read_text(encoding="utf-8-sig")
MAIN = (ROOT / "MainWindow.xaml").read_text(encoding="utf-8-sig")
MINI = (ROOT / "MiniPlayerWindow.xaml").read_text(encoding="utf-8-sig")
TOAST = (ROOT / "ToastWindow.xaml").read_text(encoding="utf-8-sig")
THEME = (ROOT / "Services/ThemeService.cs").read_text(encoding="utf-8-sig")

for name in ("App.xaml", "MainWindow.xaml", "MiniPlayerWindow.xaml", "ToastWindow.xaml"):
    ET.parse(ROOT / name)

for key in ("ControlBg", "ControlBorder", "CardInset", "TableAlt", "AccentForeground", "TextSoft", "MiniControlButton"):
    assert f'x:Key="{key}"' in APP, f"Missing design token/style: {key}"
for control_style in ("ComboBox", "ComboBoxItem", "DataGridRow", "DataGridColumnHeader"):
    assert f'<Style TargetType="{control_style}">' in APP, f"Missing premium control style: {control_style}"

for key in ("WindowBg", "PanelBg", "Accent", "TextMain", "TextMuted"):
    assert f'{{DynamicResource {key}}}' in MAIN, f"MainWindow must use dynamic theme resource: {key}"

assert 'Height="760" Width="1200"' in MAIN
assert 'MinHeight="640" MinWidth="980"' in MAIN
assert 'CornerRadius="16"' in MAIN and 'CornerRadius="20"' in MAIN
assert 'RowHeight="54"' in MAIN
for nav_glyph in ("▣ Мини-плеер", "♫ Плеер", "◷ История", "▥ Статистика", "⚙ Настройки"):
    assert nav_glyph in MAIN, f"Missing navigation label: {nav_glyph}"
assert 'Style="{StaticResource MiniControlButton}"' in MINI
assert '{DynamicResource PanelBg}' in MINI and '{DynamicResource BorderSubtle}' in MINI
assert '{DynamicResource PanelBg}' in TOAST and '{DynamicResource Accent}' in TOAST
for key in ("ControlBg", "ControlBorder", "CardInset", "TableAlt", "AccentForeground", "TextSoft"):
    assert f'app.Resources["{key}"]' in THEME, f"ThemeService must update {key} for selected palettes"
assert 'BlurEffect' not in MAIN and 'BlurEffect' not in MINI and 'BlurEffect' not in TOAST

color_keys = r"WindowBg|PanelBg|PanelBgElevated|Accent|AccentColor|AccentSoft|AccentHover|TextMain|TextMuted|TextDim|BorderSubtle|Success|Danger|ProgressTrack|ProgressFill"
for name, content in (("MainWindow.xaml", MAIN), ("MiniPlayerWindow.xaml", MINI), ("ToastWindow.xaml", TOAST)):
    assert not re.search(r"\{StaticResource (?:" + color_keys + r")\}", content), f"Static palette reference remains in {name}"

print("PASS: all redesigned XAML files parse")
print("PASS: semantic theme tokens and mini-player control style exist")
print("PASS: main window dimensions, navigation surface and spacing contract")
print("PASS: mini-player and toast use the shared dynamic palette")
print("PASS: no blurred/acrylic backgrounds were introduced")
print("PASS: palette references update when theme changes")
