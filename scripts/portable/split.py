"""Produce GitHub Release attachments and a standalone, verified Windows joiner."""
import argparse
import hashlib
from pathlib import Path

from archive import BUFFER, FULL, windows_text
from payload import digest


def joiner(pieces,finalhash):
    ps="""$ErrorActionPreference='Stop';
    $dir=[IO.Path]::GetFullPath($env:DB_PACK_DIR);
    $name='DragonBot-Win64-Portable.zip';
    $zip=Join-Path $dir $name;
    $whole='@HASH@';
    $parts='@PARTS@'.Split(',');
    if(Test-Path -LiteralPath $zip){
      $test=[Security.Cryptography.SHA256]::Create();$existing=[IO.File]::OpenRead($zip);
      try{$digest=[BitConverter]::ToString($test.ComputeHash($existing)).Replace('-','')}finally{$test.Dispose();$existing.Dispose()};
      if($digest -eq $whole){Write-Host '已存在校验正确的完整压缩包。请直接解压。';exit 0};
      throw '目标文件已存在且校验不同，未覆盖。请先移走已有 ZIP。'
    };
    foreach($i in 1..$parts.Length){
      $file=$name+'.'+$i.ToString('D3');
      if(-not [IO.File]::Exists((Join-Path $dir $file))){throw ('缺少分卷 '+$file+'，请把所有文件放在同一目录。')}
    };
    $tmp=Join-Path $dir ('.dragonbot-'+[guid]::NewGuid().ToString('N')+'.part');
    $buf=New-Object byte[] 4194304;
    $sum=[Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA256);
    $stream=[IO.File]::Open($tmp,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None);
    try{
      foreach($i in 1..$parts.Length){
        $file=$name+'.'+$i.ToString('D3');
        Write-Host ('正在合并与校验 '+$i+' / '+$parts.Length+'    '+$file);
        $one=[Security.Cryptography.IncrementalHash]::CreateHash([Security.Cryptography.HashAlgorithmName]::SHA256);
        $src=[IO.File]::OpenRead((Join-Path $dir $file));
        try{
          while(($n=$src.Read($buf,0,$buf.Length)) -gt 0){
            $one.AppendData($buf,0,$n);
            $sum.AppendData($buf,0,$n);
            $stream.Write($buf,0,$n)
          };
          if([BitConverter]::ToString($one.GetHashAndReset()).Replace('-','') -ne $parts[$i-1]){throw ('分卷校验失败，请重新下载 '+$file)}
        }finally{$one.Dispose();$src.Dispose()}
      };
      $stream.Dispose();
      if([BitConverter]::ToString($sum.GetHashAndReset()).Replace('-','') -ne $whole){throw '合并校验失败。'};
      [IO.File]::Move($tmp,$zip);
      Write-Host '合并完成，SHA-256 校验通过。请解压下面的文件。' -ForegroundColor Green;
      Write-Host $zip
    }finally{
      $sum.Dispose();$stream.Dispose();
      if([IO.File]::Exists($tmp)){[IO.File]::Delete($tmp)}
    }"""
    ps="try{\n"+ps+"\n}catch{Write-Host $_.Exception.Message -ForegroundColor Red;exit 1}"
    ps=ps.replace('@PARTS@',','.join(pieces)).replace('@HASH@',finalhash)
    if '"' in ps or '%' in ps or len(ps.encode('utf8')) >= 7500: raise ValueError("合并命令过长或字符不安全")
    lines=['@echo off','setlocal DisableDelayedExpansion','for /f "tokens=2 delims=:" %%G in (\'chcp\') do set "DB_CP=%%G"','chcp 65001 >nul','set "DB_PACK_DIR=%~dp0"','"%SystemRoot%\\System32\\WindowsPowerShell\\v1.0\\powershell.exe" -NoLogo -NoProfile -Command ^']
    lines += ['  "'+l.strip()+'" ^' for l in ps.splitlines()]
    lines[-1]=lines[-1][:-2]
    lines+=['set "rc=%ERRORLEVEL%"','if defined DB_CP chcp %DB_CP% >nul','pause','exit /b %rc%']
    return ('\r\n'.join(lines)+'\r\n').encode('utf8')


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
