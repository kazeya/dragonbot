// The installed Codex client owns sign-in and refresh. No credential files,
// session tokens, shared daemons or network listeners belong to DragonBot.
import {spawn,execFile} from 'node:child_process';
import {existsSync,mkdtempSync,mkdirSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {basename,dirname,join,isAbsolute,delimiter} from 'node:path';
import {promisify} from 'node:util';
import {createInterface} from 'node:readline';
import {EventEmitter} from 'node:events';
import {setTimeout as wait} from 'node:timers/promises';
import {modelId} from '../companion.mjs';
import {readModelCatalog,subscriptionOptions,subscriptionEfforts,validWindow} from './options.mjs';

const processes=new Set();
export function subscriptionFailure(reason='connection'){
  const e=new Error('subscription '+reason);
  e.subscription=reason;
  if(reason==='login')e.http=401;
  if(reason==='quota')e.http=429;
  if(reason==='context')e.code='context_length_exceeded';
  return e;
}
// Never copy the CLI's raw diagnostic into QQ, the WebRTC page or a log.
export function classify(error){
  if(error?.subscription)return error;
  const text=String(error?.message??error??'');
  if(/maximum context|context.length|too many (?:initial |input )?tokens|initial realtime items|token limit/i.test(text))return subscriptionFailure('context');
  if(/rate.?limit|usage.?limit|quota|429|insufficient.credit|out.of.credits/i.test(text))return subscriptionFailure('quota');
  if(/sign.in|log.?in|authentication|unauthorized|not authenticated|401|refresh.token/i.test(text))return subscriptionFailure('login');
  if(/model.{0,120}(?:not found|not available|unavailable|not supported|not allowed|not accessible)|(?:unsupported|unknown|invalid) model\b/i.test(text))return subscriptionFailure('model');
  if(/unsupported|method not found|unknown variant|invalid params|invalid request|not available|not (?:allowed|supported)|experimental|403|unknown field/i.test(text))return subscriptionFailure('unsupported');
  return subscriptionFailure('connection');
}
export function cleanEnvironment(environment=process.env){
  const env={};
  const allowed=/^(?:PATH|PATHEXT|HOME|USERPROFILE|HOMEDRIVE|HOMEPATH|USERNAME|APPDATA|LOCALAPPDATA|TEMP|TMP|SYSTEMROOT|WINDIR|PROGRAMDATA|PROGRAMFILES(?:\(X86\))?|PROGRAMW6432|COMSPEC|SYSTEMDRIVE|PROCESSOR_ARCHITECTURE|NUMBER_OF_PROCESSORS|LANG|LC_ALL|TERM|TZ|HTTP_PROXY|HTTPS_PROXY|ALL_PROXY|NO_PROXY|SSL_CERT_FILE|SSL_CERT_DIR)$/i;
  for(const [name,value] of Object.entries(environment))if(allowed.test(name))env[name]=value;
  return env;
}
let cached;
// A desktop shortcut does not inherit the Store app's private PATH. Query the
// current user's registered MSIX package. Never crawl WindowsApps or parse
// localized diagnostic text, and retain the independent CLI/npm fallback.
async function storeClient(){
  const packages=String.raw`HKCU\Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages`;
  const reg=join(process.env.SystemRoot||'C:\\Windows','System32','reg.exe');
  const query=async(...args)=>(await promisify(execFile)(reg,['query',...args],
    {windowsHide:true,env:cleanEnvironment(),timeout:3500,maxBuffer:65536})).stdout;
  const names=await query(packages,'/f','OpenAI.Codex_*__2p2nqsd0c76g0','/k');
  for(const line of names.split(/\r?\n/)){
    const name=basename(line.trim());
    if(!/^OpenAI\.Codex_\d+(?:\.\d+){3}_(?:x64|arm64)__2p2nqsd0c76g0$/i.test(name))continue;
    const entry=await query(join(packages,name),'/v','PackageRootFolder');
    const root=entry.match(/^\s*PackageRootFolder\s+REG_SZ\s+(.+?)\s*$/mi)?.[1];
    if(!root||!isAbsolute(root)||basename(root)!==name||basename(dirname(root)).toLowerCase()!=='windowsapps')continue;
    const file=join(root,'app','resources','codex.exe');
    if(existsSync(file))return file;
  }
}
export async function codexPath(){
  if(cached&&existsSync(cached))return cached;
  const candidates=[];
  if(process.platform==='win32'){
    try{
      const file=await storeClient();
      if(file)candidates.push(file);
    }catch{}
  }
  const dirs=(process.env.PATH||'').split(delimiter).map(s=>s.replace(/^"|"$/g,''));
  if(process.platform==='win32'&&process.env.APPDATA)dirs.push(join(process.env.APPDATA,'npm'));
  for(const dir of dirs){
    if(!isAbsolute(dir))continue;
    candidates.push(join(dir,process.platform==='win32'?'codex.exe':'codex'));
    if(process.platform==='win32'){
      const base=join(dir,'node_modules','@openai'),arch=process.arch==='arm64'?'arm64':'x64';
      const part=join('vendor',(arch==='arm64'?'aarch64':'x86_64')+'-pc-windows-msvc','codex','codex.exe');
      for(const root of [base,join(base,'codex','node_modules','@openai')])
        candidates.push(join(root,'codex-win32-'+arch,part));
      candidates.push(join(base,'codex',part));
    }
  }
  cached=candidates.find(file=>existsSync(file));
  if(!cached)throw subscriptionFailure('missing');
  return cached;
}
const disabled=['memories','external_agent_memory_import','shell_tool','shell_snapshot','unified_exec','multi_agent','hooks','apps','plugins','computer_use','image_generation'];
function cliArgs(logs){
  const overrides=['model_provider="openai"','approval_policy="never"','sandbox_mode="read-only"','web_search="disabled"',
    'history.persistence="none"','project_doc_max_bytes=0','memories.use_memories=false','memories.generate_memories=false',
    ...disabled.map(name=>'features.'+name+'=false')];
  return ['app-server','--stdio','--forced-login-method','chatgpt','--log-dir',logs,...overrides.flatMap(v=>['-c',v])];
}
export class CodexSession extends EventEmitter{
  constructor({find=codexPath,launch=spawn}={}){
    super();this.find=find;this.launch=launch;this.pending=new Map();this.seq=0;
  }
  async start(signal){
    const exe=await this.find();
    signal?.throwIfAborted();
    this.root=mkdtempSync(join(tmpdir(),'dragonbot-chat-'));
    this.cwd=join(this.root,'empty');
    mkdirSync(this.cwd);
    processes.add(this);
    const p=this.child=this.launch(exe,cliArgs(join(this.root,'logs')),{cwd:this.cwd,env:cleanEnvironment(),
      windowsHide:true,stdio:['pipe','pipe','ignore'],shell:false});
    p.stdin.on('error',()=>this.lost());
    p.on('error',()=>this.lost());
    this.exit=new Promise(resolve=>p.once('close',()=>{this.lost();resolve();}));
    const lines=createInterface({input:p.stdout,crlfDelay:Infinity});
    lines.on('line',line=>{
      if(line.length>16*1024*1024)return this.lost();
      let msg;try{msg=JSON.parse(line)}catch{return;}
      if(!msg||typeof msg!=='object')return;
      if(msg.method&&msg.id!=null){
        // Refuse all server-initiated requests, including any tool or approval.
        this.send({id:msg.id,error:{code:-32601,message:'Unavailable in companion mode'}});
        return;
      }
      if(msg.id!=null){
        const pending=this.pending.get(msg.id);
        if(pending)pending(msg.error?classify(msg.error):null,msg.result);
        return;
      }
      const a=msg.params||{};
      if(!this.threadId||a.threadId!==this.threadId)return;
      this.emit('notice',msg.method,a);
    });
    await this.rpc('initialize',{clientInfo:{name:'dragonbot',title:'DragonBot',version:'1.0.0'},
      capabilities:{experimentalApi:true}},{signal});
    this.send({method:'initialized',params:{}});
    const result=await this.rpc('account/read',{refreshToken:false},{signal});
    if(result?.account?.type!=='chatgpt')throw subscriptionFailure('login');
  }
  async thread({base,developer,voice=false,model='',effort,window=0,signal}){
    if(model!==''&&(!modelId(model)||voice))throw subscriptionFailure('model');
    if(effort!==undefined&&(voice||!subscriptionEfforts.includes(effort)))throw subscriptionFailure('unsupported');
    if(window!==0&&(voice||!validWindow(window)))throw subscriptionFailure('unsupported');
    const config={...(effort?{model_reasoning_effort:effort}:{}),...(window?{model_context_window:window}:{})};
    // Realtime rejects isolatedDynamicTools. Use an empty environment and no
    // tools there too. The voice adapter cancels automatic Codex task turns.
    const result=await this.rpc('thread/start',{
      ephemeral:true,...(!voice?{isolatedDynamicTools:true}:{}),baseInstructions:base,developerInstructions:developer,
      cwd:this.cwd,approvalPolicy:'never',sandbox:'read-only',environments:[],dynamicTools:[],useSearchMcp:false,
      modelProvider:'openai',allowProviderModelFallback:false,...(model?{model}:{}),
      ...(effort||window?{config}:{})
    },{signal});
    const thread=result?.thread;
    if(!thread?.ephemeral||!thread.id||result.sandbox?.type!=='readOnly'||
      (thread.modelProvider&&thread.modelProvider!=='openai'))throw subscriptionFailure('unsupported');
    // Reject a substitution before sending the first message or picture.
    if(model&&result.model!==model)throw subscriptionFailure('model');
    if(effort&&result.reasoningEffort&&result.reasoningEffort!==effort)throw subscriptionFailure('unsupported');
    this.threadId=thread.id;
  }
  send(m){
    if(!this.lostConnection&&this.child?.stdin.writable)this.child.stdin.write(JSON.stringify(m)+'\n');
  }
  rpc(method,params={}, {signal,timeout=17000}={}){
    if(this.lostConnection||!this.child?.stdin.writable)return Promise.reject(subscriptionFailure());
    if(signal?.aborted)return Promise.reject(signal.reason);
    const id=++this.seq;
    return new Promise((resolve,reject)=>{
      const abort=()=>done(signal.reason);
      const timer=setTimeout(()=>done(subscriptionFailure('timeout')),timeout);
      const done=(err,result)=>{
        clearTimeout(timer);signal?.removeEventListener('abort',abort);this.pending.delete(id);
        if(err)reject(err);else resolve(result);
      };
      this.pending.set(id,done);signal?.addEventListener('abort',abort,{once:true});
      this.send({id,method,params});
    });
  }
  lost(){
    if(this.lostConnection)return;
    this.lostConnection=true;
    for(const done of this.pending.values())done(subscriptionFailure());
    if(!this.closing)this.emit('lost');
  }
  close(){
    return this.closing??=Promise.resolve().then(async()=>{
      const p=this.child;
      if(p){
        p.stdin?.end();
        if(!this.lostConnection)await Promise.race([this.exit,wait(600,undefined,{ref:false})]);
        if(p.exitCode==null&&!p.killed)p.kill();
        await Promise.race([this.exit,wait(300,undefined,{ref:false})]);
      }
      this.lost();this.removeAllListeners();processes.delete(this);
      // Only this invocation's mkdtemp directory, never the user's Codex home.
      if(this.root)try{rmSync(this.root,{recursive:true,force:true,maxRetries:1});}catch{}
    });
  }
}
// This picker describes text turns, not the separate realtime voice session.
// Return only display-safe model metadata from the signed-in client.
export async function subscriptionModels(cli,signal,{cache=readModelCatalog(),configuredWindow}={}){
  const models=new Map(),seen=new Set();
  let cursor;
  do{
    const page=await cli.rpc('model/list',{modelProvider:'openai',includeHidden:false,limit:100,
      ...(cursor?{cursor}:{})},{signal});
    if(!Array.isArray(page?.data))throw subscriptionFailure('unsupported');
    for(const row of page.data){
      const id=row?.model??row?.id;
      if(!modelId(id)||row.hidden||models.has(id))continue;
      const input=row.inputModalities;
      if(Array.isArray(input)&&!input.includes('text'))continue;
      const label=typeof row.displayName==='string'&&/^[\p{L}\p{N} ._+()/-]{1,80}$/u.test(row.displayName)?
        row.displayName.trim()||id:id;
      models.set(id,{id,label,images:!Array.isArray(input)||input.includes('image'),
        ...(row.isDefault===true?{isDefault:true}:{}),...subscriptionOptions(id,row,cache.get(id),configuredWindow)});
    }
    cursor=page.nextCursor;
    if(cursor&&(typeof cursor!=='string'||seen.has(cursor)||seen.size>=9))throw subscriptionFailure('unsupported');
    if(cursor)seen.add(cursor);
  }while(cursor);
  return [...models.values()];
}
async function catalogSettings(cli,signal){
  try{
    const {config}=await cli.rpc('config/read',{cwd:cli.cwd,includeLayers:false},{signal,timeout:2500});
    return {model:modelId(config?.model)?config.model:'',configuredWindow:config?.model_context_window};
  }catch{return {};}
}
export async function checkSubscription(options={}){
  const cli=new CodexSession(options);
  try{
    const signal=AbortSignal.timeout(options.chatOnly?5500:12500);
    await cli.start(signal);
    const settings=await catalogSettings(cli,signal);
    const [voices,models]=await Promise.all([
      options.chatOnly?null:cli.rpc('thread/realtime/listVoices',{}, {signal,timeout:3000}).catch(()=>null),
      subscriptionModels(cli,signal,settings).catch(()=>null)
    ]);
    const defaultModel=settings.model||models?.find(m=>m.isDefault)?.id||'';
    return {ok:true,realtime:Array.isArray(voices?.voices?.v3),models,defaultModel};
  }catch(e){return {ok:false,reason:classify(e).subscription};}
  finally{await cli.close();}
}
export function closeSubscriptions(){return Promise.allSettled([...processes].map(s=>s.close()));}
