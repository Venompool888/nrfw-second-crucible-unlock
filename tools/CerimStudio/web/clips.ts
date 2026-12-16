import { AnimationClip, Euler, Object3D, Quaternion, QuaternionKeyframeTrack } from 'three';
import { pelvis } from './motion.ts';
import { ballName, hasBall, writeBall } from './basketball.ts';
import { adaptPath, tag, timingOf } from './paths.ts';

export type Correction = { time: number; bone: string; angles: [number, number, number] };
export const joints = new Map([
  ['headC1_base1_JNT', '头部'], ['spineC1_mainJoint4_JNT', '胸椎'], [pelvis, '骨盆'],
  ...['L', 'R'].flatMap((s, i) => ['上臂', '前臂', '手腕', '大腿', '小腿', '脚踝'].map((label, j) =>
    [(j < 3 ? 'arm' : 'leg') + s + '1_mainJoint' + (j % 3 + 1) + '_JNT', (i ? '右' : '左') + label] as [string, string])),
]);

// Local additive rotation keys. Blend back to the source over 0.35 s on either
// side unless another key on that joint is closer.
export function correct(clip: AnimationClip, edits: Correction[], rest: Object3D) {
  if (!edits.length) return clip;
  const tracks = [...clip.tracks];
  for (const bone of new Set(edits.map(k => k.bone))) {
    const name = bone + '.quaternion';
    const index = tracks.findIndex(t => t.name === name);
    const original = tracks[index];
    const source = original?.InterpolantFactoryMethodLinear();
    const keys = edits.filter(k => k.bone === bone).sort((a, b) => a.time - b.time);
    const knots = new Map<number, Quaternion>();
    for (const key of keys) {
      for (const t of [key.time - .35, key.time + .35])
        if (!keys.some(k => Math.abs(k.time - t) < .34999)) knots.set(t, new Quaternion());
      knots.set(key.time, new Quaternion().setFromEuler(new Euler(...key.angles.map(n => n * Math.PI / 180))));
    }
    const times = [...knots.keys()].sort((a, b) => a - b);
    const offsets = new QuaternionKeyframeTrack(name, times, times.flatMap(t => knots.get(t)!.toArray())).InterpolantFactoryMethodLinear();
    const samples = new Set<number>(original?.times ?? []);
    samples.add(0);
    samples.add(clip.duration);
    for (const k of keys) {
      samples.add(k.time);
      for (let i = -10; i <= 10; i++) {
        const t = k.time + i * .035;
        if (t > 0 && t < clip.duration) samples.add(t);
      }
    }
    const stamps = [...new Set([...samples].map(Math.fround))].sort((a, b) => a - b);
    const values = stamps.flatMap(t => {
      const q = source ? new Quaternion().fromArray(source.evaluate(t)) : rest.getObjectByName(bone)!.quaternion.clone();
      return q.multiply(new Quaternion().fromArray(offsets.evaluate(t))).normalize().toArray();
    });
    tracks[index < 0 ? tracks.length : index] = new QuaternionKeyframeTrack(name, stamps, values);
  }
  return tag(new AnimationClip(clip.name, clip.duration, tracks), timingOf(clip));
}

// Bake playback speed once, keeping source frames, chapter markers and contacts aligned.
export function retime(source: AnimationClip, speed: number) {
  if (!Number.isFinite(speed) || speed < .1 || speed > 4) throw new Error('速度范围为 0.10 到 4.00');
  if (speed === 1) return source;
  const clip = source.clone();
  clip.duration = source.duration / speed;
  for (const track of clip.tracks) track.scale(1 / speed);
  const timeline = timingOf(source);
  return tag(clip, timeline && {
    fps: Math.min(240, timeline.fps * speed),
    chapters: timeline.chapters.map(c => ({ ...c, time: c.time / speed })),
    bounces: timeline.bounces.map(t => t / speed),
  });
}

