# Startup always points to the launcher next to this installation.
function Get-DragonLauncher {
    $launch=Join-Path $launchRoot 'DragonBot.exe'
    if(![IO.File]::Exists($launch) -or ([IO.File]::GetAttributes($launch) -band [IO.FileAttributes]::ReparsePoint)){
        throw 'Missing launcher'
    }
    return $launch
}
function Get-DragonShortcut([string]$path) {
    if(![IO.File]::Exists($path)){return $null}
    if(([IO.File]::GetAttributes($path) -band [IO.FileAttributes]::ReparsePoint)){throw 'Conflict'}
    $shell=New-Object -ComObject WScript.Shell
    $entry=$shell.CreateShortcut($path)
    return [pscustomobject]@{target=$entry.TargetPath;args=[string]$entry.Arguments;path=$path}
}
function New-DragonShortcut([string]$path,[string]$launch,[bool]$background=$false) {
    if($launch -ne (Get-DragonLauncher) -or
       [IO.Path]::GetExtension($path) -ne '.lnk' -or [IO.File]::Exists($path)){throw 'Invalid shortcut'}
    $folder=[IO.Path]::GetDirectoryName($path)
    $temp=Join-Path $folder ('.dragonbot-'+[guid]::NewGuid().ToString('N')+'.lnk')
    try{
        $shell=New-Object -ComObject WScript.Shell
        $shortcut=$shell.CreateShortcut($temp)
        $shortcut.TargetPath=$launch
        $shortcut.WorkingDirectory=[IO.Path]::GetDirectoryName($launch)
        $shortcut.Arguments=if($background){'--background'}else{''}
        $shortcut.IconLocation=$iconPath+',0'
        $shortcut.Description=if($background){'登录 Windows 后在系统托盘运行 DragonBot'}else{'打开 DragonBot'}
        $shortcut.WindowStyle=1
        $shortcut.Save()
        $saved=Get-DragonShortcut $temp
        if($saved.target -ne $launch -or $saved.args -ne $shortcut.Arguments){throw 'Shortcut verification'}
        [IO.File]::Move($temp,$path)
    }finally{
        if([IO.File]::Exists($temp)){[IO.File]::Delete($temp)}
    }
}
function Test-DragonStartupDisabled([string]$name) {
    foreach($hive in 'HKEY_CURRENT_USER','HKEY_LOCAL_MACHINE'){
        $reg=$hive+'\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\StartupFolder'
        $approved=[Microsoft.Win32.Registry]::GetValue($reg,$name,$null)
        if($approved -and $approved[0] -in @(3,7)){return $true}
    }
    return $false
}
function Get-DragonStartup([string]$folder,[string]$launch) {
    if(![IO.File]::Exists($launch) -or ![IO.Directory]::Exists($folder)){throw 'Missing launcher'}
    $found=$null
    foreach($name in 'DragonBot.lnk','Astra QQ.lnk'){
        $item=Get-DragonShortcut (Join-Path $folder $name)
        if(!$item){continue}
        # Keep recognizing the old shortcut, but never adopt another install.
        $previous=Join-Path ([IO.Path]::GetDirectoryName($launch)) '启动 DragonBot.cmd'
        if($found -or $item.target -notin @($launch,$previous) -or $item.args -notin @('','--background')){throw 'Conflict'}
        $found=$item
    }
    return $found
}
function Read-AutoStart {
    $uiStartup.IsEnabled=$false
    try{
        $launch=Get-DragonLauncher
        $folder=[Environment]::GetFolderPath('Startup')
        $item=Get-DragonStartup $folder $launch
        $name=if($item){[IO.Path]::GetFileName($item.path)}else{'DragonBot.lnk'}
        if(Test-DragonStartupDisabled $name){
            $uiStartup.IsChecked=$false
            $uiStartupHint.Text='已被系统禁用，可在任务管理器的启动应用中启用'
            return
        }
        $uiStartupHint.Text='登录当前 Windows 账户后在托盘运行'
        $uiStartup.IsChecked=$null -ne $item
        $uiStartup.IsEnabled=$true
    }catch{
        $uiStartup.IsChecked=$false
        $uiStartupHint.Text=if($_.Exception.Message -eq 'Conflict'){'启动快捷方式有冲突，未改动'}else{'未找到 DragonBot.exe 或无法读取启动文件夹'}
    }
}
function Change-AutoStart {
    $wanted=$uiStartup.IsChecked
    Read-AutoStart
    if(!$uiStartup.IsEnabled -or $wanted -eq $uiStartup.IsChecked){return}
    try{
        $launch=Get-DragonLauncher
        $folder=[Environment]::GetFolderPath('Startup')
        $item=Get-DragonStartup $folder $launch
        if($wanted){
            if($item){throw 'Conflict'}
            New-DragonShortcut (Join-Path $folder 'DragonBot.lnk') $launch $true
        }else{
            if(!$item){throw 'Missing shortcut'}
            Remove-Item -LiteralPath $item.path -ErrorAction Stop
        }
        Read-AutoStart
        if(!$uiStartup.IsEnabled -or $uiStartup.IsChecked -ne $wanted){throw 'Not applied'}
        Show-Feedback '启动设置已保存'
    }catch{
        Read-AutoStart
        Show-Feedback '无法更新启动设置，请检查启动文件夹。' $true
    }
}
