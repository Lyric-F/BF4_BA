import assert from 'node:assert/strict';
import fs from 'node:fs/promises';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import vm from 'node:vm';
import {normalizeProtocol,ensureProtocol} from '../Bridge/protocol.mjs';

const flag='-Network.ProtocolVersion 4901';
const template='-Game.DisablePreRound true\r\n-MaxTickRate 30\r\n';
const expected=template+flag+'\r\n';
for(const [before,after] of [
  [template,expected],
  [expected,expected],
  [flag+'   ; 注释\r\n',flag+'   ; 注释\r\n'],
  [template.trimEnd(),expected],
  ['\uFEFF-network.protocolversion\t4800\n-MaxTickRate 60','\uFEFF'+flag+'\n-MaxTickRate 60'],
  ['-Network.ProtocolVersion',flag],
  ['  -Network.ProtocolVersion=4800 ; 保留注释','  '+flag+' ; 保留注释'],
  ['-Network.ProtocolVersion bad\n'+flag+'\n'+flag+' // 重复\n',flag+'\n// 重复\n'],
  ['# '+flag+'\n// '+flag+'\n; '+flag+'\n','# '+flag+'\n// '+flag+'\n; '+flag+'\n'+flag+'\n'],
  ['-Network.ProtocolVersionExtra 4901\n','-Network.ProtocolVersionExtra 4901\n'+flag+'\n']
]){
  assert.equal(normalizeProtocol(before),after);
  assert.equal(normalizeProtocol(after),after);
}
assert.throws(()=>normalizeProtocol(flag+' -MaxTickRate 80'),/单独/);

const here=fileURLToPath(new URL('../.checks/',import.meta.url));
await fs.mkdir(here,{recursive:true});
const root=await fs.mkdtemp(path.join(here,'protocol-'));
const dest=path.join(root,'runtime','GameServer','Scripts','Win32Game.cfg');
await fs.mkdir(path.dirname(dest),{recursive:true});
await assert.rejects(ensureProtocol(root),/4901/);
await assert.rejects(fs.access(dest),{code:'ENOENT'});
for(const bad of ['',Buffer.from([0xff,0xfe,0,10]),flag+' -MaxTickRate 80']){
  await fs.writeFile(dest,bad);
  await assert.rejects(ensureProtocol(root),/4901/);
  assert.deepEqual(await fs.readFile(dest),Buffer.from(bad));
}
const stock=await fs.readFile(new URL('../release/BF4_BA/Engine/templates/Win32Game.cfg',import.meta.url),'utf8');
for(const before of [stock,template,template+'-Network.ProtocolVersion 4800\r\n',expected+flag+'\r\n']){
  await fs.writeFile(dest,before);
  const backup=await ensureProtocol(root);
  assert.equal(await fs.readFile(backup,'utf8'),before);
  const after=await fs.readFile(dest,'utf8');
  assert.deepEqual(after.match(/^-Network\.ProtocolVersion[^\r\n]*/gmi),[flag]);
  if(before===stock)assert.ok(after.startsWith(stock));
  else assert.equal(after,expected);
  const time=(await fs.stat(dest)).mtimeMs;
  assert.equal(await ensureProtocol(root),null);
  assert.equal((await fs.stat(dest)).mtimeMs,time);
}
assert.equal((await fs.readdir(path.join(root,'backups'))).length,4);

// Test actual embedded routing without sending control commands to a live panel.
const calls=[];
let allowed=true;
const window={fetch:async (url,options)=>{
  calls.push(url);
  assert.equal(options.method,'POST');
  return {ok:allowed,text:async()=>allowed?'OK':'Blocked'};
}};
window.top=window;
vm.runInNewContext(await fs.readFile(new URL('../Bridge/embed.js',import.meta.url),'utf8'),
  {window,document:{addEventListener(){}}});
const post=(url,body)=>window.fetch(url,{method:'POST',body:JSON.stringify(body)});
for(const action of ['Start','Restart','RestartGame','Stop','Procon']){
  await post('/api/control',{action});
  assert.deepEqual(calls.splice(0),['Stop','Procon'].includes(action)?['/api/control']:['/bf4-ba/check-protocol','/api/control']);
}
await post('/api/bots',{count:6});
assert.deepEqual(calls.splice(0),['/bf4-ba/check-protocol','/api/bots']);
await post('/api/map',{action:'restart'});
assert.deepEqual(calls.splice(0),['/api/map']);
allowed=false;
await assert.rejects(post('/api/control',{action:'RestartGame'}),/未通过/);
assert.deepEqual(calls,['/bf4-ba/check-protocol']);
console.log('OK protocol 4901, stock template, repeat startup, backup, invalid config, embedded start/restart/bot actions and blocked restart');