export function readClip(raw: string, rest: Object3D, name = '3D 运动路径', other?: string) {
  let data = JSON.parse(raw);
  let companion = other ? JSON.parse(other) : undefined;
  if (!data.skeleton && companion?.skeleton) [data, companion] = [companion, data];
  if (companion && (!data.skeleton || companion.skeleton || !companion.basketball))
    throw new Error('同时导入两个文件时，需要一份 3D 运动路径和一份篮球轨迹。');
  if (data.skeleton && data.frames) return adaptPath(rest, data, name.replace(/\s*·\s*(3D运动路径|篮球轨迹)$/, ''), companion);
  if (data.basketball && data.frames) throw new Error('请同时选中 3D 运动路径和篮球轨迹，或单独导入含球路的 3D 运动路径。');
  if (data.format !== 'cerim.motion/1' || !data.clip?.tracks?.length || typeof data.clip.name !== 'string' ||
      !(data.clip.duration > 0) || !Number.isFinite(data.clip.duration)) throw new Error('需要本演播室保存的动作 JSON');
  const seen = new Set<string>();
  for (const track of data.clip.tracks) {
    const match = /^(\w+)\.(position|quaternion|scale)$/.exec(track.name);
    const linear = match?.[2] !== 'quaternion';
    const prop = match?.[1] === ballName;
    const size = linear ? 3 : 4;
    if (!match || (!prop && (!rest.getObjectByName(match[1]) || (linear && (match[1] !== pelvis || match[2] !== 'position')))) || seen.has(track.name) ||
        track.type !== (linear ? 'vector' : 'quaternion') || !Array.isArray(track.times) || !track.times.length ||
        !Array.isArray(track.values) || track.values.length !== track.times.length * size || !track.values.every(Number.isFinite) ||
        track.times.some((t: number, i: number) => !Number.isFinite(t) || t < 0 || t > data.clip.duration + .0001 ||
          (i && t <= track.times[i - 1]))) throw new Error('动作轨道与 playerRig 不匹配');
    seen.add(track.name);
  }
  const clip = AnimationClip.parse(data.clip);
  if (!clip.validate()) throw new Error('无效的动作轨道');
  return tag(clip, data.timeline);
}

export function download(data: Blob, filename: string) {
  const a = document.createElement('a');
  a.href = URL.createObjectURL(data);
  a.download = filename.replace(/[\\/:*?"<>|]/g, '_');
  a.click();
  window.setTimeout(() => URL.revokeObjectURL(a.href), 30000);
}

export async function saveClip(clip: AnimationClip, format: 'json' | 'glb') {
  if (format === 'json') {
    const json = JSON.stringify({ format: 'cerim.motion/1', timeline: timingOf(clip), clip: AnimationClip.toJSON(clip) });
    download(new Blob([json], { type: 'application/json' }), clip.name + '.json');
  } else {
    // Preserve original skin roots, textures and bind matrices verbatim. Replace
    // only the animation channels, even if the preview is paused mid-pose.
    const { WebIO } = await import('@gltf-transform/core');
    const io = new WebIO();
    const doc = await io.read('/actor.glb');
    const root = doc.getRoot();
    const buffer = root.listBuffers()[0];
    for (const animation of root.listAnimations()) {
      const data = new Set(animation.listSamplers().flatMap(s => [s.getInput(), s.getOutput()]));
      animation.listChannels().forEach(ch => ch.dispose());
      animation.listSamplers().forEach(s => s.dispose());
      animation.dispose();
      for (const accessor of data) accessor?.dispose();
    }
    const out = doc.createAnimation(clip.name);
    if (hasBall(clip)) {
      await writeBall(doc, clip.tracks.find(t => t.name === ballName+'.scale')?.values[0] ?? .12);
      out.setExtras({ timeline: timingOf(clip) });
    }
    for (const track of clip.tracks) {
      const [name, property] = track.name.split('.');
      const node = root.listNodes().find(n => n.getName() === name);
      if (!node) throw new Error('GLB 缺少动画关节 ' + name);
      const rot = property === 'quaternion';
      const input = doc.createAccessor().setBuffer(buffer).setType('SCALAR').setArray(track.times);
      const values = doc.createAccessor().setBuffer(buffer).setType(rot ? 'VEC4' : 'VEC3').setArray(track.values);
      const sampler = doc.createAnimationSampler().setInput(input).setOutput(values);
      if (property === 'scale') sampler.setInterpolation('STEP');
      out.addSampler(sampler).addChannel(doc.createAnimationChannel().setTargetNode(node)
        .setTargetPath(rot ? 'rotation' : property === 'scale' ? 'scale' : 'translation').setSampler(sampler));
    }
    const bytes = await io.writeBinary(doc);
    download(new Blob([new Uint8Array(bytes)], { type: 'model/gltf-binary' }), 'cerim-' + clip.name + '.glb');
  }
}
