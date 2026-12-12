import {
  AnimationClip, Matrix4, Object3D, Quaternion, QuaternionKeyframeTrack, Vector3, VectorKeyframeTrack,
} from 'three';

// Anatomical left is camera-right when facing forward. Coordinates are +Y up, +Z towards the lens.
export type Point = [number, number, number, number]; // x, y, z, visibility
export type Pose = { time: number; points: Point[]; travel: number; lift?: number; contact?: number[] };
export type Settings = { smooth: number; mirror: boolean; travel: boolean; plant: boolean };
export const defaults: Settings = { smooth: 2, mirror: false, travel: true, plant: true };
export const pelvis = 'spineC1_mainJoint1_JNT';
const sides = ['L', 'R'] as const;
const V = (x = 0, y = 0, z = 0) => new Vector3(x, y, z);
const Q = () => new Quaternion();
const mid = (a: Vector3, b: Vector3) => a.clone().lerp(b, .5);
const delta = (a: Vector3, b: Vector3) => b.clone().sub(a);
const unit = (v: Vector3, fallback: Vector3) => v.lengthSq() > 1e-8 ? v.normalize() : fallback.clone().normalize();
const world = (n: Object3D) => n.getWorldPosition(V());
const rotation = (n: Object3D) => n.getWorldQuaternion(Q());
const clamp = (x: number, low: number, high: number) => Math.min(high, Math.max(low, x));

function orientation(across: Vector3, up: Vector3, fallback: Quaternion) {
  const z = V().crossVectors(across, up);
  if (z.lengthSq() < 1e-7) return fallback.clone();
  const x = across.normalize();
  const y = V().crossVectors(z.normalize(), x);
  return Q().setFromRotationMatrix(new Matrix4().makeBasis(x, y, z));
}

// Zero-phase filter, calculated before playback. Occluded joints interpolate in time
// between reliable samples, so replay and arbitrary scrubbing give the same poses.
function filter(input: Pose[], settings: Settings) {
  if (input.length < 2 || input.some((f, i) => f.points.length !== 33 || !Number.isFinite(f.time) ||
    f.time < 0 || (i > 0 && input[i - 1].time >= f.time) || !Number.isFinite(f.travel) ||
    f.points.some(p => p.length !== 4 || !p.every(Number.isFinite)))) throw new Error('动作关键点无效');
  const frames = input.map(f => ({
    time: f.time, travel: f.travel * (settings.mirror ? -1 : 1),
    points: f.points.map((_, i) => {
      const other = i === 0 ? 0 : i <= 6 ? (i <= 3 ? i + 3 : i - 3) : i % 2 ? i + 1 : i - 1;
      const [x, y, z, confidence] = f.points[settings.mirror ? other : i];
      return { p: V(settings.mirror ? -x : x, y, z), confidence };
    }),
  }));
  for (let j = 0; j < 33; j++) {
    let before = -1;
    for (let i = 0; i <= frames.length; i++) {
      if (i < frames.length && frames[i].points[j].confidence < .42) continue;
      if (i > before + 1) {
        if (before < 0 && i === frames.length) {
          if ([11, 12, 13, 14, 15, 16, 23, 24, 25, 26, 27, 28].includes(j))
            throw new Error('看不清完整四肢，请使用全身入镜的单人视频');
          // Fingers, face or feet occluded for the whole take: use neutral end effectors.
          const parent = j < 11 ? 0 : j < 23 ? (j % 2 ? 15 : 16) : (j % 2 ? 27 : 28);
          for (const f of frames) f.points[j].p.copy(f.points[parent].p);
          continue;
        }
        const a = frames[before < 0 ? i : before], b = frames[i] ?? a;
        for (let k = before + 1; k < i; k++) {
          const t = a === b ? 0 : (frames[k].time - a.time) / (b.time - a.time);
          frames[k].points[j].p.lerpVectors(a.points[j].p, b.points[j].p, t);
        }
      }
      before = i;
    }
  }
  const radius = settings.smooth;
  return frames.map((f, i) => {
    const points = f.points.map(() => V());
    const contact = [0, 0];
    let sum = 0, travel = 0, lift = 0;
    for (let k = Math.max(i - radius, 0); k <= Math.min(i + radius, frames.length - 1); k++) {
      const w = radius + 1 - Math.abs(k - i);
      sum += w;
      travel += frames[k].travel * w;
      lift += (input[k].lift ?? 0) * w;
      for (const side of [0, 1]) contact[side] += (input[k].contact?.[settings.mirror ? 1 - side : side] ?? 0) * w;
      frames[k].points.forEach(({ p }, j) => points[j].addScaledVector(p, w));
    }
    return { time: f.time, travel: travel / sum, lift: lift / sum, contact: contact.map(c => c / sum),
      points: points.map(p => p.divideScalar(sum)) };
  });
}

