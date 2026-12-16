from pathlib import Path
import re
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
required = [
    'YandexMusicController.csproj', 'App.xaml', 'App.xaml.cs',
    'MainWindow.xaml', 'MainWindow.xaml.cs', 'MiniPlayerWindow.xaml', 'ToastWindow.xaml.cs', 'Services/FullscreenDetect.cs',
    'MiniPlayerWindow.xaml.cs', 'Services/MediaSessionService.cs',
    'Services/HotkeyService.cs', 'Services/HistoryService.cs',
    'Services/StartupService.cs', 'Services/TrayService.cs',
    'Services/SettingsService.cs', 'Models/TrackInfo.cs',
    'start.bat', 'start-hidden.vbs', 'build.ps1', 'README.md', 'CHANGELOG.md',
    '.github/workflows/windows-build.yml', 'tests/sqlite_migration_smoke.py'
]
for name in required:
    assert (ROOT / name).is_file(), f'Missing required file: {name}'

for name in ['YandexMusicController.csproj', 'App.xaml', 'MainWindow.xaml',
             'MiniPlayerWindow.xaml', 'ToastWindow.xaml', 'app.manifest']:
    ET.parse(ROOT / name)

for name in ['MainWindow', 'MiniPlayerWindow']:
    xaml = (ROOT / f'{name}.xaml').read_text(encoding='utf-8')
    code = (ROOT / f'{name}.xaml.cs').read_text(encoding='utf-8')
    handlers = set(re.findall(
        r'\b(?:Click|Checked|Unchecked|SelectionChanged|PreviewMouseLeftButtonDown|'
        r'PreviewMouseLeftButtonUp|MouseDoubleClick|MouseLeftButtonDown|TextChanged)="([A-Za-z_][A-Za-z0-9_]*)"', xaml))
    for handler in handlers:
        assert re.search(r'\b' + re.escape(handler) + r'\s*\(', code), f'{name}: missing handler {handler}'
    names = re.findall(r'x:Name="([^"]+)"', xaml)
    assert len(names) == len(set(names)), f'{name}: duplicate x:Name'

hotkeys = (ROOT / 'Services/HotkeyService.cs').read_text(encoding='utf-8')
for token in ['RegisterHotKey', 'UnregisterHotKey', 'конфликт: комбинация уже назначена', 'modifiers != 0']:
    assert token in hotkeys, f'Missing hotkey implementation: {token}'

history = (ROOT / 'Services/HistoryService.cs').read_text(encoding='utf-8')
for token in ['TouchTrackAsync', 'StartListeningSessionAsync', 'AddSessionListeningTimeAsync',
              'EndListeningSessionAsync', 'GetDailyStatsAsync', 'GetCalendarDaysAsync',
              'CreateBackupAsync', 'RestoreBackupAsync', 'UNIQUE(Title, Artist)', 'DailyListening',
              'CleanupExpiredDataAsync', 'HistoryRetentionDays = 30', 'SessionRetentionDays = 15',
              'before-auto-cleanup-', 'julianday(LastPlayedUtc)']:
    assert token in history, f'Missing history feature: {token}'
assert '"name" => "Title COLLATE NOCASE ASC, Artist COLLATE NOCASE ASC"' in history, 'History must support case-insensitive title sort'

media = (ROOT / 'Services/MediaSessionService.cs').read_text(encoding='utf-8')
assert 'Contains("yandex"' in media, 'Media session selection must explicitly target Yandex'
assert 'GetCurrentSession()' not in media, 'Must not fall back to another player/browser'

