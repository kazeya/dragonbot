import {spawnSync} from 'node:child_process';
import {createHash,randomUUID} from 'node:crypto';
import {copyFileSync,createReadStream,existsSync,lstatSync,mkdirSync,readFileSync,renameSync,unlinkSync,writeFileSync} from 'node:fs';
import {basename,dirname,isAbsolute,join,relative,resolve,sep} from 'node:path';
import {projectRoot} from '../../src/paths.mjs';
import {depot,downloadOrder,offlineHint,preferWorking,sourceMode} from './sources.mjs';

// Launch directly, never via cmd.exe. In particular a pasted directory is data.
export function run(file,args,{cwd=projectRoot,env=process.env,quiet=false,label=basename(file),timeout}={}){
  const clean={};
  for(const [name,value] of Object.entries(env)){
    if(/^(?:ASTRA_(?!QQ_LOCAL$)|OPENAI_|QQ_|BILI|CLOUDFLARE_|TUNNEL_|HF_TOKEN|NODE_OPTIONS|NODE_PATH|PYTHONPATH|PYTHONHOME)|(?:API_KEY|SECRET|PASSWORD|ACCESS_TOKEN)$/i.test(name))continue;
    if(!/^(?:GH_TOKEN|GITHUB_TOKEN)$/i.test(name))clean[name]=value;
  }
  const result=spawnSync(file,args,{cwd,env:clean,windowsHide:true,timeout,stdio:quiet?'pipe':'inherit',encoding:'utf8'});
  if(result.error||result.status!==0){
    if(quiet&&result.stderr)console.error(result.stderr.trimEnd());
    const error=Error(label+'未完成（'+(result.error?.code??result.status??'已中止')+'）');
    error.exitCode=result.status;
    error.code=result.error?.code;
    throw error;
  }
  return result.stdout?.trim();
}

export const sha256=bytes=>createHash('sha256').update(bytes).digest('hex');
export function regular(file){
  try{const s=lstatSync(file);return s.isFile()&&s.nlink===1&&s.size>0;}catch{return false;}
}
export function ensureDir(dir){
  if(!existsSync(dir)){
    if(dirname(dir)!==dir)ensureDir(dirname(dir));
    mkdirSync(dir,{recursive:true});
  }
  if(!lstatSync(dir).isDirectory())throw Error('目录不可用或是链接，未写入 '+dir);
}
export function contained(root,name){
  const file=resolve(root,name),rel=relative(root,file);
  if(!rel||isAbsolute(rel)||rel==='..'||rel.startsWith('..'+sep)||
     name.includes('\\')||name.includes(':')||name.split('/').some(p=>!p||p==='.'||p==='..'))throw Error('文件路径无效');
  return file;
}
export function save(file,data,{replace=false}={}){
  const bytes=Buffer.from(data);
  ensureDir(dirname(file));
  if(existsSync(file)){
    // Python packages may contain deliberately empty __init__.py files.
    const stat=lstatSync(file);
    if(!stat.isFile()||stat.nlink!==1)throw Error('已有文件异常，未覆盖 '+file);
    if(readFileSync(file).equals(bytes))return false;
    if(!replace)throw Error('已有文件内容不同，请先检查并移走 '+file);
  }
  const tmp=file+'.'+randomUUID()+'.tmp';
  writeFileSync(tmp,bytes,{flag:'wx'});
  try{renameSync(tmp,file);}finally{if(existsSync(tmp))unlinkSync(tmp);}
  return true;
}
export async function matches(path,hash,size){
  if(!regular(path)||(size!==undefined&&lstatSync(path).size!==size))return false;
  const h=createHash('sha256');
  for await(const block of createReadStream(path))h.update(block);
  return h.digest('hex')===hash;
}
function fetchPart(url,part,size){
  const curl=join(process.env.SystemRoot,'System32','curl.exe');
  if(!existsSync(curl))throw Error('找不到 Windows 自带的 curl.exe，请更新 Windows。');
  const args=['-q','-fLS','--proto','=https','--proto-redir','=https','--connect-timeout','10',
    '--speed-limit','2048','--speed-time','30','--max-time','7200','--retry','1',
    ...(size?['--max-filesize',String(size)]:[]),
    ...(process.stdout.isTTY?['-#']:['-s']),'-C','-','-o',part,url];
  run(curl,args,{label:'下载 '+basename(part,'.part')});
}

// Never stream into a live file. Keep an interrupted transfer, discard a
// complete but invalid transfer, and refuse to replace unrelated local assets.
export async function download({url,file,hash,size},transfer=fetchPart,order=downloadOrder){
  if(!url.startsWith('https://')||!/^[a-f0-9]{64}$/.test(hash))throw Error('下载清单无效');
  ensureDir(dirname(file));
  if(existsSync(file)){
    if(await matches(file,hash,size))return file;
    throw Error('已有文件校验失败，未覆盖。请移走后重试 '+file);
  }
  const part=file+'.part';
  if(existsSync(part)){
    const s=lstatSync(part);
    if(!s.isFile()||s.nlink!==1)throw Error('临时下载路径异常 '+part);
    if(await matches(part,hash,size)){renameSync(part,file);return file;}
    if(!size||s.size>=size)unlinkSync(part);
  }
  // An explicit local source (--asr-from etc.) is never sent to the network.
  const custom=transfer!==fetchPart&&order===downloadOrder;
  const offline=!custom&&sourceMode()==='offline';
  const sources=offline||custom?[url]:await order(url);
  if(offline){
    const cached=join(depot,'files',hash);
    if(!regular(cached))throw Error(basename(file)+' · '+offlineHint);
    transfer=()=>copyFileSync(cached,part);
  }
  const name=basename(file);
  console.log('  '+(offline||custom?'读取 ':'下载 ')+name+(size?' · '+(size/1e6).toFixed(1)+' MB':'')+
    (offline||custom||!sources.length?'':' · '+new URL(sources[0]).host));
  let failure;
  for(const [index,address] of sources.entries()){
    if(index)console.log('  '+name+' · 换用 '+new URL(address).host);
    // A second host might not support ranges. If a partial prefix was
    // corrupt, retry that host from zero before giving up on it.
    const resume=!offline&&!custom&&regular(part);
    for(let attempt=0;attempt<2;attempt++){
      try{
        await transfer(address,part,size);
        if(!await matches(part,hash,size)){
          if(regular(part))unlinkSync(part);
          failure=Error(name+' 下载校验失败，已丢弃。'+(offline?offlineHint:''));
          if(resume&&!attempt)continue;
          break;
        }
      }catch(error){
        failure=error;
        // Preserve valid prefixes across HTTP errors like 403 or 503.
        // Only reset a rejected range, or an oversized transfer.
        const badRange=resume&&[33,36].includes(error.exitCode);
        if(regular(part)&&(badRange||error.exitCode===63||size&&lstatSync(part).size>=size)){
          unlinkSync(part);
          if(resume&&!attempt)continue;
        }
        break;
      }
      renameSync(part,file);
      if(!offline&&!custom)preferWorking(url,address);
      return file;
    }
  }
  throw failure??Error(offlineHint);
}

// Extract only explicitly selected files from a verified archive.
export async function unpack(zip,pick){
  const {unzipSync}=await import('fflate');
  const content=unzipSync(readFileSync(zip),{filter:item=>!item.name.endsWith('/')&&!!pick(item.name)});
  if(!Object.keys(content).length)throw Error('安装包没有预期文件 '+basename(zip));
  for(const [source,bytes] of Object.entries(content))save(pick(source),bytes);
}
