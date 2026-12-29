@echo off
setlocal DisableDelayedExpansion
set "DB_ACTION=setup"
set "DB_MODE=%~1"
if not "%~2"=="" set "DRAGONBOT_SOURCE=%~2"
cd /d "%~dp0" || exit /b 1
"scripts\windows.cmd"
