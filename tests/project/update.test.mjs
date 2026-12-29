import test from 'node:test';
import assert from 'node:assert/strict';
import {existsSync,mkdirSync,mkdtempSync,readFileSync,readdirSync,renameSync,rmSync,writeFileSync,symlinkSync,linkSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {dirname,join} from 'node:path';
import {zipSync} from 'fflate';
import {sha256} from '../../scripts/setup/files.mjs';
import {update,stageDependencies} from '../../scripts/update.mjs';
import {applyArchive,installation,planArchive,unpack,workspace} from '../../scripts/update/archive.mjs';
import {updateLease,withUpdateLock} from '../../scripts/update/lock.mjs';
import {commands,gitUpdate} from '../../scripts/update/git.mjs';
import {github,newer,sourceBranch} from '../../scripts/update/github.mjs';

const ok=async()=>true,log=()=>{},old='2.1.0',next='2.2.0',sha='a'.repeat(40);
const sourceList='scripts/source-files.json',receipt='app/release.json';
function temp(t){
  const root=mkdtempSync(join(tmpdir(),'DragonBot 更新 '));
  t.after(()=>rmSync(root,{recursive:true,force:true,maxRetries:3}));
  return root;
}
function put(root,name,bytes){
  const path=join(root,name);
  mkdirSync(dirname(path),{recursive:true});
  writeFileSync(path,bytes);
}
function fixture(portable,version=old,extra={}){
  const prefix=portable?'app/':'';
  const pkg={name:'astra-qq',version};
  const files={'启动 DragonBot.cmd':'launch','更新 DragonBot.cmd':'update',
    [prefix+'package.json']:JSON.stringify(pkg),
    [prefix+'package-lock.json']:JSON.stringify({packages:{'':pkg}}),
    [prefix+'desktop/Panel.cs']:'panel '+version,
    [prefix+'src/bridge.mjs']:'bridge '+version,
    [prefix+'desktop/Launcher.cs']:'app',
    [prefix+'desktop/panel.xaml']:'markup',
    [prefix+'assets/astra.ico']:'icon',
    [prefix+'scripts/setup/runtime.mjs']:'runtime',
    [prefix+'scripts/windows.cmd']:'windows',
    [prefix+'scripts/build-launcher.mjs']:'build',
    [prefix+'scripts/update.mjs']:'module',
    ...extra};
  if(portable){
    files['app/runtime/node.exe']='node '+version;
    files[receipt]=JSON.stringify({product:'DragonBot',version,target:'win32-x64',
      sha256:Object.fromEntries(Object.entries(files).map(([name,data])=>[name,sha256(data)]))});
  }else files[sourceList]=JSON.stringify([...Object.keys(files),sourceList]);
  return files;
}
function write(root,files){
  for(const [name,data] of Object.entries(files))put(root,name,data);
}
function pack(files,dir=files[receipt]?'DragonBot':'dragonbot-01234'){
  return zipSync(Object.fromEntries(Object.entries(files).map(([path,s])=>[dir+'/'+path,Buffer.from(s)])));
}
const apiFor=files=>({
  head:async()=>sha,source:async revision=>{assert.equal(revision,sha);return pack(files);},
  release:async()=>({version:next,file:'windows.zip',bytes:async()=>pack(files)})
});
const unchanged=(root,files)=>{
  for(const [name,data] of Object.entries(files))assert.equal(readFileSync(join(root,name),'utf8'),data,name);
  assert.ok(!readdirSync(root).some(p=>p.startsWith('.dragonbot-update-')));
};

test('stable release comparison is numeric and never selects an older build',()=>{
  assert.equal(newer('2.9.9','2.10.0'),true);
  assert.equal(newer('2.10.0','2.9.99'),false);
  assert.equal(newer(next,next),false);
  for(const tag of ['v2.1','2.2.0-beta','2.2.0/other','02.2.0'])assert.throws(()=>newer(old,tag));
});
test('ZIP checks and cancellation do not download releases or overwrite user files',async t=>{
  const root=temp(t),files=fixture(true);
  write(root,files);
  const client={release:async()=>({version:next,bytes:assert.fail})};
  assert.equal(await update(root,{log,client,check:true,approve:assert.fail}),'available');
  assert.equal(await update(root,{log,client,approve:async()=>false}),'cancelled');
  assert.equal(await update(root,{log,client:{release:async()=>({version:'1.0.0'})},approve:assert.fail}),'current');
  unchanged(root,files);
});
test('portable update replaces only listed files, including its own launcher and runtime',async t=>{
  const root=temp(t),before=fixture(true,old,{'app/src/obsolete.mjs':'old'});
  const after=fixture(true,next,{'更新 DragonBot.cmd':'new','app/src/new.mjs':'new'});
  const own={'app/local/prompts/人格设定.md':'custom','app/node_modules/@tencent-connect/qqbot-connector/note':'on demand','notes.txt':'my notes'};
  write(root,{...before,...own});
  assert.equal(await update(root,{client:apiFor(after),approve:ok,log,prepare:assert.fail}),'updated');
  assert.equal(existsSync(join(root,'app/src/obsolete.mjs')),false);
  unchanged(root,{...after,...own});
  assert.equal(await update(root,{client:apiFor(after),approve:assert.fail,log}),'current');
});
test('source ZIP saves previous files once and subsequently refuses to replace local edits',async t=>{
  const root=temp(t),files=fixture(false),after=fixture(false,next);
  const own={'local/config.json':'personal','local/prompts/人格设定.md':'mine','node_modules/keep':'installed'};
  write(root,{...files,...own});
  const opts={log,client:apiFor(after),approve:ok,prepare:()=>[]};
  assert.equal(await update(root,{...opts,check:true}),'available');
  unchanged(root,{...files,...own});
  assert.equal(await update(root,opts),'updated');
  const store=join(root,'local/update-backups');
  const [backup]=readdirSync(store);
  assert.equal(readFileSync(join(store,backup,'src/bridge.mjs'),'utf8'),files['src/bridge.mjs']);
  assert.equal(JSON.parse(readFileSync(join(root,'local/github-source.json'))).revision,sha);
  assert.equal(await update(root,opts),'current');
  unchanged(root,{...after,...own});
  put(root,'desktop/Panel.cs','edited by user');
  await assert.rejects(update(root,opts),/有改动/);
  assert.equal(readFileSync(join(root,'desktop/Panel.cs'),'utf8'),'edited by user');
  assert.deepEqual(readdirSync(store),[backup]);
});
test('wrong platform, release number, file hashes and partial manifests are rejected',t=>{
  const root=temp(t),files=fixture(true),target=fixture(true,next);
  write(root,files);
  const plan=f=>planArchive(root,installation(root,true),pack(f),next);
  assert.throws(()=>plan({...target,'app/src/bridge.mjs':'bad'}),/校验失败/);
  assert.throws(()=>plan({...target,'app/src/extra.mjs':'extra'}),/数量/);
  assert.throws(()=>plan({...target,[receipt]:target[receipt].replace('win32','other')}),/版本或平台/);
  assert.throws(()=>plan(files),/版本或平台/);
  assert.throws(()=>plan({...target,[receipt]:'not valid'}),/清单/);
  unchanged(root,files);
});
test('ZIP refuses parent paths, reserved devices, case aliases and protected data',()=>{
  for(const name of ['../outside','src/x/../file','src/PRN.txt','src/file.','src/.Git/x','app/local/config.json','app/runtime/new.exe',
    'app/src/file:stream','app/src/other\\file','app/node_modules/@tencent-connect/qqbot-connector/key','local/node-path.txt'])
    assert.throws(()=>unpack(pack({[name]:'oops'},'DragonBot'),true));
  assert.throws(()=>unpack(pack({'src/file':'a','src/FILE':'b'}),false));
  assert.throws(()=>unpack(pack({'local/config.json':'new'}),false));
});
test('conflicting local additions, hard links and directory junctions are not followed',t=>{
  const root=temp(t),files=fixture(true);
  write(root,files);
  const candidate=pack(fixture(true,next,{'app/docs/new.md':'new'}));
  const plan=()=>planArchive(root,installation(root,true),candidate,next);
  const dir=temp(t);
  put(dir,'outside','own file');
  symlinkSync(dir,join(root,'app/docs'),'junction');
  assert.throws(plan,/链接/);
  rmSync(join(root,'app/docs'),{recursive:true});
  mkdirSync(join(root,'app/docs'));
  linkSync(join(dir,'outside'),join(root,'app/docs/new.md'));
  assert.throws(plan,/链接/);
  rmSync(join(root,'app/docs/new.md'));
  put(root,'app/docs/new.md','personal');
  assert.throws(plan,/有改动/);
  unchanged(dir,{outside:'own file'});
});
test('write error or changes during validation undo all earlier replacements',t=>{
  for(const race of [false,true]){
    const root=temp(t),files=fixture(true);
    write(root,files);
    const plan=planArchive(root,installation(root,true),pack(fixture(true,next)),next);
    const work=workspace(root);
    if(race){
      const name=plan.changes.at(-1).name;
      files[name]='external change';
      put(root,name,files[name]);
    }
    let n=0;
    try{
      assert.throws(()=>applyArchive(root,plan,work,{move(a,b){
        if(!race&&++n===4)throw Error('disk full');
        renameSync(a,b);
      }}),/已恢复原文件/);
    }finally{work.close();}
    unchanged(root,files);
  }
});
test('optional memory engine stays optional and version-only bumps need no npm request',t=>{
  const root=temp(t),work=workspace(root);
  write(root,{...fixture(false),'node_modules/keep':'ok'});
  const files=new Map([['package-lock.json',fixture(false,next)['package-lock.json']]]);
  files.set('src/memory/engine/package-lock.json','{}');
  try{assert.deepEqual(stageDependencies(root,files,work),[]);}finally{work.close();}
});

const releaseName='DragonBot-'+next+'-Windows-x64.zip';
const asset=(id,name,size)=>({id,name,size,state:'uploaded'});
function releaseClient({bytes='test data',hash=sha256(bytes),sum=hash,redirect}={}){
  const calls=[];
  const client=github('.',{credential:()=> 'private-test',request:async(url,{headers,redirect:mode})=>{
    calls.push({url,headers});
    assert.equal(mode,'manual');
    if(url.hostname!=='api.github.com'){
      assert.equal(headers.Authorization,undefined);
      return new Response(bytes);
    }
    if(!headers.Authorization)return new Response('',{status:404});
    assert.equal(headers.Authorization,'Bearer private-test');
    if(url.pathname.endsWith('/releases/latest'))return Response.json({tag_name:'v'+next,assets:[
      {...asset(1,releaseName,bytes.length),digest:hash&&'sha256:'+hash},asset(2,'SHA256SUMS.txt',99)
    ]});
    assert.equal(headers.Accept,'application/octet-stream');
    if(url.pathname.endsWith('/assets/2'))return new Response(sum+'  '+releaseName+'\r\n');
    assert.ok(url.pathname.endsWith('/assets/1'));
    return Response.redirect(redirect||'https://release-assets.githubusercontent.com/asset');
  }});
  return {client,calls};
}
test('private GitHub releases use separate assets, check both digests and do not forward credentials',async()=>{
  const {client,calls}=releaseClient();
  const release=await client.release();
  assert.equal(release.version,next);
  assert.equal((await release.bytes()).toString(),'test data');
  assert.equal(calls.length,5);
  assert.equal(calls[0].headers.Authorization,undefined);
  assert.equal(calls.at(-1).headers.Authorization,undefined);
  const fallback=await releaseClient({hash:null,sum:sha256('test data')}).client.release();
  assert.equal((await fallback.bytes()).toString(),'test data');
});
test('checksum disagreements, altered bytes and redirects outside GitHub stop the download',async()=>{
  for(const opts of [{hash:'a'.repeat(64)},{sum:'a'.repeat(64)},{redirect:'https://example.com/fake'},
    {redirect:'http://codeload.github.com/repo'},{redirect:'https://api.github.com.example.com/file'}]){
    const release=await releaseClient(opts).client.release();
    await assert.rejects(release.bytes(),/校验|不属于 GitHub/);
  }
});
test('zipball pins the EXE branch commit and JSON media type and caps download size',async()=>{
  const c=github('.',{credential:assert.fail,request:async(url,{headers})=>{
    assert.equal(headers.Accept,'application/vnd.github+json');
    if(url.pathname.endsWith('/git/ref/heads/feature/exe-launcher'))return Response.json({object:{sha,type:'commit'}});
    assert.ok(url.pathname.endsWith('/zipball/'+sha));
    return new Response('over limit',{headers:{'content-length':String(500*1024*1024)}});
  }});
  await assert.rejects(c.source(await c.head()),/过大/);
  assert.throws(()=>c.source('../other'));
});
test('git updater rejects unofficial origins, other branches and protected paths',async()=>{
  const run=([key])=>({'rev-parse':'',remote:'https://github.com/other/repo',branch:sourceBranch})[key];
  assert.throws(()=>gitUpdate(run),/官方/);
  const good='git@github.com:Silverdragon003/dragonbot.git';
  assert.throws(()=>gitUpdate(args=>args[0]==='remote'?good:args[0]==='branch'?'main':run(args)),/feature\/exe-launcher 分支/);
  const change=gitUpdate(([key,flag,ref])=>({
    'rev-parse':flag==='--show-prefix'?'':ref==='HEAD'?'b'.repeat(40):sha,remote:good,branch:sourceBranch,
    'ls-remote':sha,status:'',fetch:'','merge-base':'',diff:'local/config.json\0'
  })[key]);
  await assert.rejects(change.apply(assert.fail),/本机数据/);
});
test('a real isolated Git fast-forward preserves private data, refuses dirty work and divergent history',async t=>{
  const area=temp(t),upstream=join(area,'upstream'),root=join(area,'working');
  for(const path of [root,upstream])mkdirSync(path);
  const remote=commands(upstream),local=commands(root);
  try{remote(['--version']);}catch{t.skip('Git unavailable');return;}
  const commit=run=>{run(['add','-A']);run(['-c','user.name=Tests','-c','user.email=tests@example.invalid','-c','commit.gpgsign=false','commit','-m','test']);};
  remote(['init','-b',sourceBranch]);
  write(upstream,{'.gitignore':'/local/\n/.dragonbot-update-*/\n','README.md':'old'});
  commit(remote);
  local(['clone',upstream,'.']);
  put(root,'local/settings','private');
  put(upstream,'README.md','new');
  commit(remote);
  const opts={log,approve:ok,git:(args,binary)=>args[0]==='remote'?'https://github.com/Silverdragon003/dragonbot.git':local(args,binary)};
  assert.equal(await update(root,{...opts,check:true}),'available');
  put(root,'README.md','mine');
  await assert.rejects(update(root,opts),/未提交/);
  unchanged(root,{'README.md':'mine'});
  put(root,'README.md','old');
  assert.equal(await update(root,opts),'updated');
  assert.equal(local(['rev-parse','HEAD']),remote(['rev-parse','HEAD']));
  unchanged(root,{'README.md':'new','local/settings':'private'});
  const launcher=Buffer.from('// host\n'),icon=Buffer.from([0,1,2,255,10,0]);
  put(upstream,'desktop/Launcher.cs',launcher);
  put(upstream,'assets/astra.ico',icon);
  commit(remote);
  let staged=false;
  assert.equal(await update(root,{...opts,prepare:(_,files)=>{
    assert.deepEqual(files.get('desktop/Launcher.cs'),launcher);
    assert.deepEqual(files.get('assets/astra.ico'),icon);
    staged=true;
    return [];
  }}),'updated');
  assert.ok(staged);
  put(upstream,'desktop/Settings.cs','original');
  put(upstream,'desktop/panel.xaml','window');
  commit(remote);
  const prepared=[];
  const prepare=(_,files)=>{
    prepared.push([...files.keys()].sort());
    assert.deepEqual(files.get('desktop/Launcher.cs'),launcher);
    assert.deepEqual(files.get('assets/astra.ico'),icon);
    assert.equal(String(files.get('desktop/panel.xaml')),'window');
    return [];
  };
  assert.equal(await update(root,{...opts,prepare}),'updated');
  renameSync(join(upstream,'desktop/Settings.cs'),join(upstream,'desktop/Options.cs'));
  commit(remote);
  assert.equal(await update(root,{...opts,prepare}),'updated');
  assert.deepEqual(prepared,['Settings','Options'].map(name=>['assets/astra.ico','desktop/Launcher.cs','desktop/'+name+'.cs','desktop/panel.xaml']));
  put(upstream,'README.md','upstream commit');
  commit(remote);
  put(root,'README.md','local commit');
  commit(local);
  await assert.rejects(update(root,opts),/分叉/);
  unchanged(root,{'README.md':'local commit','local/settings':'private'});
});

test('desktop updater releases its lock on errors, respects running older versions and rejects concurrent access',async t=>{
  const folder=temp(t),opts={folder};
  const lock=await updateLease(folder);
  try{
    await assert.rejects(withUpdateLock(assert.fail,opts),/仍在运行/);
  }finally{lock();}
  await assert.rejects(withUpdateLock(()=>{throw Error('fixture failure');},opts),/fixture failure/);
  put(folder,'status.json','\uFEFF'+JSON.stringify({pid:process.pid,phase:'online'}));
  await assert.rejects(withUpdateLock(assert.fail,opts),/仍在运行/);
  put(folder,'status.json',JSON.stringify({pid:process.pid,phase:'stopped'}));
  assert.equal(await withUpdateLock(async()=>'OK',opts),'OK');
  put(folder,'status.json',JSON.stringify({pid:2147483647,phase:'online'}));
  assert.equal(await withUpdateLock(async()=>'stale',opts),'stale');
  linkSync(join(folder,'desktop.lock'),join(folder,'unexpected-link'));
  await assert.rejects(updateLease(folder),/更新锁文件异常/);
});
