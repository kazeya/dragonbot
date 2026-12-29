@echo off
rem Shared, small bootstrap for a machine that may not have Node or npm yet.
rem The outer script tail-calls this file. Finish updates in a single parsed
rem block so a new version of this file can be installed while it is running.
setlocal EnableExtensions DisableDelayedExpansion
set "NODE_OPTIONS="
set "NODE_PATH="
set "NODE_DEBUG="
set "npm_execpath="
set "OPENAI_API_KEY="
set "DEEPSEEK_API_KEY="
set "CODEX_API_KEY="
set "ASTRA_QQ_LOCAL="
set "DB_CP="
for /f "tokens=2 delims=:" %%G in ('chcp') do set "DB_CP=%%G"
chcp 65001 >nul
set "DB_PIN="
if exist "local\node-path.txt" set /p DB_PIN=<"local\node-path.txt"
for %%N in (node.exe) do set "DB_ON_PATH=%%~$PATH:N"
set "DB_PACKAGE=node-v24.24.0-win-x64"
set "DB_ZIP_HASH=97cde0e6f2bfc44422cdb37ea507ca06f257b8bd70852ee532d44684e46561fc"
set "DB_NODE_HASH=48d1892809ac34d21aed7b21b3fbf6d6a4273b34a6637215e02f2d8fcefcb38e"
set "DB_PORTABLE=%CD%\local\tools\%DB_PACKAGE%\node.exe"
set "DB_NODE="
set "DB_COPY="
set "DB_RC=1"
setlocal EnableDelayedExpansion
if /i not "!PROCESSOR_ARCHITECTURE!"=="AMD64" if /i not "!PROCESSOR_ARCHITEW6432!"=="AMD64" (
    echo DragonBot 需要 Windows x64。
    goto finish
)
if "!DB_ACTION!"=="update" goto update
if not "!DB_ACTION!"=="setup" goto invalid
for %%S in (auto cn official offline) do if /i "!DB_MODE!"=="%%S" (
    set "DRAGONBOT_SOURCE=%%S"
    set "DB_MODE="
)
if not defined DRAGONBOT_SOURCE if exist "offline\bundle.json" set "DRAGONBOT_SOURCE=offline"
if not defined DRAGONBOT_SOURCE set "DRAGONBOT_SOURCE=auto"
set "DB_VALID="
for %%S in (auto cn official offline) do if /i "!DRAGONBOT_SOURCE!"=="%%S" set "DB_VALID=%%S"
if not defined DB_VALID goto invalid
set "DRAGONBOT_SOURCE=!DB_VALID!"
set "DB_ARG="
if not defined DB_MODE set "DB_ARG=--menu"
for %%A in (basic default check) do if /i "!DB_MODE!"=="%%A" set "DB_ARG=--%%A"
if not defined DB_ARG goto invalid
call :resolve
if defined DB_NODE goto run
if "!DB_ARG!"=="--check" goto missing
if defined DB_MODE goto install
echo 未找到完整的 Node.js 22+ 与 npm。可在 local\ 安装便携版，不更改系统 PATH。
echo 当前来源 !DRAGONBOT_SOURCE!。自动选源和国内优先可能使用第三方镜像，下载后会校验。
set "DB_CHOICE="
set /p "DB_CHOICE=回车继续，M 切换下载源，N 退出  "
if not defined DB_CHOICE goto install
if /i "!DB_CHOICE!"=="y" goto install
if /i "!DB_CHOICE!"=="yes" goto install
if /i not "!DB_CHOICE!"=="m" (
    set "DB_RC=0"
    goto finish
)
set /p "DB_CHOICE=1 自动选源  2 国内镜像优先  3 仅官方源  4 仅离线文件  "
if "!DB_CHOICE!"=="1" set "DRAGONBOT_SOURCE=auto"
if "!DB_CHOICE!"=="2" set "DRAGONBOT_SOURCE=cn"
if "!DB_CHOICE!"=="3" set "DRAGONBOT_SOURCE=official"
if "!DB_CHOICE!"=="4" set "DRAGONBOT_SOURCE=offline"
if not "!DB_CHOICE!"=="1" if not "!DB_CHOICE!"=="2" if not "!DB_CHOICE!"=="3" if not "!DB_CHOICE!"=="4" goto invalid

:install
if exist "local\tools\!DB_PACKAGE!" (
    echo 便携版不完整或校验失败。请移走 local\tools\!DB_PACKAGE! 后重试。
    goto finish
)
if not exist "local\tools" mkdir "local\tools"
if not exist "local\downloads" mkdir "local\downloads"
set "DB_STAGE=local\tools\.unpack-!RANDOM!-!RANDOM!-!RANDOM!"
mkdir "!DB_STAGE!" || goto finish
set "DB_ZIP=local\downloads\!DB_PACKAGE!.zip"
if exist "!DB_ZIP!" goto verify
set "DB_PART=!DB_STAGE!\node.zip"
if "!DRAGONBOT_SOURCE!"=="offline" (
    if not exist "offline\files\!DB_ZIP_HASH!" (
        echo 离线包缺少 Node.js。请完整解压，或选择在线源。
        goto failed
    )
    copy /b "offline\files\!DB_ZIP_HASH!" "!DB_PART!" >nul || goto failed
    call :digest "!DB_PART!" "!DB_ZIP_HASH!" || goto failed
) else (
    set "DB_OK="
    if not "!DRAGONBOT_SOURCE!"=="cn" call :download https://nodejs.org/dist
    if not "!DRAGONBOT_SOURCE!"=="official" if not defined DB_OK call :download https://cdn.npmmirror.com/binaries/node
    if not "!DRAGONBOT_SOURCE!"=="official" if not defined DB_OK call :download https://npmmirror.com/mirrors/node
    if "!DRAGONBOT_SOURCE!"=="cn" if not defined DB_OK call :download https://nodejs.org/dist
    if not defined DB_OK goto failed
)
if exist "!DB_ZIP!" goto failed
move /y "!DB_PART!" "!DB_ZIP!" >nul || goto failed

