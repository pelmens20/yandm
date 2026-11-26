# Build and test status — Yandex Music Controller 1.1.0

## Source checks

- `python tests/static_smoke.py` — PASS.
- `python tests/sqlite_migration_smoke.py` — PASS.
- XAML/project/manifest XML parsing — PASS (also included in static smoke test).
- XAML event-handler and `x:Name` consistency — PASS (also included in static smoke test).
- History sorting query contract and backup-before-clear contract — PASS (static regression guards).
- Removed compact mode and removed blurred background — PASS (static regression guards).

## Windows build

Not executed in the current Linux build environment: `dotnet` and the Windows Desktop/WPF targeting environment are unavailable. Run `start.bat` or the GitHub Actions workflow on Windows with .NET SDK 8.0 or newer to produce `publish\YandexMusicController.exe`.

## Runtime integration

Live Yandex Music GSMTC session selection, global hotkeys, tray interactions, mini-player positioning and Windows toast notifications still require an interactive Windows test.
