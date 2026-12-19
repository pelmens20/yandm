"""Regression tests for the non-activating track toast used over borderless games."""
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
TOAST = (ROOT / "ToastWindow.xaml.cs").read_text(encoding="utf-8")
MAIN = (ROOT / "MainWindow.xaml.cs").read_text(encoding="utf-8")

# A WPF Window must be shown through Window.Show(), not by manually toggling its HWND.
# WPF and WinForms are both referenced; qualify Application to avoid CS0104.
assert "System.Windows.Application.Current?.Dispatcher" in TOAST
assert "var dispatcher = Application.Current?.Dispatcher" not in TOAST

assert "if (!toast.IsVisible)" in TOAST
assert "toast.Show();" in TOAST
assert "extern bool ShowWindow" not in TOAST
assert "ShowWindow(hwnd" not in TOAST
assert "toast.Visibility = Visibility.Visible" not in TOAST
assert "ShowActivated = false" in TOAST

# The overlay must not steal focus or receive game mouse input.
for token in ("WsExNoActivate", "WsExToolWindow", "WsExTransparent", "SwpNoActivate", "HwndTopMost"):
    assert token in TOAST, f"Missing overlay window style/flag: {token}"
assert "toast.Topmost = true" in TOAST
assert "toast._topmostTimer.Start()" in TOAST
assert "ForceTopmost()" in TOAST

# Use the monitor of the foreground game and handle per-monitor DPI.
assert "FullscreenDetect.GetForegroundFullscreenBounds()" in TOAST
assert "FullscreenDetect.GetForegroundMonitorBounds()" in TOAST
assert "GetDpiForWindow" in TOAST
assert "SetWindowPos(hwnd, HwndTopMost, x, y, 0, 0" in TOAST

# Notifications must not be hidden by the tray-balloon fullscreen preference.
track_start = MAIN.index("if (trackChanged)")
track_end = MAIN.index("else if (identity.Length == 0)", track_start)
track_path = MAIN[track_start:track_end]
assert "if (settings.ShowToastOnTrackChange)" in track_path
assert ("ToastWindow.ShowTrack(info.Title, info.Artist" in track_path) or ("GameOverlayToast.Show(info.Title, info.Artist" in track_path)
assert "if (!suppress" not in track_path
assert "Track toast skipped: disabled in settings." in track_path

# Guard against an older hide animation closing a newly displayed track toast.
assert "private long _displayVersion;" in TOAST
assert "toast._displayVersion++;" in TOAST
assert "if (displayVersion != _displayVersion) return;" in TOAST

# A missing dispatcher or a native positioning failure must leave a log entry.
assert "Track toast dispatch failed." in TOAST
assert "Track toast could not be displayed." in TOAST
assert "Win32 error" in TOAST

print("PASS: WPF Show lifecycle is used; direct ShowWindow calls are removed")
print("PASS: overlay is topmost, non-activating and click-through")
print("PASS: foreground game monitor and per-monitor DPI positioning remain")
print("PASS: fullscreen preference does not suppress the WPF track toast")
print("PASS: stale fade-out cannot hide a newer track notification")
print("PASS: toast display and Win32 failures are logged")
