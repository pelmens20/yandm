@echo off
setlocal EnableExtensions
cd /d "%~dp0"

set "APP=%~dp0publish\YandexMusicController.exe"
set "PROJECT=%~dp0YandexMusicController.csproj"

where dotnet >nul 2>nul
if errorlevel 1 (
  echo .NET SDK 8.0 or newer was not found. Install the SDK, then run start.bat again.
  echo https://dotnet.microsoft.com/download/dotnet
  pause
  exit /b 1
)

if not exist "%PROJECT%" (
  echo Project file was not found:
  echo "%PROJECT%"
  pause
  exit /b 1
)

echo Detected .NET SDK:
dotnet --version
if errorlevel 1 (
  echo The .NET CLI could not select an SDK.
  pause
  exit /b 1
)

rem Always build from current sources to avoid launching a stale publish folder. Local user data is not touched.

echo.
echo Publishing Yandex Music Controller 1.2.0-Aether for Windows x64...
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
if errorlevel 1 (
  echo.
  echo Publish failed. Review the build errors above.
  pause
  exit /b 1
)

if not exist "%APP%" (
  echo Publish completed, but the expected EXE was not found:
  echo "%APP%"
  pause
  exit /b 1
)

start "" "%APP%" --background
endlocal
