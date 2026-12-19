# Changelog

## 1.2.3-Aether

### Removed
- Мини-плеер (кнопка навигации и `MiniPlayerWindow`) — оставлен один основной интерфейс.

### Fixed
- Прогресс трека: локальные часы без отката назад из-за лага GSMTC.
- Позиция toast всегда в правом верхнем углу основного монитора.
- Полное применение Theme Pack / акцентов; тёмные ScrollBar и ComboBox.
- Кэш обложек; время трека при отсутствии EndTime в GSMTC.
- Сборка: `AnimateTrackChange`, `UpdateProgressBar`, Delay(500) в тестах.

### Changed
- Визуальный refresh главного окна и toast (Aether Premium Dark).



## 1.2.3-Aether — 2026-12-19
- **Themes:** Switching from Warhammer / Crimson / Warface back to classic accents (yellow/blue/pink/green) now fully restores the Premium Dark palette (WindowBg, PanelBg, text colours, etc.). Previously only accent buttons changed.
- **UI white elements fixed:**
  - Complete dark `ScrollBar` control template (thumb no longer system-white).
  - Complete dark `ComboBox` + dropdown popup (theme selector panel no longer white).
- Visual consistency improved across all theme packs.
- README rewritten with clearer structure, theme table and fullscreen guidance.

## 1.2.2-Aether — 2026-12-15
- Corrected the WPF toast lifecycle: use `Window.Show()` instead of calling Win32 `ShowWindow` directly.
- Keep the notification non-activating and click-through while reasserting `HWND_TOPMOST` during its display interval.
- Preserve foreground-monitor placement and DPI handling for borderless fullscreen games.
- Guard the fade-out animation with a display generation so rapid track changes cannot hide a newer toast.
- Add actionable logging for toast dispatch, display, monitor placement and Win32 z-order failures.
- Add dedicated overlay regression checks and run the complete source/database suite in local build and CI.
- Qualify `System.Windows.Application` explicitly in the toast dispatcher to resolve the WPF/Windows Forms `Application` ambiguity reported by the Windows compiler (CS0104).

## Aether Premium visual refresh — 2026-12-15
- Unified semantic color tokens; palette-linked surfaces now use DynamicResource so all themes update consistently.
- Refined the main player proportions, album artwork, typography, navigation surface and table row spacing.
- Restyled the floating mini-player and track toast to share the same crisp, dark premium surface system.
- Added `tests/visual_refresh_smoke.py` and wired it into the local PowerShell build checks.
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
