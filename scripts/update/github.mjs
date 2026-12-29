import {spawnSync} from 'node:child_process';
import {basename,isAbsolute,join} from 'node:path';
import {readFileSync,existsSync} from 'node:fs';
import {sha256} from '../setup/files.mjs';

export const repository='Silverdragon003/dragonbot';
export const sourceBranch='feature/exe-launcher';
const api='https://api.github.com/repos/'+repository;
const hosts=new Set(['api.github.com','codeload.github.com','release-assets.githubusercontent.com',
  'objects.githubusercontent.com','github-releases.githubusercontent.com']);
const maxZip=192*1024*1024,metaLimit=2*1024*1024;
const digest=/^[a-f0-9]{64}$/;
const version=/^(0|[1-9]\d{0,6})\.(0|[1-9]\d{0,6})\.(0|[1-9]\d{0,6})$/;
const missing='无法访问 DragonBot 仓库。请检查网络和 GitHub 读取权限，私有仓库请先登录 GitHub CLI 或 Git Credential Manager。';

export function gitProgram(root){
  const pin=join(root,'local','git-path.txt');
  if(process.platform==='win32'&&existsSync(pin)){
    const exe=readFileSync(pin,'utf8').replace(/^\uFEFF/,'').trim();
    if(isAbsolute(exe)&&basename(exe).toLowerCase()==='git.exe'&&existsSync(exe))return exe;
  }
  return 'git';
}
export function childEnv(){
  const allowed=/^(?:PATH|SystemRoot|ComSpec|windir|SystemDrive|PATHEXT|TEMP|TMP|LOCALAPPDATA|APPDATA|USERPROFILE|HOMEDRIVE|HOMEPATH|HOME|ProgramFiles(?:\(x86\))?|ProgramData|PROCESSOR_ARCHITECTURE|NUMBER_OF_PROCESSORS|OS|LANG|HTTPS?_PROXY|NO_PROXY|SSH_AUTH_SOCK|GH_CONFIG_DIR)$/i;
  return {...Object.fromEntries(Object.entries(process.env).filter(([name])=>allowed.test(name))),
    GIT_TERMINAL_PROMPT:'0',GCM_INTERACTIVE:'Never',GH_PROMPT_DISABLED:'1'};
}
// Reuse a login only for github.com. Never put a credential in a URL,
// command line, progress message, downloaded file or redirect.
function login(root){
  const token=process.env.GH_TOKEN||process.env.GITHUB_TOKEN;
  if(token)return token;
  const opts={encoding:'utf8',env:childEnv(),timeout:12000,windowsHide:true,stdio:'pipe'};
  const gh=spawnSync('gh',['auth','token','--hostname','github.com'],opts);
  if(gh.status===0&&gh.stdout.trim())return gh.stdout.trim();
  const git=spawnSync(gitProgram(root),['-c','credential.interactive=false','credential','fill'],
    {...opts,input:'protocol=https\nhost=github.com\npath='+repository+'.git\n\n'});
  return git.status===0?git.stdout.split(/\r?\n/).find(v=>v.startsWith('password='))?.slice(9):null;
}
async function readBody(response,limit){
  if(Number(response.headers.get('content-length'))>limit){
    await response.body?.cancel();
    throw Error('GitHub 返回的文件过大。');
  }
  const chunks=[];
  let length=0;
  for await(const block of response.body){
    length+=block.length;
    if(length>limit)throw Error('GitHub 返回的文件过大。');
    chunks.push(block);
  }
  return Buffer.concat(chunks,length);
}
export function github(root,{request=fetch,credential=()=>login(root)}={}){
  let attempted=false,token;
  async function get(path,binary=false,limit=metaLimit){
    let url=new URL(api+path);
    for(let tries=0;tries<5;tries++){
      if(!hosts.has(url.hostname)||url.protocol!=='https:'||url.port||url.username||url.password)
        throw Error('下载地址不属于 GitHub，已停止。');
      const include=url.href===api+path;
      // The source archive API negotiates JSON metadata and then redirects.
      // Only release asset downloads accept octet-stream on the API host.
      const media=include&&!path.startsWith('/releases/assets/')?'application/vnd.github+json':'application/octet-stream';
      const headers={Accept:media,'User-Agent':'DragonBot-updater'};
      if(include&&token)headers.Authorization='Bearer '+token;
      let response;
      try{
        response=await request(url,{redirect:'manual',headers,signal:AbortSignal.timeout(binary?180000:20000)});
      }catch{throw Error('无法连接 GitHub，请检查网络后再试。');}
      if(response.status===200){
        const bytes=await readBody(response,limit);
        if(binary)return bytes;
        try{return JSON.parse(bytes);}catch{throw Error('GitHub 返回的版本信息无效。');}
      }
      await response.body?.cancel();
      if([301,302,303,307,308].includes(response.status)){
        const next=response.headers.get('location');
        if(!next)throw Error('GitHub 下载地址为空。');
        try{url=new URL(next,url);}catch{throw Error('GitHub 下载地址无效。');}
        continue;
      }
      if(include&&!attempted&&[401,403,404,429].includes(response.status)){
        attempted=true;
        token=credential();
        if(token)continue;
      }
      if(response.status===429||response.headers.get('x-ratelimit-remaining')==='0')throw Error('已达到 GitHub 请求限制，请稍后再试。');
      if([401,403,404].includes(response.status))throw Error(missing);
      throw Error('GitHub 请求失败，HTTP '+response.status+'。');
    }
    throw Error('GitHub 下载重定向次数过多。');
  }
  return {
    async head(){
      const value=await get('/git/ref/heads/'+sourceBranch);
      if(value.object?.type!=='commit'||!/^[a-f0-9]{40}$/.test(value.object.sha))throw Error('无法识别 '+sourceBranch+' 提交。');
      return value.object.sha;
    },
    source(sha){
      if(!/^[a-f0-9]{40}$/.test(sha))throw Error('无效的提交编号。');
      return get('/zipball/'+sha,true,maxZip);
    },
    async release(){
      const value=await get('/releases/latest');
      const name=value.tag_name?.slice(1);
      if(value.draft||value.prerelease||!version.test(name)||value.tag_name!=='v'+name||!Array.isArray(value.assets))
        throw Error('无法识别正式版本。');
      const file='DragonBot-'+name+'-Windows-x64.zip';
      const asset=n=>value.assets.find(a=>a.name===n&&a.state==='uploaded'&&Number.isSafeInteger(a.id)&&a.id>0);
      const zip=asset(file),sums=asset('SHA256SUMS.txt');
      if(!zip||!Number.isSafeInteger(zip.size)||zip.size<1||zip.size>maxZip)throw Error('此版本缺少可用的 Windows x64 压缩包。');
      const download=(a,limit)=>get('/releases/assets/'+a.id,true,limit);
      return {version:name,file,async bytes(){
        const expected=zip.digest?.match(/^sha256:([a-f0-9]{64})$/)?.[1];
        let checksum;
        if(sums){
          const rows=(await download(sums,65536)).toString('utf8').trim().split(/\r?\n/);
          checksum=rows.map(row=>row.trim().split(/\s+\*?/)).find(([,n])=>n===file)?.[0];
          if(!digest.test(checksum)||expected&&expected!==checksum)throw Error('Release 校验记录不一致。');
        }
        if(!expected&&!checksum)throw Error('此版本没有提供 SHA-256 校验值。');
        const bytes=await download(zip,zip.size);
        if(bytes.length!==zip.size||sha256(bytes)!==(expected||checksum))throw Error('下载不完整或校验失败，原目录未改动。');
        return bytes;
      }};
    }
  };
}
export function newer(current,next){
  if(!version.test(current)||!version.test(next))throw Error('无法识别版本号。');
  const have=current.split('.').map(Number),available=next.split('.').map(Number);
  for(let i=0;i<3;i++)if(have[i]!==available[i])return available[i]>have[i];
  return false;
}
