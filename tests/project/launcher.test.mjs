import {test} from 'node:test';
import assert from 'node:assert/strict';
import {spawnSync} from 'node:child_process';
import {randomUUID} from 'node:crypto';
import {copyFileSync,existsSync,mkdirSync,mkdtempSync,readFileSync,readdirSync,rmSync,writeFileSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {projectRoot} from '../../src/paths.mjs';
import {checkLauncher,installLauncher,isLauncher,releaseLauncher,source,icon,launcher} from '../../scripts/build-launcher.mjs';
import {stageDependencies} from '../../scripts/update.mjs';
import {applyArchive,workspace} from '../../scripts/update/archive.mjs';

const windows={skip:process.platform!=='win32'||process.arch!=='x64'};
const read=name=>readFileSync(join(projectRoot,name));
function sample(t,portable=false){
  const root=mkdtempSync(join(tmpdir(),'DragonBot 测试 & (x64)! '));
  t.after(()=>rmSync(root,{recursive:true,force:true,maxRetries:4}));
  const app=portable?join(root,'app'):root;
  const desktop=join(app,'desktop');
  mkdirSync(desktop,{recursive:true});
  mkdirSync(join(app,'assets'));
  copyFileSync(join(projectRoot,icon),join(app,icon));
  for(const name of readdirSync(join(projectRoot,'desktop'))){
    if(/\.(ps1|xaml|cs)$/i.test(name))copyFileSync(join(projectRoot,'desktop',name),join(desktop,name));
  }
  if(portable){
    mkdirSync(join(app,'runtime'));
    writeFileSync(join(app,'runtime/portable.json'),JSON.stringify({format:1,edition:'lite',
      required:{'app/desktop/panel.xaml':read('desktop/panel.xaml').length}}));
  }
  const profile=join(root,'empty profile');
  mkdirSync(profile);
  const env=Object.fromEntries(Object.entries(process.env).filter(([n])=>
    /^(SystemRoot|WINDIR|PATH|ComSpec|TEMP|TMP|PATHEXT|ProgramFiles(?:\(x86\))?|ProgramData|SystemDrive|PROCESSOR_ARCHITECTURE)$/i.test(n)));
  Object.assign(env,{LOCALAPPDATA:profile,APPDATA:profile,USERPROFILE:profile,DB_PROBE:join(root,'probe.txt')});
  return {root,app,desktop,profile,env};
}

test('Launcher compilation is idempotent, fails closed and rolls back together with the app',windows,t=>{
  const {root}=sample(t);
  const target=join(root,launcher);
  assert.throws(()=>checkLauncher(root),/未找到/);
  writeFileSync(target,'unrelated');
  assert.throws(()=>installLauncher(root),/同名文件/);
  assert.equal(readFileSync(target,'utf8'),'unrelated');
  rmSync(target);
  assert.equal(installLauncher(root),true);
  const original=readFileSync(target);
  assert.ok(isLauncher(original));
  assert.equal(installLauncher(root),false);
  const next=Buffer.concat([read(source),Buffer.from('\n// next revision\n')]);
  const work=workspace(root);
  try{
    const prepare=cs=>stageDependencies(root,new Map([[source,cs],[icon,read(icon)]]),work);
    assert.equal(prepare(read(source)).length,0);
    assert.throws(()=>prepare(Buffer.from('broken C# source')),/编译/);
    const deps=prepare(next);
    assert.equal(deps.length,1);
    assert.deepEqual(readFileSync(target),original);
    assert.throws(()=>applyArchive(root,{changes:[]},work,{deps,finish:()=>{throw Error('rollback');}}),/rollback/);
    assert.deepEqual(readFileSync(target),original);
    applyArchive(root,{changes:[]},work,{deps});
    assert.ok(isLauncher(readFileSync(target)));
    assert.notDeepEqual(readFileSync(target),original);
    assert.equal(prepare(next).length,0);
  }finally{work.close();}
});

test('Packaging refuses a mismatched EXE digest even when a local build exists',()=>{
  const inputs=new Map([[source,read(source)],[icon,read(icon)]]);
  assert.throws(()=>releaseLauncher(inputs,'0'.repeat(64)),/校验值|同名文件|路径异常/);
});

// Exercise the real XAML, module loading, initial view and disposal. Stop
// before any QQ workers, use a private mutex, and never show a tray icon.
function isolatePanel({desktop}){
  const file=join(desktop,'panel.ps1');
  const id=randomUUID();
  const original=readFileSync(file,'utf8');
  const panel=original.replaceAll('\r\n','\n')
    .replaceAll('AstraQQ_Private_v1','DragonBotPrivate_'+id)
    .replaceAll('AstraQQ_Open_v1','DragonBotOpen_'+id);
  const start=panel.lastIndexOf('  $tray.Visible=$true\n');
  const end=panel.indexOf('\n} finally {',start);
  assert.ok(start>0&&end>start&&panel.slice(start,end).includes('Invoke-Start $false'));
  const probe=[
    '  if(!$window -or !$uiClose -or !$script:book){throw "incomplete WPF panel"}',
    '  if(!$Background){',
    '    $window.ShowActivated=$false; $window.ShowInTaskbar=$false; $window.Opacity=0',
    '    $window.Show(); if(!$window.IsVisible){throw "open"}; $window.Hide()',
    '  }',
    '  $process=[Diagnostics.Process]::GetCurrentProcess().ProcessName',
    '  $thread=[Threading.Thread]::CurrentThread.GetApartmentState()',
    '  $facts=@($process,$thread,$Background.IsPresent,$window.IsVisible,$script:isPortable,$dir)',
    '  [IO.File]::WriteAllLines($env:DB_PROBE,[string[]]$facts)'
  ].join('\n');
  writeFileSync(file,panel.slice(0,start)+probe+panel.slice(end));
  const shortcuts=join(desktop,'shortcuts.ps1');
  writeFileSync(shortcuts,readFileSync(shortcuts,'utf8').replaceAll("[Environment]::GetFolderPath('Startup')",'$env:LOCALAPPDATA'));
}

function probe(fixture,processName,portable,background){
  const {env,root,profile}=fixture;
  const facts=readFileSync(env.DB_PROBE,'utf8').trim().split(/\r?\n/);
  assert.deepEqual(facts,[processName,'STA',background?'True':'False','False',portable?'True':'False',
    portable?join(root,'用户数据'):join(profile,'AstraQQ')]);
}
function ps(env,script){
  return spawnSync('powershell.exe',['-NoProfile','-NoLogo','-STA','-NonInteractive','-Command',script],
    {env,encoding:'utf8',windowsHide:true,timeout:30000});
}

test('The WPF panel can initialize in isolation with no accounts or workers',windows,t=>{
  const f=sample(t);
  isolatePanel(f);
  const result=ps({...f.env,ASTRA_QQ_DIR:f.desktop,ASTRA_QQ_BACKGROUND:'yes'},
    "$ErrorActionPreference='Stop'; & ([scriptblock]::Create([IO.File]::ReadAllText((Join-Path $env:ASTRA_QQ_DIR 'panel.ps1'))))");
  assert.equal(result.status,0,result.stderr);
  probe(f,'powershell',false,true);
});

test('Real x64 EXE hosts source and portable panels in-process without a console or QQ',windows,t=>{
  const f=sample(t);
  const exe=join(f.root,launcher);
  // Release validation must exercise the exact binary going into the ZIP.
  // Ordinary source checkouts build a fresh host without using a local EXE.
  const pin=process.env.DRAGONBOT_TEST_LAUNCHER_SHA256;
  if(pin){
    const inputs=new Map([source,icon,'desktop/panel.ps1','desktop/panel.xaml'].map(name=>[name,read(name)]));
    writeFileSync(exe,releaseLauncher(inputs,pin),{flag:'wx'});
  }else installLauncher(f.root);
  // Capture the native error code. Node reports a local App Control denial
  // only as UNKNOWN, which must not hide unrelated execution failures.
  const checked=ps({...f.env,DB_EXE:exe},[
    "$ErrorActionPreference='Stop'",
    '$info=New-Object Diagnostics.ProcessStartInfo',
    '$info.FileName=$env:DB_EXE',
    "$info.Arguments='--check'",
    '$info.UseShellExecute=$false',
    'try{$p=[Diagnostics.Process]::Start($info)}catch{',
    '  if($_.Exception.GetBaseException().NativeErrorCode -eq 4551){exit 4551}',
    '  throw',
    '}',
    'if(!$p.WaitForExit(20000)){$p.Kill();throw "check timeout"}',
    'exit $p.ExitCode'
  ].join('\n'));
  if(checked.status===4551&&!process.env.CI&&!pin){t.skip('Windows App Control blocked an unsigned EXE (4551)');return;}
  assert.equal(checked.status,0,checked.stderr);
  assert.ok(!existsSync(join(f.profile,'AstraQQ')));
  function invoke({env,root},args,code=0){
    const r=spawnSync(join(root,launcher),args,{env,windowsHide:true,timeout:30000,encoding:'utf8'});
    assert.equal(r.status,code,r.error?.message||r.stderr);
  }
  invoke(f,['--unexpected'],2);
  isolatePanel(f);
  invoke(f,['--background']);
  probe(f,'DragonBot',false,true);
  invoke(f,[]);
  probe(f,'DragonBot',false,false);
  const portable=sample(t,true);
  copyFileSync(exe,join(portable.root,launcher));
  invoke(portable,['--check']);
  assert.ok(!existsSync(join(portable.root,'用户数据')));
  isolatePanel(portable);
  invoke(portable,['--background']);
  probe(portable,'DragonBot',true,true);
  assert.ok(!existsSync(join(portable.profile,'AstraQQ')));
  writeFileSync(join(portable.desktop,'panel.xaml'),'<not valid>');
  invoke(portable,['--check'],1);
});