main_code = (ROOT / 'MainWindow.xaml.cs').read_text(encoding='utf-8')
# Prevent the ambiguous type/name regressions reported previously.
assert 'SetNavActive(System.Windows.Controls.Button active, params System.Windows.Controls.Button[] inactive)' in main_code
assert 'YandexMusicController.Services.MediaCommands.' in main_code
assert not re.search(r'(?<![.\w])MediaCommands\.', main_code)
assert 'new Microsoft.Win32.SaveFileDialog' in main_code
assert 'new Microsoft.Win32.OpenFileDialog' in main_code
assert not re.search(r'new\s+(?:SaveFileDialog|OpenFileDialog)\b', main_code)
assert 'sender is System.Windows.Controls.Button button' in main_code
track_change_start = main_code.index('if (trackChanged)')
track_change_end = main_code.index('else if (identity.Length == 0)', track_change_start)
track_change_code = main_code[track_change_start:track_change_end]
assert 'if (settings.ShowToastOnTrackChange)' in track_change_code
assert 'ToastWindow.ShowTrack(info.Title, info.Artist);' in track_change_code
assert 'if (!suppress)' not in track_change_code, 'Fullscreen suppression must not hide the track toast'
assert 'if (settings.ShowBalloonOnTrackChange && !suppressBalloon)' in track_change_code
assert 'RunHistoryMaintenanceAsync' in main_code and '_historyMaintenanceTimer.Start()' in main_code
cleanup_start = history.index('CleanupExpiredDataAsync')
cleanup_end = history.index('// Compatibility method for older callers.', cleanup_start)
cleanup_code = history[cleanup_start:cleanup_end]
assert cleanup_code.index('CreateBackupAsync') < cleanup_code.index('using var tx'), 'Automatic deletion must back up first'
assert 'EndedUtc IS NULL' in cleanup_code, 'An active session must protect its track from retention deletion'

theme = (ROOT / 'Services/ThemeService.cs').read_text(encoding='utf-8')
assert 'ThemePalette' in theme
assert 'ApplyAetherTheme' in theme
assert 'warhammer' in theme and 'crimson' in theme and 'warface' in theme
# Prefer fully-qualified or using-aliased Color from System.Windows.Media
assert 'System.Windows.Media' in theme or 'using System.Windows.Media' in theme

# v1.1 visual contract: opaque crisp surface, with no album-art blur or acrylic veil.
main_xaml = (ROOT / 'MainWindow.xaml').read_text(encoding='utf-8')
assert 'BlurEffect' not in main_xaml and 'BgArt' not in main_xaml, 'Main player must not apply a blurred album-art background'
assert 'Background="{DynamicResource WindowBg}"' in main_xaml or 'Background="{StaticResource WindowBg}"' in main_xaml
assert 'SnapsToDevicePixels="True"' in main_xaml and 'TextOptions.TextFormattingMode="Display"' in main_xaml
assert 'RenderOptions.BitmapScalingMode="HighQuality"' in main_xaml
assert 'VisualizerHost' in main_xaml and 'MiniPlayerBtn' in main_xaml

# Compact mode is removed from UI, state, and code-behind.
for token in ['CompactView', 'CompactBtn', 'Compact_Click', 'EnterCompactMode', 'ExitCompactMode',
              'CompactAcrylic', 'StartCompact', 'CompactPlayBtn', 'CompactProgressFill']:
    assert token not in main_xaml and token not in main_code, f'Compact mode residue: {token}'
settings = (ROOT / 'Services/SettingsService.cs').read_text(encoding='utf-8')
assert 'CompactAcrylic' not in settings and 'StartCompact' not in settings

# History page must expose exactly three sort actions and a clear action, no filter/export/favorites UI.
start = main_xaml.index('<!-- ================= HISTORY ================= -->')
end = main_xaml.index('<!-- ================= STATISTICS ================= -->')
history_view = main_xaml[start:end]
for name in ['HistorySortTime_Click', 'HistorySortPlays_Click', 'HistorySortName_Click', 'HistoryClear_Click']:
    assert f'Click="{name}"' in history_view, f'Missing simplified history action: {name}'
for removed in ['HistorySearch', 'HistoryDays_Click', 'HistoryFavorite', 'HistoryExport', 'HistoryDelete', 'HistoryTab']:
    assert removed not in history_view, f'Removed history control is still visible: {removed}'
assert 'NavStatisticsBtn' in main_xaml and 'StatisticsView' in main_xaml
assert 'StatsPanel' in main_xaml and 'CalendarPanel' in main_xaml and 'ArtistsGrid' in main_xaml
assert 'HistoryFavoritesBtn' not in main_xaml

# Safe clear contract: backup is created before destructive deletion and failure prevents clearing.
clear_start = main_code.index('private async void HistoryClear_Click')
clear_end = main_code.index('private async void BackupDatabase_Click', clear_start)
clear_handler = main_code[clear_start:clear_end]
assert clear_handler.index('CreateBackupAsync') < clear_handler.index('ClearAllAsync')
assert 'before-clear-' in clear_handler and 'Очистка отменена' in clear_handler
assert 'Could not refresh current media after history clear' in clear_handler, 'History clear must tolerate a GSMTC refresh failure after deletion'
assert 'Резервная копия сохранена:' in clear_handler, 'History clear should show the backup location'

