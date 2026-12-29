import {test} from 'node:test';
import assert from 'node:assert/strict';
import {spawn,spawnSync} from 'node:child_process';
import {setTimeout as wait} from 'node:timers/promises';
import {once} from 'node:events';
import {updateLease} from '../../scripts/update/lock.mjs';
import {sha256} from '../../scripts/setup/files.mjs';
import {copyFileSync,existsSync,mkdirSync,mkdtempSync,readFileSync,readdirSync,rmSync,writeFileSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {projectRoot} from '../../src/paths.mjs';
import {checkLauncher,installLauncher,isLauncher,releaseLauncher,desktopInputs,bindings,source,icon,launcher} from '../../scripts/build-launcher.mjs';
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
    if(/\.(xaml|cs)$/i.test(name))copyFileSync(join(projectRoot,'desktop',name),join(desktop,name));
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
  Object.assign(env,{LOCALAPPDATA:profile,APPDATA:profile,USERPROFILE:profile});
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
  // Start with an earlier local revision. The incoming revision is the
  // actual source under test, so release QA exercises the packaged binary.
  const previous=Buffer.concat([read(source),Buffer.from('\n// previous revision\n')]);
  writeFileSync(join(root,source),previous);
  assert.equal(installLauncher(root),true);
  const original=readFileSync(target);
  assert.ok(isLauncher(original));
  assert.equal(installLauncher(root),false);
  const next=read(source);
  const desktopSHA256=process.env.DRAGONBOT_TEST_LAUNCHER_SHA256;
  const work=workspace(root);
  try{
    const prepare=(cs,options)=>stageDependencies(root,desktopInputs(root).set(source,cs),work,options);
    assert.equal(prepare(previous).length,0);
    const input=desktopInputs(root);
    const markup='desktop/panel.xaml';
    input.set(markup,Buffer.from(input.get(markup).toString().replace(/\r\n/g,'\n')));
    assert.deepEqual(stageDependencies(root,input,work),[]);
    assert.throws(()=>prepare(Buffer.from('broken C# source')),/编译/);
    assert.throws(()=>prepare(next,{desktopSHA256:'0'.repeat(64)}),/校验值/);
    assert.deepEqual(readFileSync(target),original);
    const deps=prepare(next,{desktopSHA256});
    assert.equal(deps.length,1);
    assert.deepEqual(readFileSync(target),original);
    const plan={changes:[{name:source,actual:sha256(previous),data:next}]};
    assert.throws(()=>applyArchive(root,plan,work,{deps,finish:()=>{throw Error('rollback');}}),/rollback/);
    assert.deepEqual(readFileSync(target),original);
    assert.deepEqual(readFileSync(join(root,source)),previous);
    // A retry owns a new staging area. Files restored during rollback stay
    // in the original area until it is closed.
    const retry=workspace(root);
    try{
      const staged=stageDependencies(root,desktopInputs(root).set(source,next),retry,{desktopSHA256});
      applyArchive(root,plan,retry,{deps:staged});
    }finally{retry.close();}
    assert.deepEqual(readFileSync(join(root,source)),next);
    assert.ok(isLauncher(readFileSync(target)));
    assert.notDeepEqual(readFileSync(target),original);
    if(desktopSHA256)assert.deepEqual(readFileSync(target),read(launcher));
    checkLauncher(root);
    assert.equal(prepare(next).length,0);
  }finally{work.close();}
});

test('An unusable desktop never replaces the installed copy or stages an update',windows,t=>{
  const {root}=sample(t);
  const work=workspace(root);
  try{
    installLauncher(root);
    const old=readFileSync(join(root,launcher));
    const xml='desktop/panel.xaml';
    writeFileSync(join(root,xml),Buffer.concat([read(xml),Buffer.from('<invalid>')]));
    const files=desktopInputs(root);
    for(const attempt of [()=>installLauncher(root),()=>stageDependencies(root,files,work)]){
      assert.throws(attempt,/启动自检未完成|Windows 未能启动/);
      assert.deepEqual(readFileSync(join(root,launcher)),old);
      assert.ok(!existsSync(join(work.stage,launcher)));
    }
  }finally{work.close();}
});

test('Packaging refuses a mismatched EXE digest even when a local build exists',()=>{
  const inputs=desktopInputs();
  assert.throws(()=>releaseLauncher(inputs,'0'.repeat(64)),/校验值|同名文件|路径异常/);
});

test('Generated bindings use the window namescope, including controls outside nested templates',()=>{
  const xml=read('desktop/panel.xaml').toString('utf8');
  const generated=bindings(xml);
  assert.equal(generated.match(/ = Control</g).length,484);
  assert.doesNotMatch(generated,/ui(?:PART_|Highlight|Active\b)/);
  assert.match(generated,/uiNativePicker = Control<ComboBox>/);
  assert.throws(()=>bindings(xml+'<Button Name="Close"/>'),/名称/);
  assert.throws(()=>bindings('<Grid/>'),/主面板/);
});

test('Real windowed x64 EXE checks both layouts and isolates a live portable tray from normal users',windows,async t=>{
  const pin=process.env.DRAGONBOT_TEST_LAUNCHER_SHA256;
  const bytes=releaseLauncher(desktopInputs(),pin);
  const f=sample(t),portable=sample(t,true);
  function invoke({env,root},args,code=0){
    const r=spawnSync(join(root,launcher),args,{env,windowsHide:true,timeout:30000,encoding:'utf8'});
    assert.equal(r.status,code,r.error?.message||r.stderr);
  }
  for(const fixture of [f,portable]){
    writeFileSync(join(fixture.root,launcher),bytes,{flag:'wx'});
    invoke(fixture,['--check']);
    invoke(fixture,['--unexpected'],2);
    assert.ok(!existsSync(join(fixture.profile,'AstraQQ')));
    assert.ok(!existsSync(join(fixture.root,'用户数据')));
  }
  const child=spawn(join(portable.root,launcher),['--background'],{cwd:portable.root,env:portable.env,windowsHide:true});
  const done=once(child,'exit');
  const folder=join(portable.root,'用户数据'),status=join(folder,'status.json');
  try{
    let report;
    for(let i=0;i<150&&child.exitCode===null;i++){
      try{report=JSON.parse(readFileSync(status,'utf8'));}catch{}
      if(report?.phase==='noKey'&&report.tray)break;
      await wait(100);
    }
    assert.equal(report?.phase,'noKey');
    assert.equal(report.pid,child.pid);
    assert.equal(report.panel,false);
    assert.equal(report.tray,true);
    assert.equal(report.bridgePid,0);
    assert.ok(!existsSync(join(portable.profile,'AstraQQ')));
    await assert.rejects(updateLease(folder),/仍在运行/);
    invoke(portable,['--background']);
    assert.equal(child.exitCode,null);
    assert.equal(JSON.parse(readFileSync(status,'utf8')).pid,child.pid);
  }finally{
    if(child.exitCode===null)child.kill();
    await done;
  }
  writeFileSync(join(portable.desktop,'panel.xaml'),'<not valid>');
  invoke(portable,['--check'],1);
});
