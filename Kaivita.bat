@echo off
cd /d "%~dp0"
set FW=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319
if not exist "%FW%\csc.exe" set FW=%WINDIR%\Microsoft.NET\Framework\v4.0.30319

set NEED=0
if not exist "LiteBar.exe" set NEED=1
if not exist "installed.txt" set NEED=1
fc /b VERSION.txt installed.txt >nul 2>&1 || set NEED=1

if "%NEED%"=="1" (
  taskkill /f /im LiteBar.exe >nul 2>&1
  echo Building LiteBar, please wait a few seconds...
  "%FW%\csc.exe" /nologo /lib:"%FW%\WPF" @build.rsp > build.log 2>&1
  if errorlevel 1 (
    echo.
    echo ===== ERROR - send the lines below to Claude =====
    findstr /C:"error" build.log
    echo ====================================================
    pause
    exit /b 1
  )
  copy /y VERSION.txt installed.txt >nul
)
start "" "LiteBar.exe"
