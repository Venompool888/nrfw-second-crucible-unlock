// Art-directed shoulder pass for the 15 s 铁山靠 take. Run on the unedited
// studio JSON, not on a previous result. No changes to the generic retargeter.
import fs from 'node:fs';
import { MathUtils, Object3D, Quaternion, Vector3 } from 'three';
import { bendPoint } from '../web/motion.ts';
import { shoulderBeats as beats } from '../web/score.ts';

const [input, output] = process.argv.slice(2);
if (!input || !output) throw new Error('node scripts/tieshankao.mjs 原动作.json 新动作.json');
const data = JSON.parse(fs.readFileSync(input, 'utf8'));
const {clip, timeline} = data;
if (data.format !== 'cerim.motion/1' || clip.name !== '铁山靠' || clip.duration !== 15 ||
    timeline.fps !== 60 || timeline.chapters.at(-1).time !== 688/60)
  throw new Error('需要《铁山靠》原版 60 帧动作 JSON');

// Pose the right shoulder on the high / low changes in the source stance.
// Values in frames. A short load, fast strike and slower release, followed
// by a slight settling motion. The sleeve trails the collarbone by 2 frames.
const profile = [[-12,0],[-7,-.22],[0,1],[2,.96],[12,-.08],[16,0]];
function accent(frame) {
  let amount = 0;
  for (const [peak,gain] of beats) {
    const offset = frame - peak;
    for (let i=1; i<profile.length; i++) {
      const [a, x] = profile[i-1], [b, y] = profile[i];
      if (offset >= a && offset < b)
        amount += gain * MathUtils.lerp(x, y, MathUtils.smoothstep(offset, a, b));
    }
  }
  return amount * MathUtils.smoothstep(frame,690,693);
}
const V = (...a) => new Vector3(...a);
const Q = () => new Quaternion();
const rig = new Object3D();
const bones = new Map();
for (const b of JSON.parse(fs.readFileSync('work/bindings.json', 'utf8')).bones) {
  const node = new Object3D();
  node.name = b.name;
  node.position.fromArray(b.position);
  node.quaternion.fromArray(b.rotation).normalize();
  node.scale.fromArray(b.scale);
  (b.parent ? bones.get(b.parent) : rig).add(node);
  bones.set(b.name, node);
}
const body = clip.tracks.filter(t => !t.name.startsWith('Basketball.'));
if (body.some(t=>t.times.length !== 901 || t.times.some((t,i)=>Math.abs(t-i/60)>1e-6)))
  throw new Error('需要等间隔的原版数据');
const tracks = new Map(body.map(t=>[t.name,t]));
const [waist, back, chest] = [2,3,4].map(n => bones.get('spineC1_mainJoint'+n+'_JNT'));
const neck = bones.get('neckC1_base1_JNT'), head = bones.get('headC1_base1_JNT');
const collar = bones.get('shoulderR1_base1_JNT');
const [arm, fore, hand] = [1,2,3].map(n=>bones.get('armR1_mainJoint'+n+'_JNT'));
const point = node => node.getWorldPosition(V());
const rotation = node => node.getWorldQuaternion(Q());
const setWorld = (node, q, frame) => {
  const prev = node.quaternion.clone();
  node.quaternion.copy(rotation(node.parent).invert().multiply(q)).normalize();
  if (node.quaternion.dot(prev) < 0) node.quaternion.fromArray(node.quaternion.toArray().map(x => -x));
  node.quaternion.toArray(tracks.get(node.name+'.quaternion').values,frame*4);
};
const swing = (from, to) => Q().setFromUnitVectors(from.clone().normalize(),to.clone().normalize());
const tilt = (q, vector, amount) => Q().setFromAxisAngle(vector.clone().normalize(),
  MathUtils.degToRad(vector.length() * amount)).multiply(q);

for (let i=688; i<=805; i++) {
  const hit = accent(i), follow = accent(i-2), load = accent(i+2);
  if (!hit && !follow && !load) continue;
  for (const t of body) {
    const [name, attr] = t.name.split('.');
    bones.get(name)[attr].fromArray(t.values, i*(attr === 'position' ? 3 : 4));
  }
  const [w,b,c,n,h,s,u,f,p] = [waist,back,chest,neck,head,collar,arm,fore,hand].map(rotation);
  const a = point(arm), e = point(fore), wrist = point(hand);
  const clavicle = a.clone().sub(point(collar));
  // Spread the weight shift through the spine. The head resists the tilt.
  setWorld(waist,tilt(w,V(1,-2,-6),load),i);
  setWorld(back,tilt(b,V(2,-5,-7),accent(i+1)),i);
  setWorld(chest,tilt(c,V(2,-13,-4),hit),i);
  setWorld(neck,tilt(n,V(1,-3,14),hit),i);
  setWorld(head,tilt(h,V(0,-2,4),follow),i);

  // Rotate around the medial clavicle, keeping its length and the skin bind.
  const out = clavicle.clone().addScaledVector(V(.057,.085,-.061),hit);
  setWorld(collar,swing(clavicle,out).multiply(s),i);
  const start = point(arm);
  const goal = wrist.clone().addScaledVector(V(.035,.013,.008),follow);
  const pole = e.clone().addScaledVector(V(.255,.055,.009),follow);
  const elbow = bendPoint(start,goal,pole,fore.position.length(),hand.position.length(),V(0,0,1));
  setWorld(arm,swing(e.clone().sub(a),elbow.clone().sub(start)).multiply(u),i);
  setWorld(fore,swing(wrist.clone().sub(e),goal.sub(elbow)).multiply(f),i);
  setWorld(hand,p,i);
}
fs.writeFileSync(output,JSON.stringify(data),{flag:'wx'});