# Statistics refresh separately from history and remain locally collected.
assert 'private async Task LoadStatisticsAsync()' in main_code
assert 'GetTopArtistsAsync(20)' in main_code and 'GetCalendarDaysAsync' in main_code
mini_code = (ROOT / 'MiniPlayerWindow.xaml.cs').read_text(encoding='utf-8')
mini_xaml = (ROOT / 'MiniPlayerWindow.xaml').read_text(encoding='utf-8')
fullscreen = (ROOT / 'Services/FullscreenDetect.cs').read_text(encoding='utf-8')
toast_code = (ROOT / 'ToastWindow.xaml.cs').read_text(encoding='utf-8')
assert 'GetForegroundMonitorBounds' in fullscreen and 'GetWindowThreadProcessId' in fullscreen
assert 'GetForegroundMonitorBounds' in toast_code and 'GetDpiForWindow' in toast_code
assert 'HwndTopMost, x, y, 0, 0' in toast_code
assert 'окно трека остаётся' in main_xaml
for token in ['MiniPlayerLeft', 'MiniPlayerTop', 'MiniPlayerWidth', 'MiniPlayerHeight', 'MiniPlayerTopmost']:
    assert token in mini_code and token in (ROOT / 'Services/SettingsService.cs').read_text(encoding='utf-8')
assert 'ResizeMode="CanResizeWithGrip"' in mini_xaml and 'PinButton_Click' in mini_xaml
assert 'RestorePlacement()' in mini_code and 'SavePlacement()' in mini_code and 'HideAndSave()' in mini_code
assert '_miniPlayer.HideAndSave()' in main_code
assert 'StatisticsView.Visibility == Visibility.Visible' in main_code

# Build scripts and CI version must agree.
project = (ROOT / 'YandexMusicController.csproj').read_text(encoding='utf-8')
assert '<Version>1.2.2-Aether</Version>' in project
assert 'Publishing Yandex Music Controller' in (ROOT / 'start.bat').read_text(encoding='utf-8')
assert 'Version=' in (ROOT / 'build.ps1').read_text(encoding='utf-8')
workflow = (ROOT / '.github/workflows/windows-build.yml').read_text(encoding='utf-8')
assert 'dotnet-version: 10.0.x' in workflow
assert 'pull_request:' in workflow

build_script = (ROOT / 'build.ps1').read_text(encoding='utf-8')
assert 'tests\\static_smoke.py' in build_script and 'tests\\sqlite_migration_smoke.py' in build_script
assert '$sdkVersion.Major -lt 8' in build_script
assert 'Find-UsablePython' in build_script and "@{ Name = 'py'; PrefixArgs = @('-3') }" in build_script
assert "'python3'" in build_script and "'python'" in build_script
assert 'Microsoft Store execution-alias stub' in build_script
assert 'Optional Python regression tests are skipped' in build_script
assert 'dotnet publish' in build_script and 'dotnet publish failed.' in build_script
assert 'Always build from current sources' in (ROOT / 'start.bat').read_text(encoding='utf-8')

for name in ['start.bat', 'start-hidden.vbs']:
    assert not (ROOT / name).read_bytes().startswith(b'\xef\xbb\xbf'), f'{name} has UTF-8 BOM'
hidden = (ROOT / 'start-hidden.vbs').read_text(encoding='utf-8')
assert hidden.index('If fso.FileExists(app) Then') < hidden.index('where dotnet')
assert ' --background' in hidden

print('PASS: required source files exist')
print('PASS: project, application, all XAML and manifest XML parse')
print('PASS: XAML event handlers and x:Name declarations are consistent')
print('PASS: Yandex GSMTC target selection and global hotkeys remain')
print('PASS: prior Button, Color, MediaCommands and file-dialog compiler ambiguities remain resolved')
print('PASS: player uses crisp opaque surfaces without BlurEffect')
print('PASS: compact mode is removed from all visible and executable UI logic')
print('PASS: history contains only time/count/name sorting and clear action')
print('PASS: clear history makes an automatic backup before deletion')
print('PASS: statistics, calendar and top artists have a separate navigation page')
print('PASS: animated local visualizer remains wired')
print('PASS: floating mini-player supports resize, position memory and topmost pin toggle')
print('PASS: SQLite session accounting, backup/restore and legacy migration remain')
print('PASS: Windows x64 build metadata and .NET SDK 8+ requirement are consistent')
print('NOTE: Windows compilation and live GSMTC integration must be executed on Windows.')
