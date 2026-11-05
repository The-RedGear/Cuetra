@echo off
rem Builds Cuetra (first time takes a minute) and opens the app.
rem Show data lives in the UserData folder next to this file, so recipes added here appear after Reload.
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
  echo The .NET 8 SDK is not installed.
  echo Get it from https://dotnet.microsoft.com/download/dotnet/8.0 then run this again.
  start https://dotnet.microsoft.com/download/dotnet/8.0
  pause
  exit /b 1
)
echo Building Cuetra...
dotnet build src\Cuetra.Desktop\Cuetra.Desktop.csproj -c Release -nologo -v q
if errorlevel 1 (
  echo.
  echo The build failed. Copy the errors above and send them to Claude.
  pause
  exit /b 1
)
start "" "src\Cuetra.Desktop\bin\Release\net8.0-windows\Cuetra.exe" --userdata "%~dp0UserData"
