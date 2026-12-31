@echo off
rem Double-click to build the latest Cuetra and open it.
rem Your show lives in the UserData folder next to this file, so recipes added there appear after Reload.
setlocal
cd /d "%~dp0"
title Cuetra

where dotnet >nul 2>nul
if errorlevel 1 (
  echo The .NET 8 SDK is not installed.
  echo Get it from https://dotnet.microsoft.com/download/dotnet/8.0 then run this again.
  start https://dotnet.microsoft.com/download/dotnet/8.0
  pause
  exit /b 1
)

tasklist /fi "imagename eq Cuetra.exe" 2>nul | find /i "Cuetra.exe" >nul
if not errorlevel 1 (
  echo Cuetra is already open. Close it first so the new build can replace it, then run this again.
  pause
  exit /b 1
)

echo Building the latest Cuetra. The first build takes about a minute.
dotnet build src\Cuetra.Desktop\Cuetra.Desktop.csproj -c Release -nologo -v q -clp:ErrorsOnly
if errorlevel 1 (
  echo.
  echo The build failed. Copy the errors above and send them to Claude.
  pause
  exit /b 1
)

start "" "src\Cuetra.Desktop\bin\Release\net8.0-windows10.0.17763.0\Cuetra.exe" --userdata "%~dp0UserData"
