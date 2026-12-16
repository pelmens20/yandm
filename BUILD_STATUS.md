# Build status — v1.2.2-Aether

## Included changes
- Track notifications use the WPF `Window.Show()` lifecycle; the previous direct `ShowWindow` path is removed.
- The toast remains non-activating and click-through, with `HWND_TOPMOST` reasserted during its short display interval.
- Foreground game monitor placement and per-monitor DPI logic are preserved.
- A display-generation guard prevents an older fade-out animation from hiding a newer notification.
- Toast failures are logged without track metadata to `%LOCALAPPDATA%\YandexMusicController\logs\app.log`.
- The toast dispatcher explicitly references `System.Windows.Application`, avoiding CS0104 ambiguity with `System.Windows.Forms.Application`.
- Existing GSMTC playback, tray, SQLite history, statistics and settings remain unchanged.

## Validation
- Source/XML, UI wiring, SQLite migration, overlay contract, polling lifetime and visual style tests are included in the local build and Windows CI workflow.
- Python source and SQLite tests can run in this environment. A Windows WPF publish and live in-game overlay check still require Windows 10/11.

## Display limitation
An external desktop window cannot be guaranteed above exclusive DirectX fullscreen or a game/driver path that bypasses normal DWM z-order. Use the game's **Borderless / Fullscreen Windowed** mode. The toast is topmost, non-activating and mouse-click-through; it does not inject code into the game.
