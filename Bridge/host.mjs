// Runs with the supplied 0.8.6 Engine, never the user's source directory.
import fs from 'node:fs/promises';
import path from 'node:path';
import {fileURLToPath} from 'node:url';
import {installHost,runWorkflow,runScript,atomicJson,friendlyError,resolvePlayNetwork,readInstalled,
  findPanelPort,validateInstallPath,releaseVersion} from '../Engine/core/easy-worker.mjs';
import {MaterialPacks} from '../Engine/core/material-packs.mjs';
import {ClientLauncher} from '../Engine/core/client-launcher.mjs';
import {ensureProtocol,protocolFlag} from './protocol.mjs';

const packageRoot=fileURLToPath(new URL('../Engine/',import.meta.url));
const logDir=path.resolve(process.argv[2]);
const request={...JSON.parse(await fs.readFile(path.join(logDir,'request.json'),'utf8')),packageRoot,logDir};
const status=update=>atomicJson(path.join(logDir,'progress.json'),update);
const progress=(title,percent)=>status({state:'running',title,percent});
const run=(root,script,args=[])=>runScript(root,script,args,{logDir});
const verify=()=>run(packageRoot,'tools/Verify-Package.ps1');
const localOnly=process.env.BF4_BA_LOCAL==='1';
const localId=path.join(request.installRoot,'settings','ba-local.id');
async function markNewLocal(root){
  if(localOnly && !request.installationId){
    const {snap}=await readInstalled(root);
    if(snap.settings.advertiseAddress!=='127.0.0.1')throw Error('本机模式地址不正确。');
    await fs.writeFile(localId,snap.settings.installationId);
  }
}
async function checkProtocol(root){
  const backup=await ensureProtocol(root);
  console.log(backup?'已修正 '+protocolFlag+'，原配置备份在安装目录的 '+path.relative(root,backup):'已确认 '+protocolFlag);
  return backup;
}
async function hostStep(root,script,args,options){
  if(script==='core/Host-Control.ps1' && args[0]==='-Action' && ['Check','Start','Restart','RestartGame'].includes(args[1])){
    // Recheck after any install/upgrade and just before starting the actual game server.
    await checkProtocol(root);
  }
  if(script==='core/Firewall.ps1' && localOnly){
    const {snap}=await readInstalled(root);
    if(request.playMode!=='local'||snap.settings.advertiseAddress!=='127.0.0.1')throw Error('联机模式需要授权。');
    await markNewLocal(root);
    return 'Loopback-only installation. No network rules required.';
  }
  const output=await runScript(root,script,args,options);
  if(script==='core/Setup-Host.ps1' && args.includes('-SourceServer') && !args.includes('-CheckOnly')){
    await checkProtocol(root);
  }
  return output;
}

async function connectOnly(root){
  let current;
  if(!request.installationId){
    await progress('正在检查 V2 服务端',10);
    const net=await resolvePlayNetwork(request,async()=>JSON.parse(await run(packageRoot,'core/Radmin-Addresses.ps1')));
    await verify();
    await progress('正在复制服务端资源',27);
    await installHost({...request,...net},{run:hostStep});
    await markNewLocal(root);
  }
  const {snap}=await readInstalled(root);
  current=snap.settings;
  if(current.version!==releaseVersion)throw Error('旧安装需要先在首页执行一键开服并完成升级。');
  await progress('正在启动管理服务',80);
  const port=current.panelPort;
  let ready=false;
  try {
    const boot=await (await fetch('http://127.0.0.1:'+port+'/api/bootstrap',{signal:AbortSignal.timeout(1200)})).json();
    ready=boot.app==='bf4-host-panel'&&boot.installationId===current.installationId;
  }catch{}
  if(!ready){
    const available=await findPanelPort(port,[...current.blazeTcpPorts,current.rconPort]);
    if(available!==port){
      current.panelPort=available;
      await atomicJson(path.join(root,'settings/host-settings.json'),current);
    }
    await run(root,'core/Panel-Control.ps1',['-Action','Start','-NoBrowser']);
  }
  await status({state:'done',title:'管理服务已连接',percent:100});
}
async function main(){
  const root=validateInstallPath(request.installRoot);
  if(request.installationId){
    const marker=JSON.parse(await fs.readFile(path.join(root,'managed-install.json'),'utf8'));
    if(marker.installationId!==request.installationId)throw Error('安装已改变，请重新选择安装目录。');
  }
  switch(request.mode){
    case 'Protocol':{
      // Embedded panel actions run in the installed management service, outside runWorkflow.
      if(!request.installationId)throw Error('请先完成部署。');
      await readInstalled(root);
      const backup=await checkProtocol(root);
      return status({state:'done',title:backup?'已修正开服协议':'开服协议检查通过',detail:protocolFlag,percent:100});
    }
    case 'Launch':{
      if(!request.installationId)throw Error('找不到材质配置所属的安装。');
      const {store}=await readInstalled(root);
      const launcher=new ClientLauncher(root);
      const client=await launcher.save({directory:request.directory,playerId:request.playerId});
      const material=await new MaterialPacks(root).prepare(client.directory,async()=>(await store.publicConfig()).rotation);
      await atomicJson(path.join(logDir,'material.json'),{directory:material?.directory||client.directory,unverified:material?.unverified?.length||0});
      return;
    }
    case 'Start':case 'Stop':
      if(request.mode==='Start' && !localOnly && request.installationId &&
         await fs.readFile(localId,'utf8').catch(()=>'')===request.installationId){
        // Recreate the local management process under the same account as the LAN service.
        await run(root,'core/Panel-Control.ps1',['-Action','Stop']);
        await fs.unlink(localId);
      }
      return runWorkflow({...request,freshInstall:!request.installationId},{status,run:hostStep});
    case 'Manage':return connectOnly(root);
    case 'Verify':
      await progress('正在校验组件和服务器文件',15);
      await verify();
      await run(packageRoot,'core/Setup-Host.ps1',['-SourceServer',request.source,'-PlayMode','local','-CheckOnly']);
      return status({state:'done',title:'组件和 V2 服务器文件校验通过',percent:100});
    case 'Procon':
    case 'RestartPanel':case 'StopPanel':
      if(!request.installationId)throw Error('请先完成部署。');
      await readInstalled(root);
      if(request.mode==='Procon')await run(root,'core/Import-Procon.ps1',['-Source',request.procon]);
      else await run(root,'core/Panel-Control.ps1',['-Action',request.mode==='StopPanel'?'Stop':'Restart','-NoBrowser']);
      return status({state:'done',title:request.mode==='Procon'?'Procon 已导入':request.mode==='StopPanel'?'管理服务已停止，游戏服保持原状态':'管理服务已重启',percent:100});
    default:throw Error('未知的操作。');
  }
}
try{ await main(); }
catch(error){
  await fs.writeFile(path.join(logDir,'error.txt'),String(error.stack));
  // The panel snapshot may try to read the file before the startup check.
  const missing=error.code==='ENOENT' && path.basename(error.path??'')==='Win32Game.cfg';
  const detail=missing?'缺少 Win32Game.cfg，请恢复完整的服务器配置。\n'+error.path:friendlyError(error.message);
  await status({state:'error',title:'操作未完成',detail});
  process.exitCode=1;
}
