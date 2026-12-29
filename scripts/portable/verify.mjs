// Read-only integrity check for the delivered runtime. No account or data files.
import {createHash} from 'node:crypto';
import {createReadStream,lstatSync,readFileSync,realpathSync} from 'node:fs';
import {resolve,sep} from 'node:path';
import {portableRoot} from '../../src/paths.mjs';

export function shippedFile(root, name){
  if(!/^(?:app\/|工具\/|DragonBot\.exe$|启动 DragonBot\.cmd$|先读我\.txt$)/u.test(name)||
     name.split('/').some(v=>!v||v==='.'||v==='..'||/[\\:\0]/u.test(v)))throw Error('分发清单包含无效路径');
  const file=resolve(root,name);
  if(!file.startsWith(root+sep))throw Error('路径无效');
  return file;
}

async function check(){
  if(!portableRoot)throw Error('请在完整解压的绿色版中运行。');
  const base=realpathSync.native(portableRoot);
  const files=JSON.parse(readFileSync(resolve(base,'app/runtime/checksums.json'),'utf8'));
  const count=Object.keys(files).length;
  if(!files['app/runtime/node.exe']||!files['DragonBot.exe']||!files['启动 DragonBot.cmd']||count<100)throw Error('校验清单不完整。');
  const checked=new Set([base]);
  let failed=0,done=0,total=0,notify=0;
  console.log('正在核对 '+count+' 个随包文件，不读取个人数据。');
  for(const [name,[size,expected]] of Object.entries(files)){
    const file=shippedFile(base,name);
    try{
      let dir=base;
      for(const part of name.split('/').slice(0,-1)){
        dir+=sep+part;
        if(checked.has(dir))continue;
        if(!lstatSync(dir).isDirectory())throw Error('link');
        checked.add(dir);
      }
      const st=lstatSync(file);
      if(!st.isFile()||st.size!==size)throw Error('size');
      const hash=createHash('sha256');
      if(size<1e6)hash.update(readFileSync(file));
      else for await(const chunk of createReadStream(file,{highWaterMark:4*1024*1024}))hash.update(chunk);
      if(hash.digest('hex')!==expected)throw Error('hash');
    }catch{
      if(++failed<=12)console.error('文件缺失或已更改　'+name);
    }
    total+=size;
    ++done;
    if(total>=notify||done%5000===0){
      console.log(done+' / '+count+'　'+(total/1e9).toFixed(2)+' GB');
      notify=total+1e9;
    }
  }
  if(failed)throw Error('有 '+failed+' 个文件与原包不同。请核对自己改过的文件，必要时重新解压到新目录。');
  console.log('校验通过，共 '+done+' 个文件。可以双击「DragonBot.exe」。');
}
if(process.argv[1]&&resolve(process.argv[1])===import.meta.filename)
  check().catch(e=>{console.error(e.message);process.exitCode=1;});
