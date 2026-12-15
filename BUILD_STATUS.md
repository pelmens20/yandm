# Build status — v1.2.1-Aether

## Included changes
- Premium dark visual refresh with a shared dynamic palette across the main window, history table, mini-player and track toast.
- Borderless-fullscreen toast placement follows the foreground monitor and accounts for per-window DPI. The fullscreen preference suppresses the tray balloon, not the in-game toast.
- Automatic backup-first history maintenance: track history and daily aggregates are retained for 30 days; closed detailed sessions for 15 days. Active sessions protect their tracks.
- GSMTC polling cancellation and shutdown lifetime safeguards.
- Explicit MSBuild exclusions prevent recovery snapshots and Git metadata from being compiled as application files.
- Local build and Windows CI run project-structure, static UI, SQLite, hotfix and visual regression suites.

## Validation status
- Python source, XAML/XML, structure and SQLite regression suites are executed in the packaging environment.
- Windows self-contained `win-x64` publish is configured in `build.ps1` and GitHub Actions.
- WPF compilation, WinRT GSMTC behaviour, tray integration and mixed-DPI overlay behaviour still require a Windows 10/11 machine; they are not claimed as tested by the Linux packaging run.

## Important fullscreen limitation
An external WPF window cannot be guaranteed to appear above an application's exclusive DirectX fullscreen surface. The popup is designed for normal desktop windows and borderless fullscreen. For exclusive fullscreen, use the game's borderless/windowed fullscreen mode.
