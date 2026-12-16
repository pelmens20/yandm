"""Check release source shape and keep backup/patch artifacts out of the project."""
from pathlib import Path
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
PROJECT = ET.parse(ROOT / "YandexMusicController.csproj").getroot()
DEFAULT_EXCLUDES = PROJECT.find("./PropertyGroup/DefaultItemExcludes")
assert DEFAULT_EXCLUDES is not None
for token in ("**/backup-*/**", "**/.backup-*/**", "**/.git/**"):
    assert token in (DEFAULT_EXCLUDES.text or ""), f"Missing project exclusion: {token}"

for name in ("App.xaml", "MainWindow.xaml", "MiniPlayerWindow.xaml", "ToastWindow.xaml"):
    tree = ET.parse(ROOT / name)
    xclasses = [element.attrib.get("{http://schemas.microsoft.com/winfx/2006/xaml}Class")
                for element in tree.iter()
                if "{http://schemas.microsoft.com/winfx/2006/xaml}Class" in element.attrib]
    assert len(xclasses) == 1, f"{name} must contain exactly one x:Class"

for child in ROOT.iterdir():
    if child.is_dir():
        assert not child.name.startswith("backup-") and not child.name.startswith(".backup-"), child

for stale in ("APPLY_UPDATE.ps1", "APPLY_VISUAL_REFRESH.cmd", "APPLY_VISUAL_REFRESH.ps1",
              "apply_visual_refresh.py", "RECOVER_VISUAL_REFRESH.cmd", "RECOVER_VISUAL_REFRESH.py",
              "Repair-Hotfix-Compatibility.ps1", "apply-yandm-update.ps1", "visual_refresh_smoke.py"):
    assert not (ROOT / stale).exists(), f"Obsolete helper remains: {stale}"

print("PASS: backup folders excluded from SDK globs and absent from release tree")
print("PASS: each WPF entry XAML has exactly one x:Class")
print("PASS: obsolete patch utilities are absent")
