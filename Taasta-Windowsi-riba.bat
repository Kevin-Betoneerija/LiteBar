@echo off
cd /d "%~dp0"
echo Restoring the Windows taskbar...
taskkill /f /im LiteBar.exe >nul 2>&1
if exist "LiteBar.exe" start /wait "" "LiteBar.exe" --restore
taskkill /f /im explorer.exe >nul 2>&1
start explorer.exe
echo Done.
timeout /t 3 >nul
