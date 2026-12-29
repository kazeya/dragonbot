import test from 'node:test';
import assert from 'node:assert/strict';
import {mkdtempSync,readFileSync,rmSync} from 'node:fs';
import {tmpdir} from 'node:os';
import {join} from 'node:path';
import {randomBytes} from 'node:crypto';
import {companionScope,openVault} from '../../src/memory/vault.mjs';

function storage(t){
  const root=mkdtempSync(join(tmpdir(),'companion-scope-'));
  t.after(()=>rmSync(root,{recursive:true,force:true,maxRetries:4}));
  const key=randomBytes(32);
  const scope=(app,owner)=>companionScope(root,key,'astra',app,owner);
  const open=({app,owner})=>openVault(root,key,app,owner);
  return {root,key,scope,open};
}

test('only the first verified QQ pair can inherit offline calls and preferences',t=>{
  const {root,key,scope,open}=storage(t);
  const local=scope();
  const history={version:2,notes:[],turns:[{user:'新月',assistant:'我看到了。'}],callMinutes:28};
  open(local).save(history);
  assert.throws(()=>scope('robot'));
  assert.throws(()=>scope(undefined,'private'));
  const pair=scope('robot','private');
  assert.deepEqual(pair,local);
  assert.deepEqual(open(pair).load(),history);
  assert.equal(open(scope('other','private')).load(),null);
  assert.equal(open(scope('robot','stranger')).load(),null);
  assert.deepEqual(scope(),local);
  assert.deepEqual(scope('robot','private'),local);
  assert.doesNotMatch(readFileSync(join(root,'companion-link.enc')).toString(),/robot|private|新月/);
  assert.throws(()=>companionScope(root,key,'other'));
  assert.throws(()=>companionScope(root,randomBytes(32),'astra','robot','private'));
});
test('existing QQ vaults retain their original identity, even if a local profile was started separately',t=>{
  const {scope,open}=storage(t);
  const prior={app:'old',owner:'existing'};
  const record={version:2,notes:[{text:'旧账号的记忆'}]};
  open(prior).save(record);
  assert.deepEqual(scope('old','existing'),prior);
  const local=scope();
  open(local).save({version:2,notes:[],callMinutes:29});
  assert.deepEqual(open(scope('old','existing')).load(),record);
  assert.equal(open(scope('new','someone')).load(),null);
  assert.equal(open(scope()).load().callMinutes,29);
});
