import {spawnSync} from 'node:child_process';
import {childEnv,gitProgram,sourceBranch} from './github.mjs';
import {buildInput} from '../build-launcher.mjs';

const origin=/^(?:https:\/\/github\.com\/|git@github\.com:|ssh:\/\/git@github\.com\/)Silverdragon003\/dragonbot(?:\.git)?\/?$/i;
const valid=/^[0-9a-f]{40}$/;
const dirty='检测到本机未提交的改动。请先自行提交或另存改动，更新脚本不会清理工作区。';
export function commands(root){
  const exe=gitProgram(root);
  return (args,binary=false)=>{
    const result=spawnSync(exe,args,{cwd:root,windowsHide:true,timeout:120000,
      encoding:binary?'buffer':'utf8',env:childEnv(),stdio:'pipe',maxBuffer:8*1024*1024});
    if(result.error?.code==='ENOENT')throw Error('未找到 Git，请安装 Git for Windows 后重试。');
    // Do not echo Git stderr. It can contain credential-bearing remote URLs.
    if(result.status!==0)throw Error('Git '+args[0]+' 未完成，请检查仓库权限、网络和当前分支。');
    return binary?result.stdout:result.stdout.trimEnd();
  };
}
export function gitUpdate(run){
  const read=(...args)=>run(args);
  function verify(){
    if(read('rev-parse','--show-prefix')!=='')throw Error('请从仓库根目录运行。');
    if(!origin.test(read('remote','get-url','origin')))throw Error('origin 没有指向官方 DragonBot 仓库，未更改远端。');
    if(read('branch','--show-current')!==sourceBranch)throw Error('当前不在 '+sourceBranch+' 分支，未切换分支。');
  }
  verify();
  const before=read('rev-parse','--verify','HEAD');
  const ref='refs/heads/'+sourceBranch;
  const latest=read('ls-remote','--exit-code','origin',ref).split(/\s/)[0];
  if(!valid.test(latest)||!valid.test(before))throw Error('无法读取 Git 提交。');
  const unchanged=()=>{
    verify();
    if(read('rev-parse','--verify','HEAD')!==before||read('status','--porcelain=v1','--untracked-files=normal'))throw Error(dirty);
  };
  return {before,latest,async apply(install){
    if(before===latest)return;
    unchanged();
    read('fetch','--no-tags','--no-recurse-submodules','origin',ref);
    if(read('rev-parse','--verify','FETCH_HEAD')!==latest)throw Error('检查期间 '+sourceBranch+' 已更新，请重新检查。');
    try{read('merge-base','--is-ancestor',before,latest);}
    catch{throw Error('本机有独立提交或历史已分叉，无法快进。请自行合并，未重置本地提交。');}
    const changes=read('diff','--name-only','-z',before,latest,'--').split('\0');
    if(changes.some(n=>/^(?:local|node_modules|recordings|data|\.env)(?:\/|$)/i.test(n)))
      throw Error('远端提交包含本机数据目录，已停止。');
    const locks=new Map();
    if(changes.some(buildInput)||changes.includes('scripts/build-launcher.mjs')){
      // Compile a coherent tree including newly added and renamed partial classes.
      const tree=read('ls-tree','-r','-z','--name-only',latest,'--','desktop','assets/astra.ico');
      for(const name of tree.split('\0').filter(buildInput))locks.set(name,run(['show',latest+':'+name],true));
      if(!locks.has('desktop/Launcher.cs'))throw Error('桌面源码不完整，未更改文件。');
    }
    for(const dir of ['','src/memory/engine/']){
      if(!changes.includes(dir+'package-lock.json'))continue;
      for(const file of ['package-lock.json','package.json']){
        const name=dir+file;
        locks.set(name,Buffer.from(read('show',latest+':'+name)+'\n'));
      }
    }
    await install(locks,()=>{
      unchanged();
      read('merge','--ff-only','--no-overwrite-ignore','--no-edit',latest);
    });
  }};
}