// Two-link analytic IK for elbows and knees, preserving both segment lengths.
export function bendPoint(hip: Vector3, wanted: Vector3, guide: Vector3, a: number, b: number, front: Vector3) {
  const reach = delta(hip, wanted);
  const length = clamp(reach.length(), Math.abs(a - b) + .0001, a + b - .0001);
  const dir = unit(reach, V(0, -1));
  const along = (a * a - b * b + length * length) / (2 * length);
  const pole = delta(hip, guide);
  pole.addScaledVector(dir, -pole.dot(dir));
  if (pole.lengthSq() < .0004) pole.copy(front).addScaledVector(dir, -front.dot(dir));
  return hip.clone().addScaledVector(dir, along)
    .addScaledVector(unit(pole, front), Math.sqrt(Math.max(0, a * a - along * along)));
}

export function playerSolver(actor: Object3D) {
  const rig = actor.getObjectByName('Skeleton_GRP')!.clone(true);
  const parts = new Map<string, Object3D>();
  rig.traverse(node => parts.set(node.name, node));
  const get = (name: string) => {
    const node = parts.get(name);
    if (!node) throw new Error('缺少 playerRig 关节 ' + name);
    return node;
  };
  const hip = get(pelvis);
  const restPos = hip.position.clone();
  const bind = new Map<Object3D, Quaternion>();
  const tracks = new Map<Object3D, number[]>();
  rig.traverse(node => bind.set(node, rotation(node)));
  function turn(node: Object3D, target: Quaternion) {
    if (!tracks.has(node)) tracks.set(node, []);
    node.quaternion.copy(rotation(node.parent!).invert().multiply(target)).normalize();
  }
  function orient(node: Object3D, offset: Quaternion) {
    turn(node, offset.clone().multiply(bind.get(node)!));
  }
  function aim(node: Object3D, end: Object3D, direction: Vector3, basis: Quaternion) {
    const q = basis.clone().multiply(bind.get(node)!);
    const from = end.position.clone().normalize().applyQuaternion(q);
    turn(node, Q().setFromUnitVectors(from, unit(direction, from)).multiply(q));
  }
  const positions: number[] = [];
  function sample() {
    positions.push(...hip.position.toArray());
    for (const [node, keys] of tracks) {
      const q = node.quaternion;
      const sign = keys.length && Q().fromArray(keys, keys.length - 4).dot(q) < 0 ? -1 : 1;
      keys.push(q.x * sign, q.y * sign, q.z * sign, q.w * sign);
    }
  }
  function bake(title: string, stamps: number[]) {
    return new AnimationClip(title, -1, [
      new VectorKeyframeTrack(pelvis + '.position', stamps, positions),
      ...Array.from(tracks, ([node, values]) => new QuaternionKeyframeTrack(node.name + '.quaternion', stamps, values)),
    ]);
  }
  return { get, hip, turn, orient, aim, bind, restPos, sample, bake };
}

