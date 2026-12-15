"""Guard against source snapshots and patch artifacts entering the WPF project."""
from pathlib import Path
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
PROJECT = ROOT / "YandexMusicController.csproj"
project_text = PROJECT.read_text(encoding="utf-8-sig")
project_xml = ET.fromstring(project_text)

# MSBuild's default Compile/Page globs must explicitly ignore accidental backup trees.
excludes = project_xml.find("./PropertyGroup/DefaultItemExcludes")
assert excludes is not None, "DefaultItemExcludes is required"
for pattern in ("**/backup-*/**", "**/.backup-*/**", "**/.git/**"):
    assert pattern in (excludes.text or ""), f"Missing SDK exclusion: {pattern}"
compile_remove = " ".join(node.attrib.get("Remove", "") for node in project_xml.findall(".//Compile"))
page_remove = " ".join(node.attrib.get("Remove", "") for node in project_xml.findall(".//Page"))
assert "**/backup-*/**/*.cs" in compile_remove and "**/.backup-*/**/*.cs" in compile_remove
assert "**/backup-*/**/*.xaml" in page_remove and "**/.backup-*/**/*.xaml" in page_remove

for child in ROOT.iterdir():
    if child.is_dir() and (child.name.startswith("backup-") or child.name.startswith(".backup-")):
        raise AssertionError(f"Recovery snapshot must not be stored in project root: {child.name}")

# The four application XAML roots must each declare a single matching class.
expected = {
    "App.xaml": "YandexMusicController.App",
    "MainWindow.xaml": "YandexMusicController.MainWindow",
    "MiniPlayerWindow.xaml": "YandexMusicController.MiniPlayerWindow",
    "ToastWindow.xaml": "YandexMusicController.ToastWindow",
}
XAML_NS = "{http://schemas.microsoft.com/winfx/2006/xaml}Class"
for filename, class_name in expected.items():
    tree = ET.parse(ROOT / filename)
    root = tree.getroot()
    assert root.attrib.get(XAML_NS) == class_name, f"Unexpected x:Class in {filename}"
    assert sum(1 for element in tree.iter() if XAML_NS in element.attrib) == 1, f"Duplicate x:Class in {filename}"

# Keep obsolete patch/recovery utilities out of the distributable project.
obsolete = (
    "APPLY_UPDATE.ps1", "APPLY_VISUAL_REFRESH.cmd", "APPLY_VISUAL_REFRESH.ps1",
    "RECOVER_VISUAL_REFRESH.cmd", "RECOVER_VISUAL_REFRESH.py",
    "Repair-Hotfix-Compatibility.ps1", "apply-yandm-update.ps1", "apply_visual_refresh.py",
)
for filename in obsolete:
    assert not (ROOT / filename).exists(), f"Obsolete patch utility remains: {filename}"

print("PASS: SDK excludes backup snapshots and Git metadata")
print("PASS: no backup snapshot folders remain in project root")
print("PASS: exactly one application x:Class per XAML entry point")
print("PASS: obsolete patch/recovery utilities have been removed")
