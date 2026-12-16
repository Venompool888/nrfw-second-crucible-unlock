// Use the catalog meshes, replacing the display-only dummy joints with playerRig bindings.
// Never write anything under public/ or the site repository.
import { Document, NodeIO } from '@gltf-transform/core';
import { copyToDocument, unpartition } from '@gltf-transform/functions';
import { readFile, mkdir, writeFile, copyFile } from 'node:fs/promises';
import { strict as assert } from 'node:assert';
import { Quaternion, Matrix4, Vector3 } from 'three';

import { localConfig, catalogFile } from './config.mjs';
import { sampleMovement } from './graph.mjs';

const { catalogRoot } = localConfig('catalogRoot');
const asset = url => catalogFile(catalogRoot, url);
const dir = 'work';
const output = dir + '/runtime';
await mkdir(output, { recursive: true });
const actor = JSON.parse(await readFile(dir + '/wardrobe.json'));
const data = JSON.parse(await readFile(dir + '/bindings.json'));
const io = new NodeIO();
const doc = new Document();
const scene = doc.createScene(actor.name);
doc.getRoot().setDefaultScene(scene);
const rig = doc.createNode('playerRig');
scene.addChild(rig);
const nodes = new Map();
function joint(name) {
  const node = nodes.get(name);
  assert(node, '关节缺失 ' + name);
  return node;
}
for (const { name, parent, position, rotation, scale } of data.bones) {
  assert(!nodes.has(name), '重名关节 ' + name);
  const node = doc.createNode(name).setTranslation(position).setScale(scale)
    .setRotation(new Quaternion(...rotation).normalize().toArray());
  nodes.set(name, node);
  (parent ? joint(parent) : rig).addChild(node);
}
Object.values(data.joints).forEach(joint);

const base = await io.read(asset('/game-assets/models/enemies/' + data.baseFile));
let total = 0;
function attach(source, names) {
  const root = source.getRoot();
  for (const [name, parent] of Object.entries(data.chains)) {
    const part = root.listNodes().find(n => n.getName() === name);
    if (part) {
      const node = doc.createNode(name).setMatrix(part.getMatrix());
      joint(parent).addChild(node);
      nodes.set(name, node);
    }
  }
  for (const name of names) {
    if (data.masks[name] & data.elements) continue;
    if (name === 'teeth_MDL' && (data.armor & 8)) continue;
    if (name === 'eyes_MDL' && (data.armor & 4)) continue;
    const keep = data.visible[name];
    if (keep?.length === 0) continue;
    const input = root.listNodes().find(n => n.getMesh()?.getName() === name);
    assert(input, '缺少网格 ' + name);
    const original = input.getSkin();
    const slots = data.bindings[name] ?? original.listJoints().map(n => n.getName());
    assert.equal(slots.length, original.listJoints().length, name + ' 蒙皮槽数量不一致');
    const ibm = original.getInverseBindMatrices();
    const properties = copyToDocument(doc, source, [input.getMesh(), ibm]);
    const mesh = properties.get(input.getMesh());
    const skin = doc.createSkin(name).setInverseBindMatrices(properties.get(ibm));
    for (const [i, key] of slots.entries()) {
      const bone = joint(key);
      // Check and seat local hanging props in their bind pose. Their saved physics pose
      // can differ from their rest pose, and would otherwise leave a visible gap.
      const rest = new Matrix4().fromArray(ibm.getElement(i, [])).invert();
      if (data.chains[key]) {
        const parent = new Matrix4().fromArray(joint(data.chains[key]).getWorldMatrix());
        bone.setMatrix(parent.invert().multiply(rest).toArray());
      }
      const world = new Matrix4().fromArray(bone.getWorldMatrix());
      const error = new Vector3().setFromMatrixPosition(world).distanceTo(new Vector3().setFromMatrixPosition(rest));
      assert(error < .03, name + ' / ' + key + ' 绑定偏差 ' + error);
      skin.addJoint(bone);
    }
    if (keep) {
      const primitive = mesh.listPrimitives()[0];
      primitive.getIndices().setArray(Uint16Array.from(keep));
    }
    scene.addChild(doc.createNode(name).setMesh(mesh).setSkin(skin));
    total += slots.length;
  }
}
attach(base, ['body_MDL', 'head_MDL', 'eyes_MDL', 'teeth_MDL']);
const outfit = [];
for (const [slot, item] of Object.entries(actor.slots)) {
  const file = await io.read(asset(item.modelUrl));
  assert(file.getRoot().listNodes().some(n => n.getName() === item.prefabName));
  const names = file.getRoot().listMeshes().map(m => m.getName());
  assert(names.every(name => data.bindings[name]), '找不到 ' + item.nameZh + ' 的绑定');
  attach(file, names);
  await copyFile(asset(item.iconUrl), output + '/' + slot + '.png');
  outfit.push({ slot, label: item.nameZh });
}

// Existing shared-rig clips are preview references only. Copy rotation and pelvis motion,
// retaining the actual lengths from heroView even when a donor has translation keys.
const reference = await io.read(asset('/game-assets/models/enemies/npcAlliedSoldierHammer.glb'));
const graph = JSON.parse(await readFile(dir + '/movement.json'));
data.movement = Object.entries({idle:{},combatIdle:{combat:1},walk:{speed:1.5},run:{speed:6}})
  .map(([state,parameters]) => {
    const mix = sampleMovement(graph,parameters).base;
    const clip = Object.keys(mix).sort((a,b)=>mix[b]-mix[a])[0];
    return {state,clip};
  });
for (const { state } of data.movement) {
  const source = state === 'walk' || state === 'run' ? reference : base;
  const original = source.getRoot().listAnimations().find(a => a.getName() === state);
  if (!original) continue;
  const result = doc.createAnimation(state);
  const channels = original.listChannels().filter(ch => {
    const name = ch.getTargetNode().getName();
    return nodes.has(name) && !name.includes('socket') && (ch.getTargetPath() === 'rotation' ||
      (name === 'spineC1_mainJoint1_JNT' && ch.getTargetPath() === 'translation'));
  });
  const copies = copyToDocument(doc, source, channels.map(ch => ch.getSampler()));
  for (const ch of channels) {
    const sampler = copies.get(ch.getSampler());
    result.addSampler(sampler);
    result.addChannel(doc.createAnimationChannel().setTargetNode(joint(ch.getTargetNode().getName()))
      .setTargetPath(ch.getTargetPath()).setSampler(sampler));
  }
}
await doc.transform(unpartition());
await io.write(output + '/actor.glb', doc);
const summary = { name: actor.name, outfit, mapped: Object.keys(data.joints).length, source: data.source,
  transforms: data.bones.length, slots: total, states: data.states, movement: data.movement };
await writeFile(output + '/actor.json', JSON.stringify(summary, null, 2));
console.log('playerRig', doc.getRoot().listMeshes().map(m => m.getName()).join(', '), total, '个有效蒙皮槽');
