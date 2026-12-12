// Import only the named resources the viewer needs. Never serve a source directory.
import { access, copyFile, mkdir, readFile, rename, rm, mkdtemp } from 'node:fs/promises';
import { existsSync } from 'node:fs';
import { resolve, join } from 'node:path';

const arg=process.argv[2];
if (!arg) throw new Error('请提供原演播室包含 bindings.json 和 runtime 的目录。');
const src=resolve(arg);
if (src===resolve('work')) throw new Error('请指定另一个工作目录。');
const json=async path=>JSON.parse(await readFile(path,'utf8'));
const actor=await json(join(src,'runtime/actor.json'));
const rig=await json(join(src,'bindings.json'));
if (!rig.bones?.some(b=>b.name==='Skeleton_GRP') || !actor.name || !Array.isArray(actor.outfit))
  throw new Error('导入目录缺少演播室骨架。');
const files=['bindings.json','runtime/actor.json','runtime/actor.glb'];
if (!actor.demo) files.push('movement.json');
for(const item of actor.outfit){
  if(!['helmet','body','gloves','pants'].includes(item.slot)) throw new Error('未知装备槽');
  files.push('runtime/'+item.slot+'.png');
}
if (existsSync('work/runtime/actor.json') && !(await json('work/runtime/actor.json')).demo)
  throw new Error('本机已有自定义角色，请先将 work 目录移到其他位置备份。');
if (existsSync('work/runtime/performance.json'))
  throw new Error('请先将本机预载动作另存后再导入。');
for(const file of ['runtime/performance.json','runtime/pose_landmarker_full.task']){
  if (existsSync(join(src,file))) files.push(file);
}
// Only copy sound names used by the studio, never a complete game audio directory.
const sounds=['lift','double','light','low','short','turn','return','toss','catch','gather',
  'hitClosed1','hitClosed2','hitClosed3','hitClosed4','release','inhale','exhale','ball1','ball2','ball3','ball4'];
for (const key of sounds) {
  const file='runtime/sound/'+key+'.wav';
  if(existsSync(join(src,file))) files.push(file);
}
for(const file of files) await access(join(src,file));
await mkdir('work',{recursive:true});
const staging=await mkdtemp('work/import-');
try{
  await mkdir(join(staging,'runtime/sound'),{recursive:true});
  for(const file of files) await copyFile(join(src,file),join(staging,file));
  await mkdir('work/runtime/sound',{recursive:true});
  for(const file of files) await rename(join(staging,file),join('work',file));
}finally{
  await rm(staging,{recursive:true,force:true});
}
if (files.includes('runtime/pose_landmarker_full.task')) await import('./prepare.mjs');
console.log('已导入 '+files.length+' 个本机文件。');
