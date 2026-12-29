import test from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import {join} from 'node:path';
import {projectRoot} from '../../src/paths.mjs';
import {installCompanion,parseCompanion} from '../../src/companion.mjs';
import {createDialogue} from '../../src/chat/dialogue.mjs';
import {introduction,persona} from '../../src/chat/persona.mjs';
import {voicePersona} from '../../src/calls/voice-settings.mjs';
import {phoneAnswer} from '../../src/chat/model.mjs';
import {configureProvider,forCall} from '../../src/chat/provider.mjs';

const sheet=name=>readFileSync(join(projectRoot,'prompts',name+'.md'),'utf8').trim();
const personality=sheet('大肥鱼'),voiceStyle=sheet('大肥鱼语音');

test('the whale has its own chat, voice and local QQ introduction',async t=>{
  const preset={id:'b'.repeat(32),name:'大肥鱼',personality,voiceStyle,avatar:'whale',chatSource:'deepseek',callSource:'deepseek',auxSource:'deepseek'};
  assert.throws(()=>parseCompanion({...preset,avatar:'../whale'}));
  assert.equal(installCompanion(preset).legacy,false);
  assert.ok(persona().includes(personality));
  assert.equal(voicePersona(),voiceStyle);
  const intro=introduction();
  assert.match(intro,/鲸鲸/);
  assert.doesNotMatch(intro,/##|Astra|银龙/);
  const sent=[];
  let calls=0;
  const d=createDialogue({owner:'owner',report:()=>{},send:async(_,text)=>sent.push(text),ask:async()=>{calls++}});
  for(const id of ['other','owner'])await d.handle({kind:'c2c',messageId:id,author:{id},content:'/人格',
    replyTarget:{scope:'c2c',targetId:id,msgId:id}});
  assert.deepEqual(sent,[intro]);
  assert.equal(calls,0);
  configureProvider('',undefined,'fixture');
  const prompts=[];
  t.mock.method(globalThis,'fetch',async(url,init)=>{
    assert.equal(url,'https://api.deepseek.com/responses');
    const request=JSON.parse(init.body);
    assert.equal(request.model,'deepseek-flash');
    prompts.push(request.input[0].content);
    const text=JSON.stringify({out:'主人，对不起。',ja:'ご主人様、ごめんなさい。',tone:'soft'});
    return Response.json({status:'completed',output:[{type:'message',content:[{type:'output_text',text}]}]});
  });
  for(const language of ['zh','ja'])await forCall(phoneAnswer)('',[],'刚才说错了。',{language});
  assert.equal(prompts.length,2);
  for(const prompt of prompts){
    assert.ok(prompt.includes(personality)&&prompt.includes(voiceStyle));
    assert.match(prompt,/主人/);
    assert.doesNotMatch(prompt,/只说能直接发出去|只念对白/);
    assert.match(prompt,/单个合法 JSON 对象/);
    assert.doesNotMatch(prompt,/银龙|用「私」「君」/);
  }
  assert.match(prompts[1],/ご主人様/);
});
