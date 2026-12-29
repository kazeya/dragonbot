@echo off
setlocal DisableDelayedExpansion
if not exist "%~dp0DragonBot.exe" (
    echo DragonBot.exe is missing. Run the setup script first.
    pause
    exit /b 1
)
if /i "%~1"=="--background" (
    start "" "%~dp0DragonBot.exe" --background
) else (
    start "" "%~dp0DragonBot.exe"
)
exit /b %errorlevel%
