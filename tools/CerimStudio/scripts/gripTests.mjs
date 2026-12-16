import assert from 'node:assert/strict';
import { Bone, Group, Vector3 } from 'three';
import { createWeaponRig, defaultAttachment } from '../web/weapon.ts';
import { autoLoadout, mountMode } from '../web/loadout.ts';
import * as contacts from '../web/grip.ts';

// Three's FileLoader dispatches a browser progress event even for in-memory data URIs.
if (!globalThis.ProgressEvent) globalThis.ProgressEvent = class extends Event {};
const gltf = (offset = 0) =>
  'data:model/gltf+json;base64,' +
  Buffer.from(
    JSON.stringify({
      asset: { version: '2.0' },
      scene: 0,
      scenes: [{ nodes: [0, 1] }],
      nodes: [
        { name: 'grab_location', translation: [0, 0, offset] },
        { name: 'tip', translation: [0, 0, offset + 1] },
      ],
    }),
  ).toString('base64');
function joint(parent, name, x, y, z) {
  const n = new Bone();
  n.name = name;
  n.position.set(x, y, z);
  parent.add(n);
  return n;
}
function fixture(reference = false, offset = 0) {
  const actor = new Group();
  actor.rotation.y = 0.73;
  actor.position.set(3, -1, 2);
  const palms = [];
  for (const sign of [-1, 1]) {
    const side = sign < 0 ? 'Right' : 'Left',
      letter = side[0];
    const wrist = joint(actor, reference ? side + 'Hand' : 'arm' + letter + '1_mainJoint3_JNT', 0, 0, 0);
    if (reference) {
      joint(wrist, side + 'HandMiddle1', -sign * 0.081, sign * 0.001, sign * 0.007);
      joint(wrist, side + 'HandThumb1', -sign * 0.016, sign * 0.027, sign * 0.026);
    } else {
      const mid = joint(wrist, 'middle' + letter + '1_base1_SKN', sign * 0.14337, sign * 0.03458, -sign * 0.00304);
      joint(mid, 'middle' + letter + '1_base2_SKN', sign * 0.065, 0, 0);
      if (sign > 0) joint(wrist, 'armL1_hand_weapon_socket', 0.1223, -0.0225, 0.0176);
      else joint(wrist, 'armR1_hand_weapon_socket', -0.1115, 0.4293, 0.3824);
    }
    const center = reference
      ? new Vector3(-sign * 0.07125, sign * 0.0049, sign * 0.00985)
      : new Vector3(sign * 0.1223, -sign * 0.0225, sign * 0.0176);
    wrist.position.copy(center).negate();
    palms.push({ wrist, center });
  }
  const rig = createWeaponRig(actor, reference);
  const grip = { pos: [0, 0, 0], rotation: [0, 0, 0], scale: [1, 1, 1] };
  const gear = {
    id: 'probe',
    mount: 'palm',
    rank: 0,
    match: 'Staff',
    url: gltf(offset),
    right: grip,
    left: grip,
    hand: 'right',
    shaft: [-0.96, 0.96],
  };
  const models = new Map([[gear.id, gear]]);
  const primary = defaultAttachment('probe', 'rightHand', 2);
  const ready = async () => {
    for (let i = 0; i < 100 && !actor.getObjectByName('tip'); i++) await new Promise((r) => setTimeout(r, 5));
    assert(actor.getObjectByName('tip'), 'test prop must load');
  };
  const point = (name) => actor.worldToLocal(actor.getObjectByName(name).getWorldPosition(new Vector3()));
  return { actor, rig, gear, models, primary, palms, ready, point };
}
function near(a, b, label) {
  const err = a.distanceTo(b);
  assert(err < 0.00015, label + ' error ' + (err * 1000).toFixed(2) + ' mm');
}

for (const ref of [false, true]) {
  for (const [side, mode] of ['rightHand', 'leftHand'].entries()) {
    const { rig, palms, primary, models, ready, point } = fixture(ref);
    primary.mode = mode;
    rig.setConfig({ models, primary });
    await ready();
    const { wrist, center } = palms[side];
    for (const angle of [0, 0.5, -1.1, 0]) {
      wrist.rotation.z = angle;
      rig.update(0.3);
      near(
        point('grab_location'),
        center.clone().applyQuaternion(wrist.quaternion).add(wrist.position),
        (ref ? 'reference' : 'player') + ' ' + mode,
      );
    }
    rig.dispose();
  }
}
console.log('PASS · two palm centers on both rigs / mirrored invalid socket / rotated wrist');
{
  const { rig, primary, models, ready, point } = fixture(false, 0.18);
  rig.setConfig({ models, primary });
  await ready();
  rig.update(0.1);
  near(point('grab_location'), new Vector3(), 'off-origin model');
  rig.dispose();
}
console.log('PASS · off-origin model grip');

