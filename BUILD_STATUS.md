# Build status — v1.1.1

## Fix
The previous build script treated the Windows Microsoft Store `python.exe` execution alias as a real interpreter. On computers without Python, the alias prints the Store installation message and exits unsuccessfully, stopping publication before `dotnet publish`.

The v1.1.1 script now probes `py -3`, `python3`, and `python` using `--version` and accepts only a working Python 3 interpreter. If none is usable, it skips the optional Python smoke tests and continues with the required .NET publish. If Python is present and a regression test fails, the build still stops so genuine test failures are not hidden.

## Validation
- Reviewed the v1.1.0 source package and reproduced the faulty interpreter detection path from the supplied log.
- Checked the new PowerShell script for the Microsoft Store alias case and fallback ordering.
- Full Windows WPF compilation has not been run in this Linux environment; it must be confirmed on Windows with .NET SDK 8 or newer.

## Regression checks run in the packaging environment
- `python tests/static_smoke.py` — PASS.
- `python tests/sqlite_migration_smoke.py` — PASS (all migration and history assertions passed).
- ZIP integrity is checked after packaging.

The packaging environment is Linux and does not contain PowerShell or the Windows WPF runtime, so the actual `dotnet publish` and Windows execution-alias behavior still need a final confirmation on a Windows PC. The updated PowerShell logic is covered by source-level assertions.
