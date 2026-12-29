// No account, login, requests or connection to a real provider.
import {createInterface} from 'node:readline';
import {basename} from 'node:path';
import {Socket} from 'node:net';
import {parseCompanion} from '../../../src/companion.mjs';
if(!basename(process.env.LOCALAPPDATA??'').startsWith('qq-workers-'))throw Error('fixture only');
Socket.prototype.connect=function(){throw Error('network disabled');};
for await(const line of createInterface({input:process.stdin})){
  const request=JSON.parse(line);
  let reply={error:'unknown'};
  if(request.action==='avatars')reply={models:[{id:'fixture',label:'测试形象'}]};
  if(request.action==='validate'){
    if(Object.keys(request.profile).some(k=>k.endsWith('Key')))throw Error('credential in validation');
    try{
      const p=parseCompanion(request.profile);
      reply={ok:true,endpoint:p.customEndpoint||p.endpoint};
    }catch(e){reply={error:e.message};}
  }
  if(request.action==='models'){
    if(request.protocol==='deepseek'&&request.credential==='local-demo')
      reply={models:[{id:'deepseek-flash',label:'DeepSeek Flash',images:true},{id:'deepseek-v4-pro',label:'DeepSeek V4 Pro',images:false}]};
    else if(request.protocol==='openai'&&request.credential==='test-only')
      reply={ids:['fixture-chat','fixture-long','another-engine'],chatCount:2};
    else if(request.protocol==='chat'&&request.credential==='alternate'&&request.endpoint==='http://127.0.0.1:11434/v1')
      reply={ids:['local:one'],chatCount:1};
    else reply={error:'auth'};
  }
  if(request.action==='subscription'&&Object.keys(request).length!==1)throw Error('extra subscription data');
  if(request.action==='subscription')reply={ok:true,realtime:true,defaultModel:'fixture-chat',models:[
    {id:'fixture-chat',label:'Test Chat',efforts:['low','medium','high','xhigh'],window:272000,maxWindow:872000,images:true},
    {id:'fixture-vision',label:'Test Vision',efforts:['low','medium','high'],images:true},
    {id:'fixture-text',label:'Text',efforts:['low','medium'],images:false}]};
  console.log(JSON.stringify(reply));
  break;
}