export function retarget(actor: Object3D, source: Pose[], settings: Settings, title: string) {
  const frames = filter(source, settings);
  const { get, hip, turn, orient, aim, bind, restPos, sample, bake } = playerSolver(actor);
  const anchors = new Map<string, Vector3>();
  const torsoLen = mid(world(get('armL1_mainJoint1_JNT')), world(get('armR1_mainJoint1_JNT'))).distanceTo(world(hip));
  const lengths = frames.map(({ points: p }) => mid(p[11], p[12]).distanceTo(mid(p[23], p[24]))).sort((a,b) => a - b);
  const scale = torsoLen / Math.max(.15, lengths[Math.floor(lengths.length / 2)]);
  for (const frame of frames) {
    const p = frame.points;
    const up = delta(mid(p[23], p[24]), mid(p[11], p[12]));
    const body = orientation(delta(p[24], p[23]), up, Q());
    const chest = orientation(delta(p[12], p[11]), up, body);
    const front = V(0, 0, 1).applyQuaternion(body);
    hip.position.copy(restPos);
    if (settings.travel) hip.position.x += (frame.travel - frames[0].travel) * torsoLen;
    orient(hip, body);
    for (let i = 2; i <= 4; i++) orient(get('spineC1_mainJoint' + i + '_JNT'), body.clone().slerp(chest, (i - 1) / 3));
    const ear = delta(p[8], p[7]);
    const gaze = delta(mid(p[7], p[8]), p[0]);
    const head = orientation(ear, V().crossVectors(gaze, ear), chest);
    orient(get('neckC1_base1_JNT'), chest.clone().slerp(head, .32));
    orient(get('neckC1_base2_JNT'), chest.clone().slerp(head, .65));
    orient(get('headC1_base1_JNT'), head);

    // Preserve hand contact in torso space instead of extrapolating long forearms
    // through one another. Fade back to direction-only transfer for free reaches.
    const separation = delta(p[16], p[15]).multiplyScalar(scale);
    const together = clamp((.39 - separation.length()) / .19, 0, 1);
    const shoulderCenter = mid(world(get('shoulderL1_base2_JNT')), world(get('shoulderR1_base2_JNT')));
    const hands = shoulderCenter.addScaledVector(delta(mid(p[11], p[12]), mid(p[15], p[16])), scale);
    const across = V(1, 0, 0).applyQuaternion(chest);
    if (separation.dot(across) >= -.04 && together > 0)
      separation.addScaledVector(across, Math.max(0, .15 - separation.dot(across)));

    let ground = Infinity;
    const legs = sides.map((side, i) => {
      const arm = (n: number) => get('arm' + side + '1_mainJoint' + n + '_JNT');
      const leg = (n: number) => get('leg' + side + '1_mainJoint' + n + '_JNT');
      const upper = delta(p[11 + i], p[13 + i]);
      const lower = delta(p[13 + i], p[15 + i]);
      const elevation = clamp(upper.clone().normalize().dot(V(0, 1).applyQuaternion(chest)) + .25, 0, 1);
      orient(get('shoulder' + side + '1_base1_JNT'),
        chest.clone().multiply(Q().setFromAxisAngle(V(0, 0, 1), (i ? -1 : 1) * .4 * elevation)));
      if (together > 0) {
        const base = world(arm(1)), a = arm(2).position.length(), b = arm(3).position.length();
        const guide = base.clone().addScaledVector(upper.normalize(), a);
        const wanted = guide.clone().addScaledVector(lower.normalize(), b)
          .lerp(hands.clone().addScaledVector(separation, i ? -.5 : .5), together);
        const elbow = bendPoint(base, wanted, guide, a, b, V(0, -1, 0));
        upper.copy(delta(base, elbow));
        lower.copy(delta(elbow, wanted));
      }
      aim(arm(1), arm(2), upper, chest);
      const swing = rotation(arm(1)).multiply(bind.get(arm(1))!.clone().invert());
      aim(arm(2), arm(3), lower, swing);
      const forearm = rotation(arm(2)).multiply(bind.get(arm(2))!.clone().invert());
      const hand = delta(p[15 + i], mid(p[17 + i], p[19 + i]));
      aim(arm(3), arm(4), hand.length() < .025 ? lower : hand, forearm);
      // The pinky/index line gives a second axis for wrist roll. Keep the
      // original orientation when the fingertips coincide or are occluded.
      const axis = delta(world(arm(3)), world(arm(4))).normalize();
      const acrossHand = delta(world(get('pinky' + side + '1_base1_SKN')), world(get('index' + side + '1_base1_SKN'))).projectOnPlane(axis);
      const fingers = delta(p[17 + i], p[19 + i]).projectOnPlane(axis);
      if (fingers.lengthSq() > .0004) {
        const roll = Math.atan2(V().crossVectors(acrossHand, fingers).dot(axis), acrossHand.dot(fingers));
        turn(arm(3), Q().setFromAxisAngle(axis, clamp(roll, -1.4, 1.4)).multiply(rotation(arm(3))));
      }

      const thigh = leg(1), shin = leg(2), ankle = leg(3);
      const a = shin.position.length(), b = ankle.position.length();
      const start = world(thigh);
      const guide = start.clone().addScaledVector(unit(delta(p[23 + i], p[25 + i]), V(0, -1)), a);
      const target = guide.clone().addScaledVector(unit(delta(p[25 + i], p[27 + i]), V(0, -1)), b);
      const heel = get('foot' + side + '1_heelJoint_JNT'), toe = get('foot' + side + '1_tipJoint_JNT');
      const foot = delta(p[29 + i], p[31 + i]);
      const toeDir = unit(foot, front);
      const sole = Q().setFromUnitVectors(front, toeDir).multiply(body);
      // A stationary heel is stronger evidence of flat support than monocular
      // toe depth. Remove camera pitch while retaining the direction of the boot.
      const support = settings.plant ? frame.contact[i] : 0;
      const flat = V(toeDir.x, 0, toeDir.z);
      sole.slerp(Q().setFromAxisAngle(V(0,1), Math.atan2(flat.x, flat.z)), support);
      const clearance = Math.max(.05, -heel.position.clone().applyQuaternion(sole).y,
        -V(0, -.069, .2).applyQuaternion(sole).y);
      const height = target.y - clearance;
      ground = Math.min(ground, height);
      return { side, thigh, shin, ankle, a, b, guide, target, height, sole, heel, toe, support, clearance };
    });
    hip.position.y -= ground;
    const offset = V();
    let locked = 0;
    for (const { side, guide, target, height, support, clearance } of legs) {
      target.y -= ground;
      guide.y -= ground;
      if (settings.plant && frame.lift < .01 && (height - ground < .045 || (support > .65 && height - ground < .15))) {
        target.y += (clearance - target.y) * support;
        const anchor = anchors.get(side);
        if (anchor && anchor.distanceTo(target) < .095 + .44 * support) {
          offset.addScaledVector(delta(target, anchor), support);
          locked += support;
          target.copy(anchor);
        }
        else anchors.set(side, target.clone());
      } else anchors.delete(side);
    }
    // Hip depth follows planted ankles through a squat. Free legs follow the
    // same translation so that the change does not shorten the other stride.
    offset.setY(0).divideScalar(Math.max(1, locked));
    hip.position.add(offset);
    for (const { side, thigh, shin, ankle, a, b, guide, target, sole } of legs) {
      guide.add(offset);
      if (!anchors.has(side)) target.add(offset);
      const start = world(thigh);
      const bend = bendPoint(start, target, guide, a, b, front);
      aim(thigh, shin, delta(start, bend), body);
      aim(shin, ankle, delta(bend, target), body);
      orient(ankle, sole);
    }
    // Correct tiny residuals from reach limits and toe pitch with actual rig markers.
    hip.position.y += .002 + frame.lift * torsoLen - Math.min(...legs.flatMap(({ heel, toe }) => [world(heel).y, world(toe).y]));
    sample();
  }
  return bake(title, frames.map(f => f.time));
}
