import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { Object3D, Quaternion, Vector3 } from 'three';
import { gripSolver, gripTrack, palmCenters } from '../web/grip.ts';
import { autoLoadout } from '../web/loadout.ts';
import { createWeaponRig, defaultAttachment } from '../web/weapon.ts';

function skeleton(nodes) {
  const byName = new Map(
    nodes.map((n) => {
      const bone = new Object3D();
      bone.name = n.name;
      bone.position.fromArray(n.translation ?? n.position ?? [0, 0, 0]);
      bone.quaternion.fromArray(n.rotation ?? [0, 0, 0, 1]);
      bone.scale.fromArray(n.scale ?? [1, 1, 1]);
      return [bone.name, bone];
    }),
  );
  for (const n of nodes) {
    const bone = byName.get(n.name);
    if (n.parent) byName.get(n.parent).add(bone);
    for (const child of n.children ?? []) bone.add(byName.get(nodes[child].name));
  }

  const root = new Object3D();
  for (const node of byName.values()) if (!node.parent) root.add(node);
  return { byName, root };
}

// Measure the posed skeleton independently of the grip solver. These
// offsets were measured from the two bind rigs, in metres. The right
// player socket contains a parked attachment, so use the left mirror.
export const probes = {
  JAD: ['Spinning_Bo_Miss', 0.07125, -0.0049, -0.00985],
  KIT: ['Stance', 0.07125, -0.0049, -0.00985],
  MIL: ['Stance', 0.07125, -0.0049, -0.00985],
  SIN: ['BackPunch_3', 0.07125, -0.0049, -0.00985],
  RAI: ['Specialmove_Staff_Push', 0.0933, 0.01205, -0.0237],
  SHA: ['Stance', 0.09585, 0.01205, -0.0247],
  SCO: ['BackPunch_2', 0.08975, 0.01135, -0.02255],
  SUB: ['FrontPunch_2', 0.08975, 0.01135, -0.02255],
};
export function checkContact(cat, move, meta, clip, nodes, reference) {
  const code = cat.charCode;
  const { byName } = skeleton(nodes);
  const channels = clip.tracks.flatMap((track) => {
    const [name, field] = track.name.split('.');
    const joint = byName.get(name);
    if (!joint) return [];
    const curve = track.InterpolantFactoryMethodLinear();
    return [(t) => joint[field].fromArray(curve.evaluate(t))];
  });
  assert(channels.length >= 21);
  const hands = (reference ? ['RightHand', 'LeftHand'] : ['armR1_mainJoint3_JNT', 'armL1_mainJoint3_JNT']).map(
    (n) => byName.get(n),
  );
  const right = new Vector3().fromArray(
    reference ? probes[code].slice(1) : [-0.12226011, 0.022480048, -0.017584343],
  );
  const anchors = [right, right.clone().negate()];
  const solve = gripSolver(byName, palmCenters(byName, reference), reference);
  const span = meta.grips[0];
  assert(span.retain);
  const { primary, secondary } = autoLoadout(cat, move, meta, clip.duration);
  let peak = 0,
    checks = 0,
    dual = 0;
  for (const slot of [primary, secondary].filter((v) => v.gearId)) {
    const gear = cat.weapons.find((w) => w.id === slot.gearId);
    const left = slot.mode === 'gripLeft';
    const data = gripTrack(span, gear, left);
    assert(data && slot.mode.startsWith('grip'), code);
    const marker = new Object3D();
    hands[+left].add(marker);
    const [lo, hi] = gear.shaft ?? [0, 0];
    for (let i = 0; i < move.frames; i++) {
      const t = (span.duration * i) / (move.frames - 1);
      for (const apply of channels) apply(t);
      marker.quaternion.identity();
      const weights = solve(marker, gear, cat.attachmentBones, span, data, t, 1);
      const errors = hands.map((hand, h) => {
        const p = marker.worldToLocal(hand.localToWorld(anchors[h].clone()));
        return Math.hypot(p.x, p.y, p.z - Math.max(lo, Math.min(hi, p.z)));
      });
      const both = weights.every((w) => w === 1);
      const d = gear.paired ? errors[+left] : both ? Math.max(...errors) : Math.min(...errors);
      assert(
        d < 0.00015,
        code + ' ' + (reference ? 'reference' : 'player') + ' f' + i + ' contact error ' + 1000 * d + 'mm',
      );
      if (both) dual++;
      peak = Math.max(peak, d);
      checks++;
    }
    marker.removeFromParent();
  }
  if (code === 'JAD') assert(dual >= 20, 'spinning staff must reach both palms');
  console.log('PASS · grip', code, reference ? 'reference' : 'player', {
    checks,
    dual,
    maxMm: +(peak * 1000).toFixed(4),
  });
}

// Validate the physical sockets in the local GLBs. Substitute a meshless
// origin marker after checking the full parent chain so no texture, shader
// or WebGL context is needed for the 2 x 2 mount checks.
if (!globalThis.ProgressEvent) globalThis.ProgressEvent = class extends Event {};
const marker =
  'data:model/gltf+json;base64,' +
  Buffer.from(
    JSON.stringify({
      asset: { version: '2.0' },
      scene: 0,
      scenes: [{ nodes: [0, 1] }],
      nodes: [{ name: 'grab_location' }, { name: 'testGripMarker' }],
    }),
  ).toString('base64');
export async function checkMounts(cat, routes, body, player) {
  const handheld = cat.weapons.filter((w) => w.mount === 'palm');
  if (!handheld.length) return 0;
  for (const url of new Set(handheld.flatMap((w) => [w.url, w.offhandUrl]).filter(Boolean))) {
    const b = readFileSync(routes.get(url)?.file ?? 'work/runtime' + url);
    const nodes = JSON.parse(b.subarray(20, 20 + b.readUInt32LE(12))).nodes;
    let n = nodes.find((v) => v.name === 'grab_location');
    assert(n, url + ' missing anchor');
    while (n) {
      assert(!n.matrix && Math.hypot(...(n.translation ?? [])) < 0.00001, url + ' offset grip');
      const i = nodes.indexOf(n);
      n = nodes.find((v) => v.children?.includes(i));
    }
  }
  const models = new Map(handheld.map((w) => [w.id, { ...w, url: marker, offhandUrl: w.offhandUrl && marker }]));
  let count = 0;
  for (const reference of [false, true]) {
    const { byName, root } = skeleton(reference ? body : player);
    const rig = createWeaponRig(root, reference);
    const centers = palmCenters(byName, reference);
    let point;
    for (const w of handheld)
      for (const [side, mode] of ['rightHand', 'leftHand'].entries()) {
        const name = (reference ? ['RightHand', 'LeftHand'] : ['armR1_mainJoint3_JNT', 'armL1_mainJoint3_JNT'])[
          side
        ];
        const wrist = byName.get(name);
        const primary = defaultAttachment(w.id, mode, 1);
        rig.setConfig({ models, primary, attachmentBones: cat.attachmentBones });
        if (!point) {
          for (let i = 0; i < 100 && !point; i++) {
            await new Promise((r) => setTimeout(r, 1));
            point = root.getObjectByName('testGripMarker');
          }
          assert(point, w.id + ' marker');
        }
        rig.update(0.5);
        const expected = wrist.localToWorld(centers[side].clone());
        assert(point.getWorldPosition(new Vector3()).distanceTo(expected) < 0.00015, w.id + ' ' + mode);
        assert(Math.abs(point.getWorldQuaternion(new Quaternion()).length() - 1) < 0.0001, w.id + ' rotation');
        count++;
      }
    rig.dispose();
  }
  return count;
}
