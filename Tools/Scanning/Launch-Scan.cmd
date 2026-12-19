@echo off
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Launch-Scan.ps1" -PlayerPath "%~dp0OisScan.exe" %*
