// Capture exactly what the real desktop writes, including the opening packet.
import {createInterface} from 'node:readline';
import {basename} from 'node:path';
if(!basename(process.env.LOCALAPPDATA??'').startsWith('qq-workers-'))throw Error('fixture only');
for await(const line of createInterface({input:process.stdin}))console.log(line);
