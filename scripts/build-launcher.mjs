// Windows x64 desktop. Uses only the system .NET Framework compiler and WPF.
// No NuGet restore, evaluation of shell commands or preinstalled SDK.
import {spawnSync} from 'node:child_process';
import {existsSync,lstatSync,mkdirSync,mkdtempSync,readFileSync,readdirSync,rmSync,writeFileSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {basename,dirname,join,resolve} from 'node:path';
import {fileURLToPath} from 'node:url';
import {projectRoot} from '../src/paths.mjs';
import {run,save,sha256} from './setup/files.mjs';

export const launcher='DragonBot.exe',source='desktop/Launcher.cs',icon='assets/astra.ico',markup='desktop/panel.xaml';
export const desktopCode=name=>/^desktop\/[A-Z][A-Za-z0-9]*\.cs$/.test(name);
export const buildInput=name=>desktopCode(name)||name===icon||name===markup;
const marker='DragonBot-Launcher-';
const types=new Set(('Border Grid RowDefinition Viewbox Image StackPanel Button TextBlock Ellipse RadioButton '+
  'ScrollViewer CheckBox DockPanel TextBox ListBox ComboBox PasswordBox UniformGrid Path Slider').split(' '));

// The shipped XAML owns the UI. Generate typed fields so renames and incorrect
// member access are compilation errors. --check verifies the actual namescope.
export function bindings(xml){
  const fields=[],assign=[],seen=new Set();
  // Both Name and x:Name inside templates have independent namescopes.
  let depth=0;
  const scope=xml.replace(/<!--[\s\S]*?-->/g,'');
  for(const [tag,close,type] of scope.matchAll(/<(\/?)([\w.:]+)(?:[^"'<>]|"[^"]*"|'[^']*')*>/g)){
    if(['ControlTemplate','DataTemplate','ItemsPanelTemplate'].includes(type)){
      if(!tag.endsWith('/>'))depth+=close?-1:1;
      continue;
    }
    if(depth||close)continue;
    const name=tag.match(/\s(?:x:)?Name="([A-Za-z_]\w*)"/)?.[1];
    if(!name)continue;
    if(!types.has(type)||seen.has(name))throw Error('控件类型或名称不匹配 '+type+' '+name);
    fields.push('    '+type+' ui'+name+';');
    assign.push('        ui'+name+' = Control<'+type+'>("'+name+'");');
    seen.add(name);
  }
  if(!seen.has('CanvasRoot'))throw Error('找不到主面板。');
  return ['using System.Windows.Controls;','using System.Windows.Controls.Primitives;','using System.Windows.Shapes;',
    'namespace DragonBot { internal sealed partial class Panel {',...fields,
    '    void BindControls() {',...assign,'    }','} }'].join('\n');
}

export function desktopInputs(root=projectRoot){
  const names=readdirSync(join(root,'desktop')).map(n=>'desktop/'+n).filter(desktopCode);
  return new Map([...names,markup,icon].map(name=>{
    const path=join(root,name);
    if(!lstatSync(path).isFile())throw Error('桌面源文件异常 '+name);
    return [name,readFileSync(path)];
  }));
}

function describe(files){
  const names=[...files.keys()].filter(desktopCode).sort();
  if(!files.has(source)||!files.has(icon)||!files.has(markup))throw Error('桌面源码或资源不完整。');
  // Git objects contain LF, while Windows checks out XAML with CRLF.
  // Both parse as the same XML. A fast-forward must not make a fresh EXE stale.
  const xml=files.get(markup).toString('utf8').replace(/\r\n/g,'\n');
  const generated=bindings(xml);
  const input=[...names,icon,markup].map(name=>[name,sha256(name===markup?Buffer.from(xml):files.get(name))]);
  const id=marker+sha256(Buffer.from(JSON.stringify([input,generated])));
  const stamp='[assembly:System.Reflection.AssemblyMetadata("LauncherSource","'+id+'")]\n';
  return {names,generated,id,stamp};
}

// MSBuild and the SDK-free installer must use identical control names and stamp.
function writeBindings(){
  const {generated,stamp}=describe(desktopInputs());
  const dir=join(projectRoot,'desktop','obj');
  save(join(dir,'Bindings.g.cs'),generated,{replace:true});
  save(join(dir,'Build.g.cs'),stamp,{replace:true});
}

// The embedded stamp tracks build inputs, not an Authenticode signature.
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

export function buildLauncher(files,{tests}={}){
  if(process.platform!=='win32'||process.arch!=='x64')throw Error('构建 DragonBot.exe 需要 Windows x64。');
  const framework=join(process.env.SystemRoot,'Microsoft.NET/Framework64/v4.0.30319');
  const csc=join(framework,'csc.exe');
  if(!existsSync(csc)||!existsSync(join(framework,'WPF','PresentationFramework.dll')))
    throw Error('请检查 Windows 的 .NET Framework 4.8 和 WPF 组件。');
  const {names,generated,id,stamp}=describe(files);
  return temporary(dir=>{
    function write(name,bytes){writeFileSync(join(dir,name),bytes,{flag:'wx'});}
    for(const name of names)write(basename(name),files.get(name));
    write('astra.ico',files.get(icon));
    write('Bindings.g.cs',generated);
    write('Build.g.cs',stamp);
    if(tests)write('Tests.g.cs',tests);
    const refs=['System','System.Core','System.Drawing','System.Security','System.Web.Extensions','System.Xml',
      'System.Windows.Forms','System.Xaml','Microsoft.CSharp',
      ...['WindowsBase','PresentationCore','PresentationFramework','UIAutomationTypes'].map(n=>join(framework,'WPF',n))];
    const args=['/nologo','/noconfig','/platform:x64','/optimize+','/codepage:65001','/utf8output',
      '/target:'+(tests?'exe':'winexe'),'/main:DragonBot.'+(tests?'DesktopTests':'Launcher'),
      ...refs.map(n=>'/reference:'+n+'.dll'),'/win32icon:astra.ico','/out:'+launcher,'*.cs'];
    const result=spawnSync(csc,args,{cwd:dir,windowsHide:true,timeout:45000,encoding:'utf8',
      env:{SystemRoot:process.env.SystemRoot,TEMP:dir,TMP:dir,PATH:process.env.SystemRoot+'\\System32'}});
    if(result.error||result.status!==0)throw Error('编译 DragonBot.exe 失败\n'+
      (result.stdout||result.stderr||result.error?.message||String(result.status)).trim());
    if(result.stdout?.trim())console.error(result.stdout.trim());
    const bytes=readFileSync(join(dir,launcher));
    if((!tests&&!isLauncher(bytes))||!bytes.includes(id))throw Error('编译结果不是预期的 DragonBot x64 程序。');
    return bytes;
  });
}

function readLauncher(root){
  const path=join(root,launcher);
  const stat=lstatSync(path,{throwIfNoEntry:false});
  if(stat&&(!stat.isFile()||stat.nlink!==1||stat.size>4*1024*1024))throw Error('启动程序路径异常，未更改 '+path);
  const old=stat?readFileSync(path):null;
  if(old&&!isLauncher(old))throw Error('同名文件不是本项目的启动程序，请先另存 '+path);
  return old;
}

export function checkLauncher(root){
  if(!readLauncher(root))throw Error('未找到 DragonBot.exe。');
  try{
    run(join(root,launcher),['--check'],{cwd:root,quiet:true,timeout:30000,label:'DragonBot.exe 启动自检'});
  }catch(error){
    if(['UNKNOWN','EPERM','EACCES'].includes(error.code))
      throw Error('Windows 未能启动 DragonBot.exe（'+error.code+'）。请检查文件权限和应用控制日志。此构建未签名，受限电脑可能要求受信任的签名。');
    throw error;
  }
}

export function releaseLauncher(files,expected){
  let bytes;
  if(expected!==undefined){
    bytes=readLauncher(projectRoot);
    if(!/^[0-9a-f]{64}$/i.test(expected)||!bytes||sha256(bytes)!==expected.toLowerCase()||
       !bytes.includes(describe(files).id))throw Error('指定的启动程序与校验值或当前源码不匹配。');
  }else bytes=buildLauncher(files);
  return verifyDesktop(files,bytes);
}
export function verifyDesktop(files,bytes){
  return temporary(dir=>{
    mkdirSync(join(dir,'desktop'));
    writeFileSync(join(dir,markup),files.get(markup),{flag:'wx'});
    writeFileSync(join(dir,launcher),bytes,{flag:'wx'});
    checkLauncher(dir);
    return bytes;
  });
}

export function prepareLauncher(root,files,{repair=false,verify=false,desktopSHA256}={}){
  const path=join(root,launcher),old=readLauncher(root);
  if(!repair&&old?.includes(describe(files).id))return null;
  // A replacement or update must pass --check before displacing a working EXE.
  // A pinned release must also match the full build inputs, even in staging.
  const bytes=(old||verify||desktopSHA256!==undefined)?releaseLauncher(files,desktopSHA256):buildLauncher(files);
  return {path,actual:old?sha256(old):undefined,bytes};
}
export function installLauncher(root=projectRoot,options){
  const result=prepareLauncher(root,desktopInputs(root),options);
  return result?save(result.path,result.bytes,{replace:true}):false;
}
if(process.argv[1]&&resolve(process.argv[1])===fileURLToPath(import.meta.url)){
  try{
    const option=process.argv[2]??'';
    if(!['','--if-missing','--stdout','--bindings'].includes(option)||process.argv.length>3)throw Error('无效的构建参数。');
    if(option==='--bindings')writeBindings();
    else if(option==='--stdout')process.stdout.write(releaseLauncher(desktopInputs()));
    else if(installLauncher(projectRoot,{repair:!option}))console.log('已生成 DragonBot.exe。');
  }catch(error){
    console.error(error.message);
    process.exitCode=1;
  }
}
