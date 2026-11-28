// Offline processing of an owner's diagnostic log; no network/device access.
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';
import {fileURLToPath} from 'node:url';
const [input,address,output]=process.argv.slice(2);
const root=path.resolve(path.dirname(fileURLToPath(import.meta.url)),'..','data');
if(!input||!output||!/^(?:[a-f0-9]{2}[:-]?){5}[a-f0-9]{2}$/i.test(address??''))throw Error('Usage: node extract-rwb1-config.mjs PRIVATE_LOG BLE_ADDRESS data/private.json');
const target=path.resolve(output);if(!target.startsWith(root+path.sep))throw Error('Output must be inside ignored data directory');
if(fs.existsSync(target))throw Error('Output exists; choose a new private filename');
const keys=[];let plain,validated;
function decrypt(bytes,key,iv){const d=crypto.createDecipheriv('aes-128-cbc',key,iv);d.setAutoPadding(false);return Buffer.concat([d.update(bytes),d.final()]).toString('utf8').replace(/\0+$/,'');}
for(const line of fs.readFileSync(input,'utf8').split(/\r?\n/)){
 const match=line.match(/\bI flutter\s*:\s?(.*)$/);if(!match)continue;const text=match[1];
 const key=text.match(/^string aesKey:([a-f\d]{32})$/i);if(key)keys.push(Buffer.from(key[1],'hex'));
 const sent=text.match(/^send:(\{"CID":30024,.*)$/);if(sent)plain=sent[1];
 if(!text.startsWith('data:')||!plain)continue;
 try{const hex=text.slice(5).replace(/\s/g,'');if(!/^(?:[a-f\d]{2})+$/i.test(hex))continue;
  const bytes=Buffer.from(Buffer.from(hex,'hex').toString('ascii'),'base64');if(!bytes.length||bytes.length%16)continue;
  for(const candidate of keys){const d=crypto.createDecipheriv('aes-128-ecb',candidate,null);d.setAutoPadding(false);const block=d.update(bytes.subarray(0,16));const known=Buffer.from(plain);if(known.length<16)continue;const iv=Buffer.from(block.map((v,i)=>v^known[i]));
   if(decrypt(bytes,candidate,iv)===plain){validated={Address:address,Key:candidate.toString('hex'),IV:iv.toString('hex')};break;}}
 }catch{}
 if(validated)break;
}
if(!validated)throw Error('No validated key/plaintext/ciphertext pair found');
fs.mkdirSync(root,{recursive:true});fs.writeFileSync(target,JSON.stringify(validated),{flag:'wx',mode:0o600});
console.log('Validated private configuration saved. Do not share its contents.');
