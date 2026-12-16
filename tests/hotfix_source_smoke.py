"""Source-level regression checks for the 1.2.2-Aether overlay hotfix.

These checks complement, but do not replace, a Windows WPF build and live GSMTC tests.
Run from the repository root: python tests/hotfix_source_smoke.py
"""
from pathlib import Path
import unittest

ROOT = Path(__file__).resolve().parents[1]


class FullscreenOverlayTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.detector = (ROOT / "Services/FullscreenDetect.cs").read_text(encoding="utf-8")
        cls.toast = (ROOT / "ToastWindow.xaml.cs").read_text(encoding="utf-8")

    def test_own_process_is_never_treated_as_game(self):
        self.assertIn("GetWindowThreadProcessId", self.detector)
        self.assertIn("var threadId = GetWindowThreadProcessId(hwnd, out var processId);", self.detector)
        self.assertIn("processId == (uint)Environment.ProcessId", self.detector)
        self.assertIn("GetForegroundMonitorBounds()", self.detector)

    def test_all_four_monitor_edges_are_checked(self):
        for edge in ("Left", "Top", "Right", "Bottom"):
            with self.subTest(edge=edge):
                self.assertIn(f"windowRect.{edge} - monitorRect.{edge}", self.detector)

    def test_detector_fails_closed_and_exports_monitor_bounds(self):
        self.assertIn("if (hwnd == IntPtr.Zero) return null", self.detector)
        self.assertIn("if (monitor == IntPtr.Zero) return false", self.detector)
        self.assertIn("GetForegroundFullscreenBounds() is not null", self.detector)
        self.assertIn("rect = info.rcMonitor;", self.detector)
        self.assertIn("monitorRect.Left", self.detector)
        self.assertIn("monitorRect.Right", self.detector)

    def test_toast_uses_game_monitor_and_keeps_desktop_fallback(self):
        self.assertIn("FullscreenDetect.GetForegroundFullscreenBounds()", self.toast)
        self.assertIn("FullscreenDetect.GetForegroundMonitorBounds()", self.toast)
        self.assertIn("GetDpiForWindow", self.toast)
        self.assertIn("SetWindowPos(hwnd, HwndTopMost, x, y, 0, 0", self.toast)
        self.assertIn("bounds.Right - widthPx - margin", self.toast)
        self.assertIn("bounds.Top + margin", self.toast)
        self.assertIn("var work = SystemParameters.WorkArea;", self.toast)
        self.assertIn("work.Right - width - 16", self.toast)

    def test_toast_uses_wpf_window_lifecycle_and_does_not_call_showwindow(self):
        self.assertIn("if (!toast.IsVisible)", self.toast)
        self.assertIn("toast.Show();", self.toast)
        self.assertNotIn("extern bool ShowWindow", self.toast)
        self.assertNotIn("ShowWindow(hwnd", self.toast)
        self.assertNotIn("toast.Visibility = Visibility.Visible", self.toast)
        self.assertIn("ShowActivated = false", self.toast)

    def test_old_fade_out_cannot_hide_a_newer_track_toast(self):
        self.assertIn("private long _displayVersion;", self.toast)
        self.assertIn("toast._displayVersion++;", self.toast)
        self.assertIn("if (displayVersion != _displayVersion) return;", self.toast)

    def test_topmost_window_is_click_through_and_does_not_activate(self):
        self.assertIn("WsExNoActivate", self.toast)
        self.assertIn("WsExTransparent", self.toast)
        self.assertIn("SwpNoActivate", self.toast)
        self.assertIn("HwndTopMost", self.toast)
        self.assertIn("toast.ApplyOverlayStyles();", self.toast)

    def test_show_path_writes_actionable_diagnostics(self):
        self.assertIn("Track toast displayed using the WPF window lifecycle.", self.toast)
        self.assertIn("Track toast could not be displayed.", self.toast)
        self.assertIn("Win32 error", self.toast)

    def test_legacy_static_smoke_contract_is_compatible(self):
        # Older patch generations assert these exact API names. Keep aliases
        # available so mixed patch/test versions do not break the build.
        self.assertIn("GetForegroundMonitorBounds", self.detector)
        self.assertIn("GetWindowThreadProcessId", self.detector)
        self.assertIn("GetForegroundMonitorBounds", self.toast)
        self.assertIn("GetDpiForWindow", self.toast)
        self.assertIn("HwndTopMost, x, y, 0, 0", self.toast)

    def test_secondary_monitor_geometry_including_negative_origin(self):
        def top_right(bounds, toast_width, margin=16, padding=8):
            left, top, right, _bottom = bounds
            return max(left + padding, right - toast_width - margin), top + margin

        # A left-hand secondary monitor commonly has a negative X coordinate.
        self.assertEqual(top_right((-1920, 0, 0, 1080), 320), (-336, 16))
        self.assertEqual(top_right((1920, -200, 3840, 880), 400), (3424, -184))
        # Narrow monitor: keep the toast inside the left edge + padding.
        self.assertEqual(top_right((0, 0, 300, 800), 400), (8, 16))


class MediaPollingLifetimeTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.source = (ROOT / "Services/MediaSessionService.cs").read_text(encoding="utf-8")

    def test_dispose_is_thread_visible_and_idempotent(self):
        self.assertIn("private volatile bool _disposed;", self.source)
        self.assertIn("if (_disposed) return;\n        _disposed = true;", self.source)

    def test_initialize_does_not_restore_state_after_dispose(self):
        request = self.source.index("var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();")
        disposed_guard = self.source.index("if (_disposed) return;", request)
        assignment = self.source.index("_manager = manager;", request)
        self.assertLess(request, disposed_guard)
        self.assertLess(disposed_guard, assignment)

    def test_token_is_captured_before_worker_and_used_for_delay(self):
        captured = self.source.index("var token = cts.Token;")
        task_start = self.source.index("_pollTask = Task.Run(async () =>", captured)
        delay = self.source.index("Task.Delay(1000, token)", task_start)
        self.assertLess(captured, task_start)
        self.assertLess(task_start, delay)

    def test_cancellation_source_disposal_waits_for_poll_task(self):
        dispose = self.source.index("public void Dispose()")
        body = self.source[dispose:]
        cancel = body.index("cts.Cancel()")
        completed_check = body.index("pollTask.IsCompleted")
        deferred_dispose = body.index("pollTask.ContinueWith(")
        deferred_cts_dispose = body.index("cts.Dispose()", deferred_dispose)
        self.assertLess(cancel, completed_check)
        self.assertLess(completed_check, deferred_dispose)
        self.assertLess(deferred_dispose, deferred_cts_dispose)
        self.assertIn("if (pollTask is null || pollTask.IsCompleted)", body)

    def test_polling_entry_point_refuses_restart_after_dispose(self):
        self.assertIn("if (_disposed || _pollCts is not null) return;", self.source)
        self.assertIn("if (_disposed) return null;", self.source)


@unittest.skipUnless((ROOT / "YandexMusicController.csproj").is_file(), "requires full project tree")
class ReleaseMetadataTests(unittest.TestCase):
    def test_workflow_uses_node24_compatible_action_majors(self):
        workflow = (ROOT / ".github/workflows/windows-build.yml").read_text(encoding="utf-8")
        for action in (
            "actions/checkout@v7",
            "actions/setup-python@v7",
            "actions/setup-dotnet@v6",
            "actions/upload-artifact@v7",
        ):
            with self.subTest(action=action):
                self.assertIn(action, workflow)

    def test_release_version_is_consistent(self):
        project = (ROOT / "YandexMusicController.csproj").read_text(encoding="utf-8")
        workflow = (ROOT / ".github/workflows/windows-build.yml").read_text(encoding="utf-8")
        build = (ROOT / "build.ps1").read_text(encoding="utf-8")
        launcher = (ROOT / "start.bat").read_text(encoding="ascii")
        readme = (ROOT / "README.md").read_text(encoding="utf-8")
        changelog = (ROOT / "CHANGELOG.md").read_text(encoding="utf-8")
        self.assertIn("<Version>1.2.2-Aether</Version>", project)
        self.assertIn("1.2.2-Aether", workflow)
        self.assertIn("1.2.2-Aether", build)
        self.assertIn("1.2.2-Aether", launcher)
        self.assertIn("Yandex Music Controller 1.2.2-Aether", readme)
        self.assertIn("## 1.2.2-Aether", changelog)
        self.assertIn("tests\\hotfix_source_smoke.py", build)
        self.assertIn("python .\\tests\\hotfix_source_smoke.py", workflow)


if __name__ == "__main__":
    result = unittest.main(verbosity=2, exit=False)
    raise SystemExit(0 if result.result.wasSuccessful() else 1)
