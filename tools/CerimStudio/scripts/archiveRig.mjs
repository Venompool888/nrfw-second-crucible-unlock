// Adapter for already prepared glTF archives. Sample the source in world space
// and use the same rest-pose convention as CerimRetargeter. No file output.
import { NodeIO } from '@gltf-transform/core';
import { Quaternion, Vector3, QuaternionKeyframeTrack, VectorKeyframeTrack } from 'three';
import { readFile } from 'node:fs/promises';

const joints = [
  ['spineC1_mainJoint1_JNT', 'Hips'],
  ['spineC1_mainJoint2_JNT', 'Spine'],
  ['spineC1_mainJoint3_JNT', 'Spine1'],
  ['spineC1_mainJoint4_JNT', 'Spine2', 'Spine3'],
  ['neckC1_base1_JNT', 'Neck'],
  ['neckC1_base2_JNT', 'Neck1'],
  ['headC1_base1_JNT', 'Head'],
  ...['Left', 'Right'].flatMap((side) => [
    ['shoulder' + side[0] + '1_base1_JNT', side + 'Shoulder'],
    ...['Arm', 'ForeArm', 'Hand', 'UpLeg', 'Leg', 'Foot'].map((name, i) => [
      (i < 3 ? 'arm' : 'leg') + side[0] + '1_mainJoint' + ((i % 3) + 1) + '_JNT',
      side + name,
      i % 3 < 2 ? side + name + 'Roll' : undefined,
    ]),
  ]),
];

function pose(nodes, required) {
  const byName = new Map(nodes.map((n) => [n.name, n]));
  const ordered = new Map();
  const visiting = new Set();
  function add(name) {
    if (ordered.has(name)) return ordered.get(name);
    const n = byName.get(name);
    if (!n || visiting.has(name)) throw Error('Invalid rig or missing joint: ' + name);
    visiting.add(name);
    const parent = n.parent ? add(n.parent) : undefined;
    const local = new Quaternion().fromArray(n.rotation ?? [0, 0, 0, 1]).normalize();
    const offset = new Vector3().fromArray(n.position ?? [0, 0, 0]);
    const rotation = parent ? parent.rotation.clone().multiply(local) : local.clone();
    const position = parent ? offset.clone().applyQuaternion(parent.rotation).add(parent.position) : offset.clone();
    const joint = {
      name,
      parent,
      offset,
      local,
      rotation,
      position,
      rest: rotation.clone(),
      restPos: position.clone(),
    };
    visiting.delete(name);
    ordered.set(name, joint);
    return joint;
  }
  required.forEach(add);
  return ordered;
}

function velocityPeaks(speeds, times) {
  const peaks = [];
  for (let i = 1; i < speeds.length - 1; i++) {
    if (speeds[i] < 3.5 || speeds[i] < speeds[i - 1] || speeds[i] < speeds[i + 1]) continue;
    const last = peaks.at(-1);
    if (last !== undefined && times[i] - times[last] < 0.14) {
      if (speeds[i] > speeds[last]) peaks[peaks.length - 1] = i;
    } else peaks.push(i);
  }
  return peaks
    .sort((a, b) => speeds[b] - speeds[a])
    .slice(0, 4)
    .sort((a, b) => a - b)
    .map((i) => times[i]);
}

function rigPose(body, bindings) {
  const parents = new Map();
  for (const node of body.nodes) for (const i of node.children ?? []) parents.set(i, node.name);
  const nodes = body.nodes.map((n, i) => ({ ...n, position: n.translation, parent: parents.get(i) }));
  const names = new Set(nodes.map((n) => n.name));
  const targets = new Map(joints.map(([target, src, roll]) => [target, names.has(roll) ? roll : src]));
  const source = pose(nodes, [...targets.values(), 'LeftFoot', 'RightFoot', 'LeftHand', 'RightHand']);
  const player = pose(bindings.bones, [...targets.keys()]);
  const srcHips = source.get('Hips'),
    hips = player.get(joints[0][0]);
  const scale = hips.restPos.y / Math.max(0.1, srcHips.restPos.y);
  for (const j of player.values()) {
    const bone = targets.get(j.name);
    if (!bone) continue;
    j.source = source.get(bone);
    const ref = j.rest.clone();
    if (/^arm[LR]/.test(j.name)) {
      ref.premultiply(
        new Quaternion().setFromAxisAngle(new Vector3(0, 0, 1), ((j.name[3] === 'L' ? 17 : -17) * Math.PI) / 180),
      );
    }
    j.relative = j.source.rest.clone().invert().multiply(ref);
  }
  return { source, player, targets, srcHips, hips, scale };
}

// Invert the same basis change used to retarget a joint. A prop expressed
// in the original joint's coordinates then follows its Cerim counterpart.
export function attachmentBones(body, bindings) {
  const { player } = rigPose(body, bindings);
  const map = {};
  for (const [target, source, roll] of joints) {
    const j = player.get(target);
    map[source] = { target, rotation: j.relative.clone().invert().toArray() };
    if (roll) map[roll] = map[source];
  }
  return map;
}

