import {closeSync,existsSync,lstatSync,mkdirSync,openSync,readFileSync} from 'node:fs';
import {createServer} from 'node:net';
import {join,resolve} from 'node:path';
import {createInterface} from 'node:readline/promises';
import {sha256} from '../setup/files.mjs';

const busy='DragonBot 仍在运行。请在托盘菜单选择「停止并退出」，或等待另一个更新完成。';

// The desktop holds desktop.lock with FileShare.None for its lifetime. A second
// updater is excluded by a local, process-owned pipe. Neither lock can go stale
// after a crash. Never interrupt a call or signal a process to stop.
export async function updateLease(folder){
  if(!folder)throw Error('无法确定当前 Windows 账户的数据目录。');
  folder=resolve(folder);
  const id=sha256(Buffer.from(folder.toUpperCase())).slice(0,32);
  const lock=join(folder,'desktop.lock');
  mkdirSync(folder,{recursive:true});
  const st=lstatSync(lock,{throwIfNoEntry:false});
  if(!lstatSync(folder).isDirectory()||st&&(!st.isFile()||st.nlink!==1))throw Error('更新锁文件异常。');
  const pipe=createServer(socket=>socket.destroy());
  const address=process.platform==='win32'?'\\\\.\\pipe\\DragonBot-update-'+id:join(folder,'update.sock');
  let fd;
  const release=()=>{
    if(fd!==undefined){closeSync(fd);fd=undefined;}
    if(pipe.listening)pipe.close();
  };
  try{
    await new Promise((ok,fail)=>pipe.once('error',fail).listen(address,ok));
    fd=openSync(lock,'a+');
    // Older desktop versions do not have the file lease. Respect a live
    // instance recorded in their status file. Signal zero only tests existence.
    const status=join(folder,'status.json');
    if(existsSync(status)){
      let last;
      try{last=JSON.parse(readFileSync(status,'utf8').replace(/^\uFEFF/,''));}catch{}
      if(last?.phase!=='stopped'&&Number.isSafeInteger(last?.pid)&&last.pid>0){
        try{process.kill(last.pid,0);throw Error(busy);}
        catch(error){if(error.code!=='ESRCH')throw error;}
      }
    }
    return release;
  }catch(error){
    release();
    if(['EACCES','EBUSY','EADDRINUSE','EPERM'].includes(error.code))throw Error(busy);
    throw error;
  }
}

export async function withUpdateLock(run,{interactive=false,folder=process.env.LOCALAPPDATA&&join(process.env.LOCALAPPDATA,'AstraQQ')}={}){
  let release;
  while(!release){
    try{release=await updateLease(folder);}
    catch(error){
      if(!interactive||error.message!==busy)throw error;
      const rl=createInterface({input:process.stdin,output:process.stdout});
      try{if(/^n/i.test(await rl.question(busy+'\n按回车重新检查，输入 N 取消  ')))return 'cancelled';}
      finally{rl.close();}
    }
  }
  try{return await run();}finally{release();}
}
