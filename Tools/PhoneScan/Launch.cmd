@echo off
cd /d "%~dp0"
if exist "%APPDATA%\fnm\aliases\default\node.exe" (
  "%APPDATA%\fnm\aliases\default\node.exe" server.mjs %*
) else (
  node server.mjs %*
)
if errorlevel 1 pause