:verify
call :digest "!DB_ZIP!" "!DB_ZIP_HASH!" || goto failed
"%SystemRoot%\System32\tar.exe" -xf "!DB_ZIP!" -C "!DB_STAGE!" || goto failed
call :digest "!DB_STAGE!\!DB_PACKAGE!\node.exe" "!DB_NODE_HASH!" || goto failed
if not exist "!DB_STAGE!\!DB_PACKAGE!\node_modules\npm\bin\npm-cli.js" goto failed
if exist "local\tools\!DB_PACKAGE!" goto failed
move "!DB_STAGE!\!DB_PACKAGE!" "local\tools\!DB_PACKAGE!" >nul || goto failed
rmdir "!DB_STAGE!"
set "DB_NODE=!DB_PORTABLE!"
goto run

:failed
echo Node.js 下载、校验或解压失败。检查磁盘、目录长度及 !DB_ZIP!，也可自行安装 Node.js 22+ 和 npm。
if exist "!DB_STAGE!\node.zip" del /q "!DB_STAGE!\node.zip"
rmdir "!DB_STAGE!" 2>nul
goto finish

:download
echo 下载便携 Node.js 24.24.0 · %~1
"%SystemRoot%\System32\curl.exe" -q -fL --proto "=https" --proto-redir "=https" --connect-timeout 8 --speed-limit 2048 --speed-time 20 --max-time 300 -o "!DB_PART!" "%~1/v24.24.0/!DB_PACKAGE!.zip"
if errorlevel 1 exit /b 1
call :digest "!DB_PART!" "!DB_ZIP_HASH!" || exit /b 1
set "DB_OK=yes"
exit /b 0

:digest
rem Paths are fixed relative names. The hash line is independent of locale.
"%SystemRoot%\System32\certutil.exe" -hashfile "%~1" SHA256 2>nul | "%SystemRoot%\System32\findstr.exe" /i /x /c:"%~2" >nul
exit /b %errorlevel%

:resolve
set "DB_TEST=!DB_PIN!"
call :probe
if defined DB_NODE exit /b 0
set "DB_TEST=!DB_ON_PATH!"
call :probe
if defined DB_NODE exit /b 0
set "DB_TEST=!DB_PORTABLE!"
call :probe
exit /b 0

:probe
if not defined DB_TEST exit /b 1
if not "!DB_TEST:~1,2!"==":\" exit /b 1
if /i not "!DB_TEST:~-9!"=="\node.exe" exit /b 1
if not exist "!DB_TEST!" exit /b 1
if /i "!DB_TEST!"=="!DB_PORTABLE!" (
    call :digest "local\tools\!DB_PACKAGE!\node.exe" "!DB_NODE_HASH!" || exit /b 1
)
"!DB_TEST!" scripts\setup\runtime.mjs >nul 2>&1
if not errorlevel 1 set "DB_NODE=!DB_TEST!"
exit /b 0

:update
set "DB_ARG="
if /i "!DB_MODE!"=="--check" set "DB_ARG=--check"
if /i "!DB_MODE!"=="--yes" set "DB_ARG=--yes"
if defined DB_MODE if not defined DB_ARG goto invalid
if not exist "node_modules\fflate\package.json" goto missing
if defined DB_RELEASE (
    if not exist "runtime\node.exe" goto missing
    set "DB_NODE=!CD!\runtime\node.exe"
    if not "!DB_ARG!"=="--check" (
        set "DB_COPY=!TEMP!\DragonBot-update-!RANDOM!-!RANDOM!-!RANDOM!"
        mkdir "!DB_COPY!" || goto finish
        copy /b "!DB_NODE!" "!DB_COPY!\node.exe" >nul || goto finish
        set "DB_NODE=!DB_COPY!\node.exe"
    )
) else call :resolve
if not defined DB_NODE goto missing

:run
(
    "!DB_NODE!" "scripts\!DB_ACTION!.mjs" !DB_ARG!
    set "DB_RC=!errorlevel!"
    if defined DB_COPY (
        del /q "!DB_COPY!\node.exe"
        rmdir "!DB_COPY!"
    )
    if not defined DB_MODE pause
    if defined DB_CP chcp !DB_CP! >nul
    exit /b !DB_RC!
)

:missing
echo 请先双击「安装环境.cmd」完成基础安装，需要 Node.js 22+ 和 npm。
goto finish
:invalid
echo 安装参数为 basic、default、check，来源可选 auto、cn、official 或 offline。更新参数为 --check 或 --yes。
:finish
if not defined DB_MODE pause
if defined DB_CP chcp !DB_CP! >nul
exit /b !DB_RC!