// The same prop changes from two hands to one and then releases.
// A fixed wrist parent fails the two-hand span and airborne probes.
for (const ref of [false, true]) {
  const { rig, gear, primary, models, ready, point, palms } = fixture(ref);
  const grips = [
    {
      start: 0,
      end: 2,
      duration: 2,
      props: {
        Staff_A: [
          0, 0, 0, 1, 0, 0, -0.3, 0, 0, 0.3, 0, 0, 0, 1, 0, 0, 0.48, 0.5, 0, 0, 0, 0, 0, 1, 0, 0.5, 0, 0, 0.5, 0.6,
        ],
      },
    },
  ];
  const meta = { grips };
  assert.equal(mountMode(gear, false, grips), 'gripRight', 'changing model preserves contact mode');
  const a = autoLoadout({ charCode: 'TST', weapons: [gear] }, { companions: ['Staff_A'] }, meta, 2);
  rig.setConfig({ models, primary: a.primary, grips });
  await ready();
  const { wrist, center } = palms[1];
  const checkDual = () => {
    wrist.position.set(0, 0.6, 0).sub(center);
    rig.update(0);
    near(point('grab_location'), new Vector3(0, 0.3, 0), 'dual center');
    near(point('tip'), new Vector3(0, 1.3, 0), 'dual axis');
  };
  checkDual();
  wrist.position.set(0.5, 0, -0.48).sub(center);
  rig.update(1);
  near(point('grab_location'), new Vector3(0, 0, -0.48), 'slide to rear grip');
  wrist.position.set(0, 0, 0.6).sub(center);
  rig.update(2);
  near(point('grab_location'), new Vector3(0, -0.5, 0), 'release must not snap');
  checkDual();
  rig.setConfig({ models, primary, grips });
  rig.update(0);
  near(point('grab_location'), new Vector3(), 'manual override');
  rig.dispose();
}
console.log('PASS · dual axis / one hand sliding / detached prop / backwards seek / manual override');

{
  const { actor, rig, gear, primary, models, ready, point, palms } = fixture(false);
  const props = { Staff: [0, 0, 0, 1, -0.24, 0, 0.08, 0.5, 0.49, -0.13] };
  const grips = [{ start: 0, end: 2, duration: 2, props, retain: true }];
  primary.mode = 'gripRight';
  rig.setConfig({ models, primary, grips });
  await ready();
  rig.update(1);
  near(point('grab_location'), new Vector3(0, 0, -0.08), 'return to stance');
  const right = actor.getObjectByName('middleR1_base2_SKN');
  const left = actor.getObjectByName('middleL1_base2_SKN');
  const curled = () =>
    assert(right.rotation.z < -1.1 && Math.abs(left.rotation.z) < 1e-6, 'only holding hand must curl');
  curled();
  props.Staff = [0, 0, 0, 1, 0, 0, -0.2, 0, 0.15, 0.2];
  palms[1].wrist.position.y += 0.4;
  rig.update(0.5);
  const tip = point('tip'),
    p = point('grab_location');
  assert(p.clone().cross(tip.sub(p)).length() < 0.00015, 'partial second grip must preserve primary');
  assert(left.rotation.z < -0.5 && left.rotation.z > -0.9, 'second hand follows contact weight');
  props.Staff = [0, 0, 0, 1, -0.24, 0, 0.08, 0.5, 0.49, -0.13];
  grips[0] = contacts.makeGripSpan('Specialmove_Glaive_Throw', props, 2);
  rig.update(0.2);
  assert(Math.abs(right.rotation.z) < 1e-6 && Math.abs(left.rotation.z) < 1e-6, 'release fingers');
  grips[0] = contacts.makeGripSpan('Spinning_Bo_Miss', props, 2);
  rig.update(0.1);
  curled();
  rig.setConfig({ models });
  rig.update(0.1);
  assert(Math.abs(right.rotation.z) < 1e-6, 'clear fingers');
  assert.equal(contacts.makeGripSpan('Throw_Fwd', props, 2).retain, true);
  assert.equal(contacts.makeGripSpan('Specialmove_Sai_Low_Toss_Into', props, 2).retain, false);
  rig.dispose();
}
console.log('PASS · return to stance / partial span / finger curl, release and clear');

for (const ref of [true, false]) {
  const { rig, actor, gear, primary, models, ready, point } = fixture(ref);
  gear.right.pos = [0, 0, 0.12];
  gear.right.rotation = [Math.PI, 0, 0];
  if (!ref) {
    const a = actor.getObjectByName('armR1_hand_weapon_socket');
    const b = actor.getObjectByName('armL1_hand_weapon_socket');
    a.quaternion.fromArray([-0.6830127, 0.18301271, 0.18301271, 0.6830127]);
    b.quaternion.fromArray([-0.18301271, -0.6830127, -0.6830127, 0.18301271]);
  }
  for (const side of ['rightHand', 'leftHand']) {
    primary.mode = side;
    rig.setConfig({ models, primary });
    await ready();
    rig.update(1);
    near(point('grab_location'), new Vector3(), 'centered socket wins over display offset');
    const expected = ref ? new Vector3(0, 0, -1) : new Vector3(-0.5, 0, -Math.sqrt(0.75));
    near(point('tip'), expected.multiplyScalar(side === 'leftHand' ? -1 : 1), 'grip direction ' + side);
  }
  rig.dispose();
}
console.log('PASS · static grip axis / implicit mirrored offhand / no double offsets');

{
  const { actor, rig, gear, models, ready, palms } = fixture();
  const props = { Staff_L: [0, 0, 0, 1, 0.25, 0, 0, 0.3, 0, 0], Staff_R: [0, 0, 0, 1, 0.25, 0, 0, 0.3, 0, 0] };
  const grips = [contacts.makeGripSpan('Stance', props, 2)];
  const pair = autoLoadout({ charCode: 'TST', weapons: [gear] }, { companions: Object.keys(props) }, { grips }, 2);
  assert.equal(pair.primary.mode, 'gripRight');
  assert.equal(pair.secondary.mode, 'gripLeft');
  palms[1].wrist.position.x += 0.55;
  rig.setConfig({ models, ...pair, grips });
  await ready();
  rig.update(0.5);
  const points = actor
    .getObjectsByProperty('name', 'grab_location')
    .map((n) => actor.worldToLocal(n.getWorldPosition(new Vector3())));
  assert.equal(points.length, 2);
  assert(
    Math.abs(points[0].distanceTo(points[1]) - 0.55) < 0.00015,
    'paired channels must not both jump to the nearest wrist',
  );
  rig.dispose();
}
console.log('PASS · one model with two independent channels');