export async function archiveReader(path, body, bindings) {
  // readBinary intentionally disallows external buffers and network requests.
  const doc = await new NodeIO().readBinary(await readFile(path));
  const animations = new Map(
    doc
      .getRoot()
      .listAnimations()
      .map((a) => [a.getName(), a]),
  );
  const { source, player, targets, srcHips, hips, scale } = rigPose(body, bindings);
  return (code, info) => {
    const animation = animations.get(info.name);
    if (!animation) throw Error('Unknown clip');
    const curves = new Map();
    for (const channel of animation.listChannels()) {
      const bone = channel.getTargetNode().getName(),
        prop = channel.getTargetPath();
      if ((!source.has(bone) && bone !== 'position_locator') || !['translation', 'rotation'].includes(prop)) continue;
      const s = channel.getSampler();
      if (s.getInterpolation() !== 'LINEAR') throw Error('Unsupported interpolation');
      const Track = prop === 'rotation' ? QuaternionKeyframeTrack : VectorKeyframeTrack;
      const track = new Track(bone, s.getInput().getArray(), s.getOutput().getArray());
      curves.set(bone + '.' + prop, track.InterpolantFactoryMethodLinear());
    }
    const { frames, duration, fps } = info;
    const times = Array.from({ length: frames }, (_, i) => (i * duration) / (frames - 1));
    const locator = curves.get('position_locator.translation');
    const origin = new Vector3().fromArray(locator?.evaluate(0) ?? [0, 0, 0]);
    const pos = new Vector3(),
      delta = new Vector3(),
      rot = new Quaternion(),
      local = new Quaternion();
    const positions = [],
      travel = [],
      speeds = [];
    const limbs = ['LeftHand', 'RightHand', 'LeftFoot', 'RightFoot'].map((n) => source.get(n));
    const previous = limbs.map(() => new Vector3());
    const channels = [...source.values()].map((j) => [
      j,
      curves.get(j.name + '.rotation'),
      curves.get(j.name + '.translation'),
    ]);
    const rotations = new Map([...targets.keys()].map((name) => [name, []]));
    let maxDisplacement = 0,
      maxHipsLiftY = 0;
    for (const [i, t] of times.entries()) {
      delta.fromArray(locator?.evaluate(t) ?? [0, 0, 0]);
      travel.push(delta.x - origin.x, 0, delta.z - origin.z);
      maxDisplacement = Math.max(maxDisplacement, Math.hypot(delta.x - origin.x, delta.z - origin.z));
      for (const [j, q, p] of channels) {
        if (q) j.rotation.fromArray(q.evaluate(t)).normalize();
        else j.rotation.copy(j.local);
        if (p) j.position.fromArray(p.evaluate(t));
        else j.position.copy(j.offset);
        if (j === srcHips) {
          j.position.x -= delta.x;
          j.position.z -= delta.z;
        }
        if (j.parent) {
          j.rotation.premultiply(j.parent.rotation);
          j.position.applyQuaternion(j.parent.rotation).add(j.parent.position);
        }
      }
      maxHipsLiftY = Math.max(maxHipsLiftY, srcHips.position.y - srcHips.restPos.y);
      pos.copy(srcHips.position).sub(srcHips.restPos).multiplyScalar(scale).add(hips.offset);
      positions.push(pos.x, pos.y, pos.z);
      let speed = 0;
      for (let k = 0; k < limbs.length; k++) {
        const point = limbs[k].position;
        if (i) speed = Math.max(speed, point.distanceTo(previous[k]) / (t - times[i - 1]));
        previous[k].copy(point);
      }
      speeds.push(speed);
      for (const j of player.values()) {
        if (!j.source) {
          j.rotation.copy(j.local);
          if (j.parent) j.rotation.premultiply(j.parent.rotation);
          continue;
        }
        j.rotation.copy(j.source.rotation).multiply(j.relative).normalize();
        local.copy(j.rotation);
        if (j.parent) local.premultiply(rot.copy(j.parent.rotation).invert());
        const out = rotations.get(j.name);
        const sign = i && rot.fromArray(out, out.length - 4).dot(local) < 0 ? -1 : 1;
        out.push(sign * local.x, sign * local.y, sign * local.z, sign * local.w);
      }
    }
    const tracks = [
      { name: hips.name + '.position', type: 'vector', times, values: positions },
      ...Array.from(rotations, ([name, values]) => ({ name: name + '.quaternion', type: 'quaternion', times, values })),
    ];
    return {
      format: 'cerim.motion/1',
      clip: { name: info.id, duration, tracks },
      mk11: {
        char: code,
        sourceAnim: info.sourceAnim,
        category: info.category,
        fps,
        frames,
        peaks: velocityPeaks(speeds, times),
        rootDisplacementZ: travel.at(-1),
        maxDisplacement,
        maxHipsLiftY,
        rootMotion: { times, positions: travel },
      },
    };
  };
}
