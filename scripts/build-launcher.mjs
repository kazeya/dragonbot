// Build with the .NET Framework already used by Windows PowerShell 5.1.
// No npm packages, SDK download, user-supplied compiler flags or shell needed.
import {existsSync,lstatSync,mkdirSync,mkdtempSync,readFileSync,rmSync,writeFileSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {dirname,join,resolve} from 'node:path';
import {fileURLToPath} from 'node:url';
import {projectRoot} from '../src/paths.mjs';
import {run,save,sha256} from './setup/files.mjs';

export const launcher='DragonBot.exe',source='desktop/Launcher.cs',icon='assets/astra.ico';
const marker='DragonBot-Launcher-';
const fingerprint=(cs,ico)=>marker+sha256(Buffer.from(sha256(cs)+'-'+sha256(ico)));

// Check the x64 GUI subsystem and the build metadata. This identifies our
// output for repairs, it is not a substitute for an Authenticode signature.
export function isLauncher(bytes){
  if(!bytes||bytes.length<128||bytes.toString('ascii',0,2)!=='MZ')return false;
  const pe=bytes.readUInt32LE(0x3c);
  return pe+96<=bytes.length&&bytes.readUInt32LE(pe)===0x4550&&
    bytes.readUInt16LE(pe+4)===0x8664&&bytes.readUInt16LE(pe+24)===0x20b&&
    bytes.readUInt16LE(pe+24+68)===2&&bytes.includes(marker);
}

function temporary(build){
  const parent=resolve(tmpdir()),dir=mkdtempSync(join(parent,'DragonBot-build-'));
  try{return build(dir);}
  finally{
    if(dirname(dir)===parent&&lstatSync(dir).isDirectory())rmSync(dir,{recursive:true,force:true,maxRetries:3});
  }
}

export function buildLauncher(cs,ico){
  if(process.platform!=='win32'||process.arch!=='x64')throw Error('构建 DragonBot.exe 需要 Windows x64。');
  const win=process.env.SystemRoot;
  const csc=join(win,'Microsoft.NET/Framework64/v4.0.30319/csc.exe');
  const automation=join(win,'Microsoft.NET/assembly/GAC_MSIL/System.Management.Automation',
    'v4.0_3.0.0.0__31bf3856ad364e35/System.Management.Automation.dll');
  if(!existsSync(csc)||!existsSync(automation))
    throw Error('请检查 Windows 的 .NET Framework 4.x 和 Windows PowerShell 5.1 组件。');
  return temporary(dir=>{
    writeFileSync(join(dir,'Launcher.cs'),cs,{flag:'wx'});
    writeFileSync(join(dir,'astra.ico'),ico,{flag:'wx'});
    const id=fingerprint(cs,ico);
    writeFileSync(join(dir,'Build.cs'),'[assembly:System.Reflection.AssemblyMetadata("LauncherSource","'+id+'")]\n',{flag:'wx'});
    run(csc,['/nologo','/noconfig','/platform:x64','/target:winexe','/optimize+','/codepage:65001',
      '/reference:'+automation,'/reference:System.dll','/reference:System.Core.dll','/reference:System.Windows.Forms.dll',
      '/win32icon:astra.ico','/out:'+launcher,'Launcher.cs','Build.cs'],
      {cwd:dir,quiet:true,label:'编译 DragonBot.exe'});
    const bytes=readFileSync(join(dir,launcher));
    if(!isLauncher(bytes)||!bytes.includes(id))throw Error('编译结果不是预期的 DragonBot x64 启动程序。');
    return bytes;
  });
}

function readLauncher(root){
  const path=join(root,launcher);
  const stat=lstatSync(path,{throwIfNoEntry:false});
  if(stat&&(!stat.isFile()||stat.nlink!==1||stat.size>2*1024*1024))
    throw Error('启动程序路径异常，未更改 '+path);
  const old=stat?readFileSync(path):null;
  if(old&&!isLauncher(old))throw Error('同名文件不是本项目的启动程序，请先另存 '+path);
  return old;
}

export function checkLauncher(root){
  if(!readLauncher(root))throw Error('未找到 DragonBot.exe。');
  run(join(root,launcher),['--check'],{cwd:root,quiet:true,timeout:30000,label:'DragonBot.exe 启动自检'});
}

export function releaseLauncher(files,expected){
  const cs=files.get(source),ico=files.get(icon);
  // Only an explicit SHA-256 pin can select a previously tested build.
  // Unpinned packaging always compiles from the audited source and icon.
  let bytes;
  if(expected!==undefined){
    bytes=readLauncher(projectRoot);
    if(!/^[0-9a-f]{64}$/i.test(expected)||!bytes||sha256(bytes)!==expected.toLowerCase()||
       !bytes.includes(fingerprint(cs,ico)))throw Error('指定的启动程序与校验值或当前源码不匹配。');
  }else bytes=buildLauncher(cs,ico);
  return temporary(dir=>{
    mkdirSync(join(dir,'desktop'));
    for(const name of ['desktop/panel.ps1','desktop/panel.xaml'])writeFileSync(join(dir,name),files.get(name),{flag:'wx'});
    writeFileSync(join(dir,launcher),bytes,{flag:'wx'});
    checkLauncher(dir);
    return bytes;
  });
}

export function prepareLauncher(root,cs,ico,{repair=false}={}){
  const path=join(root,launcher),old=readLauncher(root);
  if(!repair&&old?.includes(fingerprint(cs,ico)))return null;
  return {path,actual:old?sha256(old):undefined,bytes:buildLauncher(cs,ico)};
}

export function installLauncher(root=projectRoot,options){
  const result=prepareLauncher(root,readFileSync(join(root,source)),readFileSync(join(root,icon)),options);
  return result?save(result.path,result.bytes,{replace:true}):false;
}

if(process.argv[1]&&resolve(process.argv[1])===fileURLToPath(import.meta.url)){
  try{
    const option=process.argv[2]??'';
    if(!['','--if-missing','--stdout'].includes(option)||process.argv.length>3)throw Error('无效的构建参数。');
    if(option==='--stdout'){
      process.stdout.write(buildLauncher(readFileSync(join(projectRoot,source)),readFileSync(join(projectRoot,icon))));
    }else if(installLauncher(projectRoot,{repair:!option}))console.log('已生成 DragonBot.exe。');
  }catch(error){
    console.error(error.message);
    process.exitCode=1;
  }
}
