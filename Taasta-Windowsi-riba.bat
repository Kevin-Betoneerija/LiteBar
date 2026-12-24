@echo off
cd /d "%~dp0"
echo Taastan Windowsi enda riba...
taskkill /f /im LiteBar.exe >nul 2>&1
if exist "LiteBar.exe" start /wait "" "LiteBar.exe" --restore
taskkill /f /im explorer.exe >nul 2>&1
start explorer.exe
echo Valmis.
timeout /t 3 >nul
