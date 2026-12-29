import {test} from 'node:test';
import assert from 'node:assert/strict';
import {spawnSync} from 'node:child_process';
import {copyFileSync,mkdirSync,mkdtempSync,readFileSync,readdirSync,rmSync,writeFileSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {dirname,join} from 'node:path';
import {pathToFileURL} from 'node:url';
import * as modules from 'node:module';
import {projectRoot} from '../../src/paths.mjs';
import {callRanges,captionMenu} from '../../src/calls/call-options.mjs';
import {nativeMenu} from '../../src/calls/native-voice.mjs';
import {parseCompanion,profileDir} from '../../src/companion.mjs';
import {buildLauncher,desktopInputs,icon,markup} from '../../scripts/build-launcher.mjs';

const read=name=>readFileSync(join(projectRoot,name),'utf8');
const windows=process.platform==='win32'&&process.arch==='x64';

test('Double-click goes directly to the x64 application and the source tree has no script host dependency',()=>{
  const launcher=read('启动 DragonBot.cmd'),host=read('desktop/Launcher.cs');
  assert.match(launcher,/start "" "%~dp0DragonBot\.exe" --background/);
  assert.match(launcher,/start "" "%~dp0DragonBot\.exe"\r?\n/);
  assert.doesNotMatch(launcher,/[^\x00-\x7f]|%\*/i);
  assert.match(host,/AppDomain\.CurrentDomain\.BaseDirectory/);
  assert.match(host,/\[STAThread\]/);
  assert.doesNotMatch(host,/Process\.Start|cmd\.exe/);
  assert.match(read(markup),/ShowInTaskbar="True"/);
  assert.doesNotMatch(read(markup),/深度|ModeDeep|ModeLive|最小化到托盘|打开 Astra QQ/);
  const forbidden=new RegExp(['power'+'shell','pw'+'sh','WScript'+'\\.Shell','\\.ps'+'(?:1|d1|m1)\\b','System\\.Management\\.'+'Automation'].join('|'),'i');
  for(const name of JSON.parse(read('scripts/source-files.json'))){
    assert.doesNotMatch(name,forbidden);
    if(/\.(?:cs|csproj|mjs|js|py|cmd|xaml|json|md)$/i.test(name))assert.doesNotMatch(read(name),forbidden,name);
  }
});

function temp(t){
  const dir=mkdtempSync(join(tmpdir(),'qq-workers-面板 & (x64)! '));
  t.after(()=>rmSync(dir,{recursive:true,force:true,maxRetries:5}));
  return dir;
}
function fixture(root,mode){
  const put=(path,bytes)=>{
    const file=join(root,path);
    mkdirSync(dirname(file),{recursive:true});
    writeFileSync(file,bytes);
  };
  for(const path of [icon,markup,'prompts/大肥鱼.md','prompts/大肥鱼语音.md'])
    put(path,readFileSync(join(projectRoot,path)));
  put('DragonBot.exe','placeholder for shortcut tests only');
  put('启动 DragonBot.cmd','@rem previous target');
  put('local/node-path.txt',process.execPath);
  for(const name of ['qrcode-terminal','ws'])put('node_modules/'+name+'/package.json','{}');
  const link=name=>JSON.stringify(pathToFileURL(join(projectRoot,'tests/support/'+name)).href);
  put('src/bridge.mjs',mode==='workers'?'import '+link('offline-bridge.mjs')+';':'import '+link('desktop/echo.mjs')+';');
  if(mode==='preview'){
    const sdk='components/webview2/1.0.4443.33';
    for(const name of ['Microsoft.Web.WebView2.Core.dll','Microsoft.Web.WebView2.Wpf.dll','WebView2Loader.dll'])
      put('AstraQQ/'+sdk+'/'+name,readFileSync(join(process.env.LOCALAPPDATA,'AstraQQ',sdk,name)));
    for(const model of ['silver-v1','whale-v1'])for(const name of ['runtime.js','model.bin'])
      put('local/avatar/'+model+'/'+name,readFileSync(join(process.env.DRAGONBOT_TEST_AVATARS,model,name)));
    put('src/companion-tools.mjs','import '+link('../../src/companion-tools.mjs')+';');
  }else put('src/companion-tools.mjs','import '+link('desktop/helper.mjs')+';');
  put('menu.json',JSON.stringify({native:nativeMenu({},[]),ranges:callRanges,
    caption:captionMenu({protocol:'openai',model:'gpt-6-luna'}),other:captionMenu({protocol:'compatible',model:'local'})}));
  const wave=Buffer.alloc(16044);
  wave.write('RIFF');wave.writeUInt32LE(wave.length-8,4);wave.write('WAVEfmt ',8);
  wave.writeUInt32LE(16,16);wave.writeUInt16LE(1,20);wave.writeUInt16LE(1,22);
  wave.writeUInt32LE(8000,24);wave.writeUInt32LE(16000,28);
  wave.writeUInt16LE(2,32);wave.writeUInt16LE(16,34);wave.write('data',36);wave.writeUInt32LE(16000,40);
  put('demo.wav',wave);
  const keep=/^(?:PATH|SystemRoot|ComSpec|windir|SystemDrive|PATHEXT|TEMP|TMP|HOMEDRIVE|HOMEPATH|ProgramFiles(?:\(x86\))?|ProgramData|PROCESSOR_ARCHITECTURE|NUMBER_OF_PROCESSORS|OS|LANG)$/i;
  return {...Object.fromEntries(Object.entries(process.env).filter(([k])=>keep.test(k))),
    LOCALAPPDATA:root,APPDATA:root,USERPROFILE:root,TEST_NODE:process.execPath};
}
function checkWhale(root){
  const raw=JSON.parse(readFileSync(join(root,'profile.json'),'utf8'));
  for(const key of ['openaiKey','customKey','deepseekKey','login','greeting','preset'])assert(!Object.hasOwn(raw,key));
  const p=parseCompanion(raw);
  assert.match(p.id,/^[a-f0-9]{32}$/);
  assert.equal(profileDir(root,p.id),join(root,'companions',p.id));
  assert.equal(p.name,'大肥鱼');
  assert.equal(p.personality,read('prompts/大肥鱼.md').trim());
  assert.equal(p.voiceStyle,read('prompts/大肥鱼语音.md').trim());
  assert.equal(p.avatar,'whale');
  assert.equal(p.localAsr,true);
  assert.deepEqual([p.chatSource,p.callSource,p.auxSource],Array(3).fill('deepseek'));
  assert.deepEqual([p.model,p.voiceModel,p.auxModel],Array(3).fill('deepseek-flash'));
}
function checkWorkers(root){
  for(const [id,text] of [['first','主账号回信'],['second','小满回信'],['subscriber','一起去看海。']])
    assert.equal(readFileSync(join(root,id+'.reply'),'utf8'),text);
  const sealed=readFileSync(join(root,'AstraQQ','companions.dpapi'));
  assert.doesNotMatch(sealed.toString(),/primary|alternate|fixture:latest|小满/);
}

test('C# WPF panel and isolated desktop-to-worker transport',{skip:!windows},async t=>{
  const base=temp(t),folder='tests/support/desktop/';
  const sources=readdirSync(join(projectRoot,folder)).filter(f=>f.endsWith('.cs')).sort();
  const tests=sources.map(f=>'#line 1 "'+f+'"\n'+read(folder+f)+'\n#line default\n').join('\n');
  const exe=join(base,'DesktopTests.exe');
  writeFileSync(exe,buildLauncher(desktopInputs(),{tests}));
  const cases={
    layout:'Render the WPF pages using an isolated companion and check page visibility',
    workers:"Three isolated bridge processes, account binding, voice propagation, QQ pause, ASR and subscription reload",
    models:"OpenAI, Codex, DeepSeek and compatible providers, separate credentials, stale lookups and budgets",
    profiles:"Encrypted profiles, legacy prompts and credentials, private greetings and damaged storage",
    calls:"Desktop calls, invite countdown, fixed tunnels, avatar studio and Bilibili account controls",
    preferences:"Caption and ASR selection, unavailable engines, validation, queued changes and rollback",
    voices:"Language-specific voice library, QQ choices, reference integrity, transcript editing and ASR fallbacks",
    memory:"Full Unicode memory edits, revision conflicts, selective export and stale worker results",
    native:"Deliberate native, conversion and design requests, cache, confirmation, cancellation and stale results",
    host:'Window resources, resize, tray, shortcut conflicts and portable defaults',
  };
  if(process.env.DRAGONBOT_TEST_AVATARS)cases.preview='Live WebView2 rendering of both verified local characters';
  for(const [mode,title] of Object.entries(cases)){
    await t.test(title,{skip:mode==='workers'&&!modules.registerHooks},t=>{
      const root=temp(t);
      const run=spawnSync(exe,[mode],{env:fixture(root,mode),cwd:root,encoding:'utf8',windowsHide:true,timeout:95000});
      assert.equal(run.status,0,[run.error?.message,run.stdout,run.stderr].filter(Boolean).join('\n'));
      assert.match(run.stdout,/completed \d+ assertions/);
      if(mode==='profiles')checkWhale(root);
      if(mode==='workers')checkWorkers(root);
      if(mode==='layout'&&process.env.DRAGONBOT_TEST_RENDER){
        const output=mkdtempSync(join(process.env.DRAGONBOT_TEST_RENDER,'ui-'));
        for(const file of readdirSync(root).filter(f=>f.endsWith('.png')))copyFileSync(join(root,file),join(output,file));
      }
    });
  }
});
