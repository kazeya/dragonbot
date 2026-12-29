@echo off
setlocal DisableDelayedExpansion
if /i "%~1"=="--legacy" goto legacy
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

:legacy
rem Explicit compatibility mode for installations using the original panel host.
set "NODE_OPTIONS="
set "NODE_PATH="
set "ASTRA_QQ_DIR=%~dp0desktop"
set "ASTRA_QQ_BACKGROUND="
if /i "%~2"=="--background" set "ASTRA_QQ_BACKGROUND=yes"
start "" /min "%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoLogo -NoProfile -STA -WindowStyle Hidden -Command "try { & ([ScriptBlock]::Create([IO.File]::ReadAllText((Join-Path $env:ASTRA_QQ_DIR 'panel.ps1')))) } catch {Add-Type -AssemblyName PresentationFramework; [void][Windows.MessageBox]::Show('Could not open DragonBot. Please keep the launcher beside the desktop folder.','DragonBot')}"
