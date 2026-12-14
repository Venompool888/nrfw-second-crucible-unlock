import {
  AnimationClip, InterpolateDiscrete, MathUtils, Matrix4, Object3D, Quaternion,
  QuaternionKeyframeTrack, Vector3, VectorKeyframeTrack,
} from 'three';
import { ballName } from './basketball.ts';
import { bendPoint, playerSolver } from './motion.ts';

type Transform = { position: number[]; quaternion: number[] };
type Ball = Transform & { visible: boolean; floorContact: boolean };
type Frame = { time: number; frame: number; sourceFrame: number; bones: Record<string,Transform>; basketball: Ball };
type BallFrame = Ball & Pick<Frame, 'time'|'frame'|'sourceFrame'>;
type Path<T = Frame> = {
  version: number; fps: number; durationSeconds: number; sampleCount: number;
  coordinates: { unit: string; y: string; z: string; quaternionOrder: string; groundY: number };
  basketball: { radius: number; hideAtTime: number }; frames: T[];
  chapters: { time: number; name: string }[];
};
export type Timing = { fps: number; chapters: Path['chapters']; bounces: number[] };
const info = new WeakMap<AnimationClip, Timing>();
export const timingOf = (clip?: AnimationClip) => clip ? info.get(clip) : undefined;
export function tag(clip: AnimationClip, timeline?: Timing) {
  if (timeline) {
    const valid = (t: number) => Number.isFinite(t) && t >= 0 && t <= clip.duration + .0001;
    if (!Number.isFinite(timeline.fps) || !(timeline.fps > 0 && timeline.fps <= 240) ||
        !Array.isArray(timeline.chapters) || !Array.isArray(timeline.bounces) ||
        !timeline.chapters.every(c => typeof c.name === 'string' && valid(c.time)) ||
        !timeline.bounces.every(valid)) throw new Error('动作时间信息无效');
    info.set(clip, timeline);
  }
  return clip;
}
const V = (x = 0, y = 0, z = 0) => new Vector3(x, y, z);
const Q = () => new Quaternion();
const pos = (t: Transform) => V().fromArray(t.position);
const rot = (t: Transform) => Q().fromArray(t.quaternion).normalize();
const world = (node: Object3D) => node.getWorldPosition(V());
const delta = (a: Vector3, b: Vector3) => b.clone().sub(a);
const sides = ['L','R'] as const;
const check = (t: Transform) => t && Array.isArray(t.position) && t.position.length === 3 &&
  t.position.every(Number.isFinite) && Array.isArray(t.quaternion) && t.quaternion.length === 4 &&
  t.quaternion.every(Number.isFinite) && Math.abs(Q().fromArray(t.quaternion).length() - 1) < .01;

function validate(data: Path, second?: Path<BallFrame>) {
  const axesOK = (axis: Path['coordinates']) => axis && axis.unit === 'm' && axis.y === 'up' &&
    axis.z === 'toward source camera' && axis.groundY === 0 && axis.quaternionOrder === 'xyzw';
  if (data.version !== 1 || !Array.isArray(data.frames) || !axesOK(data.coordinates) ||
    !Number.isFinite(data.fps) || !(data.fps > 0 && data.fps <= 240) ||
    data.frames.length !== data.sampleCount || data.frames.length < 2 || !Number.isFinite(data.durationSeconds) ||
    !(data.basketball?.radius > 0 && data.basketball.radius < .5)) throw new Error('需要米制、Y 向上的 3D 运动路径');
  const required = ['Pelvis', 'Spine', 'Chest', 'Head', ...sides.flatMap(s =>
    ['Thigh','Shin','Foot','UpperArm','Forearm','Hand'].map(k => k + s))];
  if (second && (second.version !== data.version || !axesOK(second.coordinates) ||
    second.durationSeconds !== data.durationSeconds || second.fps !== data.fps || second.sampleCount !== data.sampleCount ||
    second.frames?.length !== data.frames.length || second.basketball?.radius !== data.basketball.radius))
    throw new Error('篮球轨迹与动作片段未对齐');
  const ball = second?.frames;
  return data.frames.map((f, i) => {
    if (f.frame !== i || !Number.isFinite(f.time) || Math.abs(f.time - i / data.fps) > .0001 ||
      (i === data.frames.length - 1 && Math.abs(f.time - data.durationSeconds) > .0001) ||
      required.some(key => !check(f.bones?.[key]))) throw new Error('人体骨骼数据不完整，帧 ' + i);
    const b = ball ? ball[i] : f.basketball;
    if (!check(b) || typeof b.visible !== 'boolean' || typeof b.floorContact !== 'boolean' || (ball && (ball[i].frame !== i ||
        ball[i].sourceFrame !== f.sourceFrame || ball[i].time !== f.time)))
      throw new Error('篮球时间轴不匹配，帧 ' + i);
    return b;
  });
}

