// A deliberately synthetic, articulated wooden figure. All measurements are
// in metres. Nodes have the same semantic roles as the solver's inputs.
import { Document, NodeIO } from '@gltf-transform/core';
import { SphereGeometry, CylinderGeometry } from 'three';
import { writeFile } from 'node:fs/promises';

const doc = new Document();
const scene = doc.createScene('Studio');
doc.getRoot().setDefaultScene(scene);
const buffer = doc.createBuffer();
const bones = [];
const materials = Object.entries({
  wood:[.66,.38,.16,1], light:[.87,.62,.32,1], hinge:[.07,.09,.09,1], teal:[.06,.29,.25,1],
}).reduce((out,[name,color]) => {
  out[name] = doc.createMaterial(name).setBaseColorFactor(color).setRoughnessFactor(.72);
  return out;
},{});
const cache = new Map();
function joint(parent,name,x=0,y=0,z=0) {
  const position=[x,y,z];
  const node=doc.createNode(name).setTranslation(position);
  bones.push({name, parent:parent?.getName() ?? null, position, rotation:[0,0,0,1], scale:[1,1,1]});
  (parent ?? scene).addChild(node);
  return node;
}
function part(node,color,scale,offset=[0,0,0],bar=false) {
  const id=color+(bar?'Bar':'Round');
  if(!cache.has(id)){
    const geo=bar ? new CylinderGeometry(.87,1,1,24) : new SphereGeometry(1,24,18);
    const accessor=(type,array)=>doc.createAccessor().setType(type).setBuffer(buffer).setArray(array);
    const prim=doc.createPrimitive().setMaterial(materials[color])
      .setIndices(accessor('SCALAR',geo.index.array))
      .setAttribute('POSITION',accessor('VEC3',geo.attributes.position.array))
      .setAttribute('NORMAL',accessor('VEC3',geo.attributes.normal.array));
    cache.set(id,doc.createMesh(id).addPrimitive(prim));
  }
  const n=doc.createNode().setMesh(cache.get(id)).setScale(scale).setTranslation(offset);
  node.addChild(n);
  return n;
}
const group=joint(null,'Skeleton_GRP');
const root=joint(group,'root_JNT');
const pelvis=joint(root,'spineC1_mainJoint1_JNT',0,.935);
part(pelvis,'teal',[.157,.105,.119]);
let spine=pelvis;
for(const [i,height] of [.129,.115,.116,.123].entries()){
  spine=joint(spine,'spineC1_mainJoint'+(i+2)+'_JNT',0,height);
  if(i===0) part(spine,'hinge',[.099,.094,.084]);
  if(i===1) part(spine,'wood',[.122,.123,.098]);
  if(i===2) {
    part(spine,'teal',[.198,.183,.123],[0,.015,0]);
    part(spine,'light',[.031,.047,.012],[0,.045,.121]);
  }
}
const neck=joint(spine,'neckC1_base1_JNT',0,.071);
part(neck,'hinge',[.059,.078,.06]);
const head=joint(joint(neck,'neckC1_base2_JNT',0,.048),'headC1_base1_JNT',0,.027);
part(head,'light',[.112,.151,.121],[0,.085,.015]);
part(head,'hinge',[.093,.029,.036],[0,.105,.105]);
for(const side of ['L','R']){
  const sign=side==='L'?1:-1;
  const collar=joint(spine,'shoulder'+side+'1_base1_JNT',sign*.064,-.038);
  const tip=joint(collar,'shoulder'+side+'1_base2_JNT',sign*.135);
  let arm=joint(tip,'arm'+side+'1_mainJoint1_JNT',sign*.023);
  for(const [i,len] of [.31,.26].entries()){
    const radius=i===0?.059:.05;
    part(arm,'hinge',[radius,radius,radius]);
    part(arm,'wood',[radius,len-.045,radius],[sign*len/2,0,0],true)
      .setRotation([0,0,-sign*Math.SQRT1_2,Math.SQRT1_2]);
    arm=joint(arm,'arm'+side+'1_mainJoint'+(i+2)+'_JNT',sign*len);
  }
  part(arm,'hinge',[.04,.04,.04]);
  part(arm,'light',[.093,.037,.053],[sign*.081,0,0]);
  joint(arm,'arm'+side+'1_mainJoint4_JNT',sign*.15);
  for(const digit of ['index','pinky']) joint(arm,digit+side+'1_base1_SKN',sign*.084,0,digit==='index'?.03:-.03);
  let leg=joint(pelvis,'leg'+side+'1_mainJoint1_JNT',sign*.10);
  for(const [i,len] of [.432,.423].entries()){
    const radius=i===0?.081:.062;
    part(leg,'hinge',[radius,radius,radius]);
    part(leg,'wood',[radius,len-.053,radius],[0,-len/2,0],true);
    leg=joint(leg,'leg'+side+'1_mainJoint'+(i+2)+'_JNT',0,-len);
  }
  part(leg,'hinge',[.045,.045,.045]);
  part(leg,'teal',[.074,.059,.135],[0,-.02,.064]);
  joint(leg,'foot'+side+'1_heelJoint_JNT',0,-.08,-.052);
  joint(leg,'foot'+side+'1_tipJoint_JNT',0,-.08,.19);
}
await new NodeIO().write('work/runtime/actor.glb',doc);
await writeFile('work/bindings.json',JSON.stringify({bones,bindings:{},masks:{},elements:0}));
await writeFile('work/runtime/actor.json',JSON.stringify({
  name:'木偶',demo:true,source:'演播室示范骨架',transforms:bones.length,mapped:21,slots:0,outfit:[],
}));
console.log('已生成示范骨架，无需角色存档。');
