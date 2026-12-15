# QA report — 1.2.1-Aether clean source package

## Defect found and fixed
The archive contained `backup-visual-refresh-20261215-083742` under the project root. That directory duplicated `App.xaml`, `MainWindow.xaml`, `MiniPlayerWindow.xaml`, `ToastWindow.xaml` and `Services/ThemeService.cs`. WPF/MSBuild default item globs could compile the backup copies along with the live files, producing duplicate `x:Class`, `x:Name`, `InitializeComponent`, `IComponentConnector` and C# type/member definitions. The duplicate errors were a packaging/source-layout defect, not a .NET SDK defect.

The clean package removes recovery snapshots and obsolete patch scripts, and adds explicit SDK exclusions for backup folders and `.git`.

## Additional corrections
- Synchronized `start.bat` with `1.2.1-Aether`.
- Updated GitHub Actions to current official major versions: checkout v7, setup-python v7, setup-dotnet v6 and upload-artifact v7.
- CI and the local build run all five regression suites.
- The build now stops with a clear message when the application process is still running and may lock the publish EXE.
- Removed duplicate root-level `visual_refresh_smoke.py`; the maintained copy remains in `tests/`.

## Checks run in this environment
- `tests/project_structure_smoke.py` — PASS.
- `tests/static_smoke.py` — PASS.
- `tests/sqlite_migration_smoke.py` — PASS.
- `tests/hotfix_source_smoke.py` — PASS after release metadata/CI synchronization.
- `tests/visual_refresh_smoke.py` — PASS.
- XAML files parse as XML and each application entry point declares one `x:Class`.

## Not run here
This environment does not have the Windows .NET SDK/WPF toolchain. A self-contained Windows EXE was therefore not rebuilt here. Run `start.bat` on Windows 10/11 with .NET SDK 8 or newer to perform the actual WPF publish and launch. Verify live media-session control and the toast on the intended game/monitor after building.