// The replay hand points down local -Y, palm normal +Z. The Cerim's two
// wrists point along opposite X axes and the glove adds about 5 cm to the palm.
const wristBases = [1,-1].map(s => Q().setFromRotationMatrix(
  new Matrix4().makeBasis(V(0,-s,0), V(0,0,-s), V(1,0,0))));
const heightOfAnkle = .091;

export function adaptPath(actor: Object3D, data: Path, title: string, separate?: Path<BallFrame>) {
  const balls = validate(data, separate);
  const { hip, get, turn, orient, aim, sample, bake } = playerSolver(actor);
  const radius = data.basketball.radius;
  const times = data.frames.map(f => f.time);
  const positions: number[] = [], rotations: number[] = [], visibility: number[] = [], sizes: number[] = [];
  let previous: Quaternion | undefined;
  const legs = sides.map(s => [1,2,3].map(i => get('leg' + s + '1_mainJoint' + i + '_JNT')));
  const arms = sides.map(s => [1,2,3].map(i => get('arm' + s + '1_mainJoint' + i + '_JNT')));
  const length = (node: Object3D) => node.position.length();
  const legScale = (length(legs[0][1]) + length(legs[0][2])) /
    (pos(data.frames[0].bones.ThighL).distanceTo(pos(data.frames[0].bones.ShinL)) +
      pos(data.frames[0].bones.ShinL).distanceTo(pos(data.frames[0].bones.FootL)));
  const poles: (Vector3 | null)[] = [null,null];
  const forearmRotations: (Quaternion | null)[] = [null,null];
  const grips = sides.map(s => data.frames.map(({bones},i) => {
    const hand = bones['Hand'+s], ball = balls[i];
    if (!ball.visible) return null;
    const local = pos(ball).sub(pos(hand)).applyQuaternion(rot(hand).invert());
    // The toss has a second grip, balancing the ball on an upturned palm.
    if (local.length() > radius+.088 && !(local.z > radius+.12 && local.length() < radius+.18 &&
      Math.abs(local.y) < .075 && Math.abs(local.x) < .12)) return null;
    return local.sub(V(0,-.145,radius+.055)).applyQuaternion(rot(hand));
  }));

  for (const [i, frame] of data.frames.entries()) {
    const b = frame.bones, ball = balls[i], center = pos(ball);
    const spin = rot(ball);
    if (previous && previous.dot(spin) < 0) spin.set(-spin.x,-spin.y,-spin.z,-spin.w);
    previous = spin;
    positions.push(...center.toArray());
    rotations.push(...spin.toArray());
    if (!i || balls[i - 1].visible !== ball.visible) {
      visibility.push(frame.time);
      const size = ball.visible ? radius : 0;
      sizes.push(size,size,size);
    }
    const pelvis = rot(b.Pelvis), spine = rot(b.Spine), chest = rot(b.Chest), head = rot(b.Head);
    hip.position.copy(pos(b.Pelvis));
    hip.position.y = heightOfAnkle + (hip.position.y - .10) * legScale;
    orient(hip, pelvis);
    orient(get('spineC1_mainJoint2_JNT'), spine);
    orient(get('spineC1_mainJoint3_JNT'), spine.clone().slerp(chest, .58));
    orient(get('spineC1_mainJoint4_JNT'), chest);
    orient(get('neckC1_base1_JNT'), chest.clone().slerp(head, .34));
    orient(get('neckC1_base2_JNT'), chest.clone().slerp(head, .68));
    orient(get('headC1_base1_JNT'), head);

    // Preserve both foot placements, including the split stance. When one
    // ankle is beyond reach, lower the pelvis rather than stretching the shin.
    const feet = sides.map((s,k) => {
      const foot = pos(b['Foot'+s]);
      foot.y = heightOfAnkle + Math.max(0, foot.y - .10) * legScale;
      const [thigh,shin,ankle] = legs[k];
      const start = world(thigh);
      const maxReach = length(shin) + length(ankle) - .001;
      const d = delta(start, foot).setY(0).lengthSq();
      const maxHeight = foot.y + Math.sqrt(Math.max(.01, maxReach * maxReach - d));
      hip.position.y -= Math.max(0, start.y - maxHeight);
      return foot;
    });
    for (const [k, s] of sides.entries()) {
      const sign = k ? -1 : 1;
      const [thigh,shin,ankle] = legs[k], foot = feet[k];
      const base = world(thigh);
      const guide = base.clone().addScaledVector(delta(pos(b['Thigh'+s]),pos(b['Shin'+s])), legScale);
      const forward = V(0,0,1).applyQuaternion(rot(b['Foot'+s]));
      const bend = bendPoint(base, foot, guide, length(shin), length(ankle), forward);
      aim(thigh, shin, delta(base,bend), pelvis);
      aim(shin, ankle, delta(bend,foot), pelvis);
      orient(ankle, rot(b['Foot'+s]));

      const [arm, fore, wrist] = arms[k];
      const upper = pos(b['UpperArm'+s]), elbow = pos(b['Forearm'+s]), hand = pos(b['Hand'+s]);
      const handSpace = rot(b['Hand'+s]);
      const elevation = MathUtils.smoothstep(delta(upper,hand).normalize().dot(V(0,1).applyQuaternion(chest)), -.2, .8);
      orient(get('shoulder'+s+'1_base1_JNT'), chest.clone().multiply(Q().setFromAxisAngle(V(0,0,1), sign*.35*elevation)));
      const start = world(arm);
      const a = length(fore), c = length(wrist);
      const reach = delta(upper,hand);
      const free = start.clone().addScaledVector(reach, (a+c)/(upper.distanceTo(elbow) + elbow.distanceTo(hand)));
      const target = hand.clone().add(delta(upper,start)).lerp(free,.43);
      // Match the source wrist-to-ball relation only in the contact band.
      // Neither the ball's spin nor its bounce times are filtered or displaced.
      // Ease the wrist offset into and out of contact, without chasing the
      // departing ball. The nearest contact remains exact at its sample time.
      const fade = Math.max(1, Math.round(data.fps * .12));
      let influence = 0;
      for (let j = 0; j < fade; j++) {
        const offset = grips[k][i-j] ?? grips[k][i+j];
        if (!offset) continue;
        influence = 1-MathUtils.smoothstep(j,0,fade);
        target.lerp(hand.clone().add(offset), influence);
        break;
      }
      // A long forearm cannot fold completely back into the shoulder. At a
      // tight catch, pivot around the ball rather than moving it off its path.
      const fold = 1 - MathUtils.smoothstep(target.distanceTo(start),.075,.31);
      if (fold > 0) {
        const seat = V(0,-.145,radius+.055).applyQuaternion(handSpace);
        const axis = V().crossVectors(seat,V(0,1,0)).normalize();
        const unwind = Q().setFromAxisAngle(axis,.61*fold*influence);
        target.add(seat).sub(seat.clone().applyQuaternion(unwind));
        handSpace.premultiply(unwind);
        target.addScaledVector(V(sign*.09,-.14,.1).applyQuaternion(chest),fold*(1-influence));
      }
      const pole = start.clone().addScaledVector(delta(upper,elbow), a/upper.distanceTo(elbow));
      const out = V(sign*.7,-.8,-.28).applyQuaternion(chest);
      const dir = delta(start,target).normalize();
      const projected = delta(start,pole).projectOnPlane(dir);
      // Near straight arms have an ambiguous elbow pole. Bias them outward
      // so the extra length of the Cerim forearm folds clear of the chest.
      const strength = 1 - MathUtils.smoothstep(projected.length(), .015, .14);
      pole.addScaledVector(out, .045+.105*strength);
      const normal = delta(start,pole).projectOnPlane(dir).normalize();
      const prev = poles[k];
      if (prev) {
        const transported = prev.clone().projectOnPlane(dir).normalize();
        const angle = Math.atan2(V().crossVectors(transported,normal).dot(dir), transported.dot(normal));
        const limit = 8/data.fps;
        normal.copy(transported).applyAxisAngle(dir, MathUtils.clamp(angle*.42,-limit,limit));
      }
      poles[k] = normal;
      const pivot = bendPoint(start,target,start.clone().add(normal),a,c,out);
      aim(arm,fore,delta(start,pivot),chest);
      // Use the elbow bend plane as the hinge. A shortest-arc wrist alignment
      // alone has a singularity when a fully folded forearm points back up.
      const aligned = arm.getWorldQuaternion(Q()).multiply(
        Q().setFromUnitVectors(wrist.position.clone().normalize(),fore.position.clone().normalize()));
      const hinge = V().crossVectors(normal,dir).normalize();
      const flexion = delta(start,pivot).angleTo(delta(pivot,target));
      const desired = Q().setFromAxisAngle(hinge,flexion).multiply(aligned);
      const last = forearmRotations[k];
      if (last) {
        // During a catch the elbow plane can spin quickly around the forearm.
        // Transport its axis first, then damp only roll, keeping both endpoints.
        const axis = wrist.position.clone().normalize();
        const swing = Q().setFromUnitVectors(axis.clone().applyQuaternion(last),axis.applyQuaternion(desired));
        const stable = swing.multiply(last);
        const twist = stable.angleTo(desired);
        desired.slerp(stable, 1-Math.min(1-Math.exp(-24/data.fps), 12/(data.fps*twist)));
      }
      forearmRotations[k] = desired;
      turn(fore,desired);
      turn(wrist, handSpace.multiply(wristBases[k]));
    }
    sample();
  }
  const clip = bake(title, times);
  clip.tracks.push(new VectorKeyframeTrack(ballName+'.position', times, positions),
    new QuaternionKeyframeTrack(ballName+'.quaternion', times, rotations),
    new VectorKeyframeTrack(ballName+'.scale', visibility, sizes, InterpolateDiscrete));
  return tag(clip, { fps: data.fps, chapters: (data.chapters ?? []).map(({name,time}) => ({ name,time })),
    bounces: times.filter((_,i) => balls[i].floorContact) });
}
