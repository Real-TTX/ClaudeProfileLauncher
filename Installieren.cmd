@echo off
setlocal
start "" /wait "%~dp0DesktopProfiles.exe" --install
exit /b %errorlevel%
