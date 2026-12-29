"""Produce GitHub Release attachments and a standalone, verified Windows joiner."""
import argparse
import hashlib
from pathlib import Path

from archive import BUFFER, FULL, windows_text
from payload import digest


def joiner(pieces, finalhash):
    # No installed runtime is required to assemble the first ZIP. The filenames
    # are fixed, and every interpolated digest is exactly 64 hex digits.
    if not 1 <= len(pieces) <= 60 or any(
            len(h) != 64 or set(h.lower()) - set('0123456789abcdef') for h in [*pieces, finalhash]):
        raise ValueError('分卷或校验值异常')
    names = [FULL+'.%03d' % (i+1) for i in range(len(pieces))]
    inputs = '+'.join('"'+name+'"' for name in names)
    checks = '\n'.join(f'call :check "{name}" {sha} || goto failed' for name, sha in zip(names, pieces))
    script = fr'''@echo off
setlocal EnableExtensions DisableDelayedExpansion
cd /d "%~dp0" || exit /b 1
for /f "tokens=2 delims=:" %%G in ('chcp') do set "DB_CP=%%G"
chcp 65001 >nul
set "rc=1"
set "draft="
if exist "{FULL}" goto existing
echo 正在校验分卷…
{checks}
set "draft=.DragonBot-%RANDOM%-%RANDOM%-%RANDOM%.tmp"
if exist "%draft%" goto finish
echo 正在合并，请保持窗口打开…
copy /b /y {inputs} "%draft%" >nul || goto failed
call :check "%draft%" {finalhash} || goto failed
ren "%draft%" "{FULL}" || goto failed
echo 合并完成，SHA-256 校验通过。请解压 {FULL}
set "rc=0"
goto finish

:existing
call :check "{FULL}" {finalhash} || goto finish
echo 已存在校验正确的完整压缩包。请直接解压。
set "rc=0"
goto finish

:check
"%SystemRoot%\System32\certutil.exe" -hashfile "%~1" SHA256 2>nul | "%SystemRoot%\System32\findstr.exe" /i /x /c:"%~2" >nul
if not errorlevel 1 exit /b 0
echo 校验失败，请检查或重新下载 %~1
exit /b 1

:failed
if defined draft if exist "%draft%" del /q "%draft%"
echo 未合并，请检查分卷和剩余磁盘空间。
:finish
if defined DB_CP chcp %DB_CP% >nul
pause
exit /b %rc%'''
    return (script.replace('\n', '\r\n')+'\r\n').encode('utf-8')


def split(source, dest, expected, volume=2_000_000_000):
    if source.name != FULL or not 0 < volume < 2**31:
        raise ValueError('请指定完整绿色版压缩包和有效分卷大小')
    length = source.stat().st_size
    if not 1 <= (length+volume-1)//volume <= 60:
        raise ValueError('文件或分卷数量异常')
    dest.mkdir(exist_ok=False, parents=True)
    pieces, lines = [], []
    whole = hashlib.sha256()
    with source.open('rb') as src:
        remaining = length
        while remaining:
            sha = hashlib.sha256()
            part = dest/(FULL+'.%03d' % (1+len(pieces)))
            size = min(remaining, volume)
            with part.open('xb') as dst:
                left = size
                while left > 0:
                    block = src.read(min(BUFFER, left))
                    if not block:
                        raise ValueError('压缩包提前结束')
                    dst.write(block)
                    sha.update(block)
                    whole.update(block)
                    left -= len(block)
            if part.stat().st_size != size:
                raise ValueError('分卷长度错误')
            remaining -= size
            pieces.append(sha.hexdigest())
            lines.append(pieces[-1]+'  '+part.name)
            print('分卷', len(pieces), size, flush=True)
        if src.read(1) or whole.hexdigest() != expected.lower():
            raise ValueError('原包发生变化或校验值不匹配')
    script = dest/'Join-DragonBot-Portable.cmd'
    script.write_bytes(joiner(pieces, whole.hexdigest()))
    note = dest/'README-Portable.txt'
    note.write_bytes(windows_text(f'''DragonBot  ·  完整绿色版分卷  ·  Windows x64

已有 {FULL} 时，无需再取分卷。
从 GitHub 下载时，保留 .001 至 .{len(pieces):03d} 共 {len(pieces)} 个分卷和 {script.name} 的原文件名。
请将它们放在同一个可写文件夹内，双击 {script.name} 合并并校验。
合并后原分卷仍会保留。若提示个别分卷损坏，只需重下提示的分卷。
也可用支持分卷的 7-Zip 直接从 .001 解压。

把 ZIP 完整解压至 NTFS 磁盘上的较短路径。保留原分卷、合并的 ZIP 和程序时建议预留 80 GB。
双击「DragonBot.exe」。程序首次打开会创建「用户数据」，不需要安装环境。
API 需填写自己的密钥。使用 OpenAI 订阅时需自行安装 Codex 并登录。
请阅读随包的「先读我.txt」和 app\\NOTICE.txt，保留上游署名及各项许可。

合并后的 SHA-256
{whole.hexdigest()}  {FULL}'''))
    lines += [digest(f)+'  '+f.name for f in (script, note)]
    (dest/'SHA256SUMS-Portable.txt').write_bytes(('\r\n'.join(lines)+'\r\n').encode('ascii'))


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description='按 GitHub Release 的单附件限制拆分完整绿色版')
    parser.add_argument('zip', type=Path)
    parser.add_argument('--sha256', required=True)
    parser.add_argument('--output', type=Path, required=True)
    args = parser.parse_args()
    split(args.zip, args.output, args.sha256)
