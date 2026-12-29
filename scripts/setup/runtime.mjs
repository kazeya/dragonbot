// No npm dependencies here. The bootstrap runs this before the first install.
import {join} from 'node:path';
import {npmRunner} from './npm.mjs';

if(process.platform!=='win32'||process.arch!=='x64'||Number(process.versions.node.split('.')[0])<22)
  process.exitCode=1;
else if(process.env.DB_ACTION==='setup'&&process.env.DB_ARG!=='--check'){
  try{npmRunner(join(process.cwd(),'local'));}
  catch{process.exitCode=1;}
}
