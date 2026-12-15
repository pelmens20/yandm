# Changelog

## Aether Premium visual refresh and packaging repair — 2026-12-15
- Unified semantic color tokens; palette-linked surfaces now use DynamicResource so all themes update consistently.
- Refined the main player proportions, album artwork, typography, navigation, history rows, mini-player and track toast.
- Fixed duplicate WPF generated classes caused by recovery snapshots being picked up by SDK default item globs.
- Added explicit MSBuild exclusions for backup snapshots and Git metadata.
- Added project-structure regression checks; local and CI builds now run all five smoke suites.
- Updated GitHub Actions majors and synchronized the visible launcher version with 1.2.1-Aether.
- Preserved playback logic, keyboard shortcuts, history sorting, SQLite data and user settings.


## 1.2.1-Aether — 2026-12-15
- Fixed track-toast suppression in fullscreen: the in-game popup remains enabled; the existing fullscreen preference now suppresses only the tray balloon.
- Position the toast on the foreground monitor using physical monitor coordinates and per-window DPI.
- Added automatic, backup-first retention: 30 days for inactive track history and daily aggregates; 15 days for closed detailed listening sessions.
- Run database maintenance at startup and every 24 hours; a failed backup prevents deletion.
- Run the Windows build and regression checks for pull requests as well as pushes to the main branches.
- Documented the Windows limitation of external overlays in exclusive DirectX fullscreen.

## 1.2.0-Aether — 2026-11-29
- Prepared for embedding into the Aether gaming desktop shell.
- Extended `ThemeService` with full Aether Theme Packs:
  - Warhammer 40k (imperial gold, charcoal, gothic)
  - Crimson (blood-red horror)
  - Warface (tactical graphite + amber)
- Added `ApplyAetherTheme(string themeId)` public API for host applications.
- Added `AETHER_INTEGRATION.md` with architecture notes, public API and embedding recommendations.
- Settings accept both legacy accents and Aether theme ids.
- Version bumped to 1.2.0-Aether.

## 1.1.1
- Fixed build on PCs without Python: optional Python smoke tests are skipped when no working Python 3 interpreter is detected.
- Detects the Windows Microsoft Store `python.exe` execution alias and does not mistake it for an installed interpreter.
- Tries `py -3`, `python3`, then `python`.
- Keeps the .NET SDK check and Windows x64 publish mandatory.

## 1.1.0 — 2026-11-27

### Interface
- Removed the blurred album-art background and translucent overlay from the main window.
- Added opaque dark surfaces, pixel snapping, display text formatting and high-quality album-art scaling.
- Removed Compact Mode from navigation, settings, layout and code-behind. The independent floating Mini Player remains available.
- Added a dedicated Statistics navigation page containing daily listening charts, a monthly calendar and top artists.
- Improved the floating mini-player: resizing, remembered geometry and a topmost pin toggle.

### Listening history
- Reduced the History page to three sort choices: total listening time, play count and title.
- Removed filters, search, favorites controls, row deletion and export buttons from the History page.
- Kept the SQLite schema and stored data compatible with older versions. Existing favorite data is retained in the database but is no longer exposed in the simplified History page.
- Added case-insensitive alphabetical sorting by track title, then artist.
- Clearing history now creates a timestamped SQLite backup first. If backup creation fails, deletion is cancelled.
- Clearing the current history does not immediately recreate the currently playing track or emit a false track-change notification. Tracking resumes on the next track change.

### Preserved features
- Yandex Windows GSMTC session targeting and global hotkeys.
- Floating mini-player and animated local visualizer.
- Tray controls, notifications, settings, startup behaviour and local-only SQLite storage.
- Existing v0.6 and v1.0.x history data and additive migrations.

### Tests
- Expanded static smoke tests for the v1.1 UI contract, XAML handlers, removed compact-mode references, sort actions and backup-before-clear behaviour.
- SQLite migration and session-accounting regression tests pass.
- Windows WPF compilation and live GSMTC integration still require a Windows runner.
