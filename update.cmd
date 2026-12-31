@echo off
rem Double-click to build the newest AuraWave from this folder and install it.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\update.ps1"
pause
