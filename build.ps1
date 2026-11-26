$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) { throw '.NET SDK 8.0 or newer is required. Install: https://dotnet.microsoft.com/download/dotnet' }
$sdkVersionText = (& dotnet --version).Trim()
try { $sdkVersion = [version]$sdkVersionText } catch { throw "Could not parse .NET SDK version: $sdkVersionText" }
if ($sdkVersion.Major -lt 8) { throw ".NET SDK 8.0 or newer is required; detected $sdkVersionText." }

# Run the source and SQLite regression checks when Python is available.
$python = Get-Command python -ErrorAction SilentlyContinue
if (-not $python) { $python = Get-Command py -ErrorAction SilentlyContinue }
if ($python) {
    $pythonCommand = $python.Source
    $pythonArgs = @()
    if ($python.Name -eq 'py.exe' -or $python.Name -eq 'py') { $pythonArgs += '-3' }
    foreach ($test in @('tests\static_smoke.py', 'tests\sqlite_migration_smoke.py')) {
        Write-Host "Running $test..." -ForegroundColor DarkCyan
        & $pythonCommand @pythonArgs $test
        if ($LASTEXITCODE -ne 0) { throw "Regression test failed: $test" }
    }
} else {
    Write-Warning 'Python 3 was not found; source and SQLite smoke tests were skipped. Run tests\static_smoke.py and tests\sqlite_migration_smoke.py manually.'
}

Write-Host "Building Yandex Music Controller 1.1.0 for Windows x64 with .NET SDK $sdkVersionText..." -ForegroundColor Cyan
& dotnet publish .\YandexMusicController.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:Version=1.1.0 -o .\publish
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed.' }

$exe = Join-Path $PSScriptRoot 'publish\YandexMusicController.exe'
if (-not (Test-Path $exe)) { throw "Expected executable not found: $exe" }
Write-Host "Build complete: $exe" -ForegroundColor Green
