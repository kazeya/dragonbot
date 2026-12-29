@echo off
setlocal DisableDelayedExpansion
set "DB_ACTION=update"
set "DB_MODE=%~1"
set "DB_RELEASE="
cd /d "%~dp0" || exit /b 1
if exist "app\release.json" (
    set "DB_RELEASE=yes"
    cd /d "app" || exit /b 1
)
"scripts\windows.cmd"
