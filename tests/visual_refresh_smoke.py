"""Visual contract smoke checks for the Aether UI refresh (without mini-player)."""
from pathlib import Path
import re
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
MAIN = (ROOT / "MainWindow.xaml").read_text(encoding="utf-8-sig")
TOAST = (ROOT / "ToastWindow.xaml").read_text(encoding="utf-8-sig")
THEME = (ROOT / "Services/ThemeService.cs").read_text(encoding="utf-8")
APP = (ROOT / "App.xaml").read_text(encoding="utf-8-sig")

for name in ("App.xaml", "MainWindow.xaml", "ToastWindow.xaml"):
    ET.parse(ROOT / name)

assert ('Height="760" Width="1200"' in MAIN) or ('Height="780" Width="1220"' in MAIN)
assert ('MinHeight="640" MinWidth="980"' in MAIN) or ('MinHeight="660" MinWidth="1000"' in MAIN)
assert ('CornerRadius="16"' in MAIN or 'CornerRadius="18"' in MAIN) and (
    'CornerRadius="20"' in MAIN or 'CornerRadius="22"' in MAIN)
assert 'RowHeight="54"' in MAIN
for nav_glyph in ("♫ Плеер", "◷ История", "▥ Статистика", "⚙ Настройки"):
    assert nav_glyph in MAIN, f"Missing navigation label: {nav_glyph}"
assert "▣ Мини-плеер" not in MAIN
assert "MiniPlayerBtn" not in MAIN

assert '{DynamicResource PanelBg}' in TOAST and '{DynamicResource Accent}' in TOAST
for key in ("ControlBg", "ControlBorder", "CardInset", "TableAlt", "AccentForeground", "TextSoft"):
    assert f'app.Resources["{key}"]' in THEME, f"ThemeService must update {key} for selected palettes"
assert 'BlurEffect' not in MAIN and 'BlurEffect' not in TOAST

color_keys = r"WindowBg|PanelBg|PanelBgElevated|Accent|AccentColor|AccentSoft|AccentHover|TextMain|TextMuted|TextDim|BorderSubtle|Success|Danger|ProgressTrack|ProgressFill"
for name, content in (("MainWindow.xaml", MAIN), ("ToastWindow.xaml", TOAST)):
    assert not re.search(r"\{StaticResource (?:" + color_keys + r")\}", content), f"Static palette reference remains in {name}"

assert 'MiniControlButton' in APP  # style may remain for other controls

print("PASS: all redesigned XAML files parse")
print("PASS: semantic theme tokens exist")
print("PASS: main window dimensions, navigation surface and spacing contract")
print("PASS: toast uses the shared dynamic palette")
print("PASS: mini-player navigation entry is removed")
print("PASS: no blurred/acrylic backgrounds were introduced")
print("PASS: palette references update when theme changes")
