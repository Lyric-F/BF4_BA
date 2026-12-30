import fs from 'node:fs/promises';
import path from 'node:path';
import {randomUUID} from 'node:crypto';

export const protocolFlag='-Network.ProtocolVersion 4901';
const key=/^([ \t]*)-Network\.ProtocolVersion(?=[ \t=]|$)/i;

// Neither the V2 source nor the 0.8.6 template is required to carry this flag.
export function normalizeProtocol(text){
  const bom=text.startsWith('\uFEFF')?'\uFEFF':'';
  const body=text.slice(bom.length);
  const eol=body.match(/\r\n|\n|\r/)?.[0]??'\r\n';
  let found=false;
  const fixed=body.replace(/([^\r\n]+)(\r\n|\n|\r|$)/g,(row,line,end)=>{
    const match=line.match(key);
    if(!match)return row;
    const rest=line.slice(match[0].length);
    const comment=rest.match(/[ \t]*(?:;|#|\/\/).*$/)?.[0]??'';
    const value=rest.slice(0,rest.length-comment.length).trim().replace(/^=\s*/,'');
    // Do not silently discard a second launch option on the same line.
    if(/\s|^[-+][a-z]/i.test(value))throw Error('协议参数与其他内容写在同一行，请将每个启动参数单独写一行。');
    if(found)return comment?match[1]+comment.trimStart()+end:'';
    found=true;
    if(line.slice(0,line.length-comment.length).trim()===protocolFlag)return row;
    return match[1]+protocolFlag+(comment?' '+comment.trimStart():'')+end;
  });
  if(found)return bom+fixed;
  const separator=body&&!/[\r\n]$/.test(body)?eol:'';
  return bom+body+separator+protocolFlag+eol;
}

export async function ensureProtocol(root){
  const file=path.join(root,'runtime','GameServer','Scripts','Win32Game.cfg');
  try{
    const relative=path.relative(await fs.realpath(root),await fs.realpath(file));
    if(!(await fs.lstat(file)).isFile()||relative.toLowerCase()!==path.relative(root,file).toLowerCase())
      throw Error('请使用安装目录内的普通配置文件。');
    const bytes=await fs.readFile(file);
    const original=bytes.toString('utf8');
    if(!original.trim()||original.includes('\0')||!Buffer.from(original).equals(bytes))
      throw Error('配置文件为空或编码异常，请恢复完整的 UTF-8 配置。');
    const fixed=normalizeProtocol(original);
    if(fixed===original)return null;

    const id=randomUUID();
    const backup=path.join(root,'backups','protocol-'+new Date().toISOString().replace(/[:.]/g,'-')+'-'+id.slice(0,8),'Win32Game.cfg');
    const temp=file+'.'+id+'.tmp';
    await fs.mkdir(path.dirname(backup),{recursive:true});
    await fs.writeFile(backup,bytes,{flag:'wx'});
    try{
      await fs.writeFile(temp,fixed,{flag:'wx'});
      if(!(await fs.readFile(file)).equals(bytes))throw Error('配置在检查期间发生变化，请重试。');
      await fs.rename(temp,file);
    }finally{await fs.rm(temp,{force:true});}
    if(await fs.readFile(file,'utf8')!==fixed)throw Error('写入后复核失败，请检查文件权限。');
    return backup;
  }catch(error){
    throw Error('无法确认 '+protocolFlag+'，已取消开服。\n'+file+'\n'+error.message,{cause:error});
  }
}
