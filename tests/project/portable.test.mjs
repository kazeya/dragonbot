import {test} from 'node:test';
import assert from 'node:assert/strict';
import {spawnSync} from 'node:child_process';
import {copyFileSync,mkdirSync,mkdtempSync,readdirSync,rmSync,writeFileSync} from 'node:fs';
import {join} from 'node:path';
import {tmpdir} from 'node:os';
import {pathToFileURL} from 'node:url';
import {projectRoot} from '../../src/paths.mjs';
import {shippedFile} from '../../scripts/portable/verify.mjs';

function fixture(t){
  const base=mkdtempSync(join(tmpdir(),'DragonBot 新目录 & '));
  t.after(()=>rmSync(base,{recursive:true,force:true,maxRetries:3,retryDelay:100}));
  return base;
}

test('A moved portable app resolves its own user data without changing a normal installation',async t=>{
  const base=fixture(t);
  const profile=join(base,'ordinary');
  mkdirSync(profile);
  for(const edition of ['source','lite','full']){
    const root=join(base,edition,'app');
    mkdirSync(join(root,'src'),{recursive:true});
    copyFileSync(join(projectRoot,'src/paths.mjs'),join(root,'src/paths.mjs'));
    if(edition!=='source'){
      mkdirSync(join(root,'runtime'));
      writeFileSync(join(root,'runtime/portable.json'),JSON.stringify({format:1,edition}));
    }
    const result=spawnSync(process.execPath,['--input-type=module','-e',
      'import {dataRoot,localRoot} from '+JSON.stringify(pathToFileURL(join(root,'src/paths.mjs')).href)+
      ';console.log(JSON.stringify([dataRoot(),localRoot,process.env.LOCALAPPDATA]))'],{
      env:{SystemRoot:process.env.SystemRoot??'',LOCALAPPDATA:profile},cwd:base,windowsHide:true,encoding:'utf8'
    });
    assert.equal(result.status,0,result.stderr);
    const data=edition==='source'?join(profile,'AstraQQ'):join(base,edition,'用户数据');
    assert.deepEqual(JSON.parse(result.stdout),[data,join(root,'local'),profile]);
  }
  assert.deepEqual(readdirSync(profile),[]);
});

test('Portable integrity checks never accept a user data path or alternate stream',()=>{
  const base=projectRoot.replace(/[\\/]$/,'');
  for(const name of ['app/runtime/node.exe','DragonBot.exe','启动 DragonBot.cmd','先读我.txt','工具/检查文件.cmd'])
    assert.equal(shippedFile(base,name),join(base,name));
  for(const name of ['用户数据/a.dpapi','app/../用户数据/a','app//a','app/X:secret','app/..\\secret',
    'app/./secret','app/\0','C:\\absolute','/app/anything','app/','../private','DragonBot.exe.bak','other.exe'])
    assert.throws(()=>shippedFile(base,name));
});

test('Portable Breeze can initialize the Windows torch cache without inheriting the login',t=>{
  const base=fixture(t);
  const root=join(base,'app'),calls=join(root,'src','calls');
  mkdirSync(calls,{recursive:true});
  mkdirSync(join(root,'runtime'));
  writeFileSync(join(root,'runtime','portable.json'),'{"format":1,"edition":"full"}');
  copyFileSync(join(projectRoot,'src/paths.mjs'),join(root,'src/paths.mjs'));
  copyFileSync(join(projectRoot,'src/calls/live-speech.mjs'),join(calls,'live-speech.mjs'));
  writeFileSync(join(calls,'call-options.mjs'),"export const defaults={ttsZh:'whale'};");
  writeFileSync(join(calls,'tts-models.mjs'),"export const modelsByLanguage={zh:['breeze']},modelFor=()=>'breeze';");
  writeFileSync(join(calls,'voice-paths.mjs'),[
    'export const voicePaths={},hasEngine=()=>true,breezeHome=null,modelAvailability=null;',
    "export const referenceFor=()=>({id:'whale',refText:'你好'}),speechRunner=()=>({});"
  ].join('\n'));
  // Intercept only the fixture's child launch. Neither Python nor a GPU is needed.
  const probe=[
    "import cp from 'node:child_process'; import {syncBuiltinESMExports} from 'node:module';",
    "import assert from 'node:assert/strict';",
    "cp.spawn=(_exe,_args,{env})=>{assert.equal(env.USERNAME,'DragonBot');",
    "assert.ok(!env.USER&&!env.OPENAI_API_KEY);throw Error('checked')};",
    'syncBuiltinESMExports();',
    "const {openSpeech}=await import('./live-speech.mjs');",
    "assert.throws(()=>openSpeech({language:'zh'}),/^Error: checked$/);"
  ].join('\n');
  const result=spawnSync(process.execPath,['--input-type=module','-e',probe],{
    cwd:calls,windowsHide:true,encoding:'utf8',timeout:15000,
    env:{SystemRoot:process.env.SystemRoot??'',USERNAME:'Private',USER:'Private',OPENAI_API_KEY:'dummy'}
  });
  assert.equal(result.status,0,result.stderr);
});
