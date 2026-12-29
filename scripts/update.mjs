import {existsSync,lstatSync,mkdirSync,readFileSync,writeFileSync} from 'node:fs';
import {delimiter,dirname,join,resolve} from 'node:path';
import {fileURLToPath} from 'node:url';
import {createInterface} from 'node:readline/promises';
import {stdin,stdout} from 'node:process';
import {installDeps,npmRunner} from './setup/npm.mjs';
import {github,newer,repository,sourceBranch} from './update/github.mjs';
import {launcher,prepareLauncher,source,icon} from './build-launcher.mjs';
import {withUpdateLock} from './update/lock.mjs';
import {commands,gitUpdate} from './update/git.mjs';
import {applyArchive,installation,planArchive,workspace} from './update/archive.mjs';

const here=fileURLToPath(import.meta.url);
const yes=async message=>{
  const rl=createInterface({input:stdin,output:stdout});
  try{return /^y(es)?$/i.test((await rl.question(message+' 输入 Y 确认，回车取消  ')).trim());}
  finally{rl.close();}
};
function readDependencies(bytes){
  const packages=JSON.parse(bytes).packages;
  if(!packages||!packages[''])throw Error('依赖锁文件格式不正确。');
  // A version-only change in the root package does not require reinstalling npm packages.
  delete packages[''].version;
  return JSON.stringify(packages);
}

// Download and validate source dependencies before touching the application.
// Do not install the optional vector engine if the user hasn't selected it.
export function stageDependencies(root,files,work,{desktopSHA256}={}){
  const deps=[];
  // Stage the native entry with the dependencies. A failed build cannot
  // touch the live tree, and a failed update rolls the old EXE back too.
  if(files.has(source)){
    if(!files.has(icon))throw Error('缺少启动图标，未更改文件。');
    const next=prepareLauncher(root,files,{verify:true,desktopSHA256});
    if(next){
      const incoming=join(work.stage,launcher);
      writeFileSync(incoming,next.bytes,{flag:'wx'});
      deps.push({name:launcher,path:next.path,actual:next.actual,incoming,backup:join(work.stage,'old-launcher')});
    }
  }
  for(const dir of ['','src/memory/engine/']){
    const name=dir+'package-lock.json',lock=files.get(name);
    if(!lock)continue;
    const path=join(root,dir,'node_modules');
    if(dir&&!existsSync(path))continue;
    for(const parent of [dir?'src':'',dir?'src/memory':'',dir?'src/memory/engine':'',dir+'node_modules']){
      if(!parent)continue;
      const st=lstatSync(join(root,parent),{throwIfNoEntry:false});
      if(st&&!st.isDirectory())throw Error('依赖目录异常，未更改文件。');
    }
    const localLock=join(root,name);
    if(existsSync(path)&&existsSync(localLock)&&readDependencies(lock)===readDependencies(readFileSync(localLock)))continue;
    const temp=join(work.stage,'npm',dir?'memory':'main');
    mkdirSync(temp,{recursive:true});
    for(const f of ['package.json','package-lock.json'])writeFileSync(join(temp,f),files.get(dir+f),{flag:'wx'});
    console.log('正在准备新的 '+(dir?'向量检索':'应用')+' 依赖…');
    installDeps(temp,npmRunner(join(root,'local')),join(work.stage,'npm-cache'));
    deps.push({path,incoming:join(temp,'node_modules'),backup:join(work.stage,dir?'old-engine':'old-modules')});
  }
  return deps;
}

export async function update(root,{check=false,approve=yes,log=console.log,client,git,prepare=stageDependencies}={}){
  root=resolve(root);
  const portable=existsSync(join(root,'app','release.json'));
  const checkout=existsSync(join(root,'.git'));
  if(portable&&checkout)throw Error('同时存在两种目录结构，请在解压后的 DragonBot 根目录运行。');
  log('正在检查 GitHub · '+repository+(portable?'':' · '+sourceBranch));
  function apply(plan,finish){
    const work=workspace(root);
    try{
      const deps=portable?[]:prepare(root,plan.files,work);
      applyArchive(root,plan,work,{deps,finish});
    }finally{work.close();}
  }
  if(checkout){
    const change=gitUpdate(git??commands(root));
    if(change.before===change.latest){log('当前已是最新提交 '+change.before.slice(0,8)+'。');return 'current';}
    log(sourceBranch+'  '+change.before.slice(0,8)+' → '+change.latest.slice(0,8));
    if(check)return 'available';
    if(!await approve('仅快进 '+sourceBranch+'，保留本地配置。'))return 'cancelled';
    await change.apply((files,finish)=>apply({changes:[],files},finish));
  }else{
    client??=github(root);
    const current=installation(root,portable);
    let plan;
    if(portable){
      const release=await client.release();
      if(!newer(current.version,release.version)){
        log('当前 v'+current.version+' 已是最新正式版或更新，无需更新。');
        return 'current';
      }
      log('Windows x64  v'+current.version+' → v'+release.version);
      if(check)return 'available';
      if(!await approve('下载并校验 '+release.file+'，保留 app/local 和个人数据。'))return 'cancelled';
      log('正在下载并校验 Windows 压缩包…');
      plan=planArchive(root,current,await release.bytes(),release.version);
    }else{
      const revision=await client.head();
      log('正在对比 GitHub 源码 '+revision.slice(0,8)+'…');
      plan=planArchive(root,current,await client.source(revision),revision);
      if(!plan.changes.length){log('源码已是最新。');return 'current';}
      log('有 '+(plan.changes.length-1)+' 个程序文件需要更新。');
      if(check)return 'available';
      if(!await approve(current.first?'首次更新将备份待替换的源码文件，再同步 '+sourceBranch+'。':'同步 '+sourceBranch+'，保留 local 和个人数据。'))return 'cancelled';
    }
    apply(plan);
  }
  log('更新完成。请双击「DragonBot.exe」打开面板。');
  return 'updated';
}
if(process.argv[1]&&resolve(process.argv[1])===here){
  try{
    const option=process.argv[2]||'';
    if(process.argv.length>3||!['','--yes','--check'].includes(option))throw Error('可选参数为 --check 或 --yes。');
    process.env.PATH=dirname(process.execPath)+delimiter+(process.env.PATH??'');
    const app=dirname(dirname(here));
    const root=existsSync(join(app,'release.json'))?dirname(app):app;
    const run=()=>update(root,{check:option==='--check',approve:option==='--yes'?async()=>true:yes});
    const result=option==='--check'?await run():await withUpdateLock(run,{interactive:!option});
    if(result==='cancelled')console.log('已取消，原文件未改动。');
  }catch(error){
    console.error('未能完成更新。'+(error.message||'请检查网络和本机文件。'));
    process.exitCode=1;
  }
}
