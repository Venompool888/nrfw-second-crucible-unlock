// Convert this take from the studio's reflected glTF space back into Unity
// joint-local transforms. No avatar meshes or game data enter the plugin.
import {NodeIO} from '@gltf-transform/core';
import fs from 'node:fs';
import path from 'node:path';
import assert from 'node:assert/strict';

const folder=process.argv[2];
assert(folder, 'Pass a studio export directory containing rin2.json and rin2.glb');
const {clip,timeline}=JSON.parse(fs.readFileSync(path.join(folder,'rin2.json')));
assert.equal(clip.name,'铁山靠');
assert.equal(clip.duration,12);
assert.equal(timeline.bounces.length,10);
const names=[
  ...[1,2,3,4].map(i=>'spineC1_mainJoint'+i+'_JNT'),
  'neckC1_base1_JNT','neckC1_base2_JNT','headC1_base1_JNT',
  ...['L','R'].flatMap(s=>['shoulder'+s+'1_base1_JNT',
    ...['leg','arm'].flatMap(l=>[1,2,3].map(i=>l+s+'1_mainJoint'+i+'_JNT'))])
];
const get=n=>clip.tracks.find(t=>t.name===n);
const slots=[get(names[0]+'.position'), ...names.map(n=>get(n+'.quaternion')),get('Basketball.position'),get('Basketball.quaternion')];
const scale=get('Basketball.scale');
assert.equal(scale.values[3],0);
assert.equal(scale.times.length,2);
const count=slots[0].times.length;
assert.equal(count,901);
for(const t of slots) {
  assert.deepEqual(t.times,slots[0].times);
  assert(t.times.every((s,i)=>Math.abs(s-12*i/(count-1))<1e-6));
  assert(t.values.every(Number.isFinite));
}
const parts=[];
function write(n){const bytes=Buffer.alloc(4);bytes.writeFloatLE(n);parts.push(bytes)}
parts.push(Buffer.from('TSK1'));
write(clip.duration);write(scale.times[1]);write(scale.values[0]);
const counts=Buffer.alloc(4);counts.writeUInt16LE(count);counts.writeUInt16LE(names.length,2);parts.push(counts);
for(const name of names){const ascii=Buffer.from(name);parts.push(Buffer.from([ascii.length]),ascii)}
for(let i=0;i<count;i++)for(const t of slots){
  const q=t.type==='quaternion', dim=q?4:3;
  const [x,y,z,w]=t.values.slice(i*dim,(i+1)*dim);
  if(q)assert(Math.abs(Math.hypot(x,y,z,w)-1)<1e-5);
  for(const v of q?[x,-y,-z,w]:[-x,y,z])write(v);
}
const glb=await new NodeIO().read(path.join(folder,'rin2.glb'));
const ball=glb.getRoot().listNodes().find(n=>n.getName()==='Basketball').getMesh().listPrimitives()[0];
const map=ball.getMaterial().getBaseColorTexture();
assert.equal(map.getMimeType(),'image/png');
const assets=path.join(import.meta.dirname,'Assets');
fs.writeFileSync(path.join(assets,'Basketball.png'),map.getImage());
fs.writeFileSync(path.join(assets,'TieShanKao.motion'),Buffer.concat(parts));
console.log(count,'samples,',names.length,'bones,',clip.duration,'s, ball exits at',scale.times[1]);
