$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) { throw '.NET SDK 8.0 or newer is required. Install: https://dotnet.microsoft.com/download/dotnet' }
$sdkVersionText = (& dotnet --version 2>&1 | Out-String).Trim()
if ($LASTEXITCODE -ne 0) { throw "The .NET CLI failed: $sdkVersionText" }
try { $sdkVersion = [version]$sdkVersionText } catch { throw "Could not parse .NET SDK version: $sdkVersionText" }
if ($sdkVersion.Major -lt 8) { throw ".NET SDK 8.0 or newer is required; detected $sdkVersionText." }

# Python is used only for optional regression tests. Do not mistake the
# Microsoft Store execution-alias stub for a real Python installation.
function Find-UsablePython {
    $candidates = @(
        [pscustomobject]@{ Name = 'py'; PrefixArgs = @('-3') },
        [pscustomobject]@{ Name = 'python3'; PrefixArgs = @() },
        [pscustomobject]@{ Name = 'python'; PrefixArgs = @() }
    )

    foreach ($candidate in $candidates) {
        $command = Get-Command $candidate.Name -ErrorAction SilentlyContinue
        if (-not $command) { continue }

        $commandPath = $command.Source
        if ([string]::IsNullOrWhiteSpace($commandPath)) { $commandPath = $command.Path }
        if ([string]::IsNullOrWhiteSpace($commandPath)) { continue }

        try {
            $probeArgs = @()
            $probeArgs += $candidate.PrefixArgs
            $probeArgs += '--version'
            $probeOutput = & $commandPath @probeArgs 2>&1 | Out-String
            $probeExitCode = $LASTEXITCODE

            # The Store alias prints a helpful message but is not an interpreter.
            if ($probeExitCode -eq 0 -and $probeOutput -match '(?m)^Python 3\.\d+') {
                return [pscustomobject]@{
                    Path = $commandPath
                    PrefixArgs = $candidate.PrefixArgs
                    DisplayName = $candidate.Name
                    VersionText = $probeOutput.Trim()
                }
            }
        }
        catch {
            # Try the next candidate; a missing/broken interpreter must not
            # prevent publishing the Windows application.
        }
    }

    return $null
}

$python = Find-UsablePython
if ($python) {
    Write-Host "Using $($python.DisplayName): $($python.VersionText)" -ForegroundColor DarkCyan
    foreach ($test in @('tests\project_structure_smoke.py', 'tests\static_smoke.py', 'tests\sqlite_migration_smoke.py', 'tests\hotfix_source_smoke.py', 'tests\visual_refresh_smoke.py')) {
        Write-Host "Running $test..." -ForegroundColor DarkCyan
        $testArgs = @()
        $testArgs += $python.PrefixArgs
        $testArgs += $test
        & $python.Path @testArgs
        if ($LASTEXITCODE -ne 0) { throw "Regression test failed: $test" }
    }
}
else {
    Write-Warning 'A working Python 3 interpreter was not found (the Microsoft Store alias does not count). Optional Python regression tests are skipped. Install Python 3 and run tests manually if you want to execute them.'
}

$runningApp = Get-Process -Name 'YandexMusicController' -ErrorAction SilentlyContinue
if ($runningApp) {
    throw 'Close Yandex Music Controller first (including its tray process), then run build.ps1 again. The running EXE can lock publish output.'
}

Write-Host "Building Yandex Music Controller 1.2.1-Aether for Windows x64 with .NET SDK $sdkVersionText..." -ForegroundColor Cyan
& dotnet publish .\YandexMusicController.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:Version=1.2.1-Aether -o .\publish
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

$exe = Join-Path $PSScriptRoot 'publish\YandexMusicController.exe'
if (-not (Test-Path $exe)) { throw "Expected executable not found: $exe" }
Write-Host "Build complete: $exe" -ForegroundColor Green
