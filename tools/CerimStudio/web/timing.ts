import { AnimationClip, QuaternionKeyframeTrack, VectorKeyframeTrack } from 'three';
import { buildSpeedSpans, mapPlaybackToClipTime, type TimeScaleRegion } from './weapon.ts';

export type Timing = {
  trimStart: number;
  trimEnd: number;
  hitStart: number;
  hitEnd: number;
  cancelTime: number;
  timeScaleRegions: TimeScaleRegion[];
};
export type Marker = Exclude<keyof Timing, 'timeScaleRegions'>;
export const markers: Record<Marker, string> = {
  trimStart: '裁切起点',
  trimEnd: '裁切终点',
  hitStart: '命中起点',
  hitEnd: '命中终点',
  cancelTime: '取消点',
};
const clamp = (v: number, a: number, b: number) => Math.max(a, Math.min(b, v));
export function frameTime(t: number, duration: number, fps: number) {
  return Math.round(t * fps) >= Math.round(duration * fps) ? duration : Math.max(0, Math.round(t * fps) / fps);
}
export function initialTiming(duration: number, peak: number | undefined, fps: number): Timing {
  const at = peak ?? duration * 0.35;
  const snap = (t: number) => frameTime(t, duration, fps);
  return {
    trimStart: 0,
    trimEnd: duration,
    hitStart: snap(at - 0.05),
    hitEnd: snap(at + 0.12),
    cancelTime: snap(duration - 0.12),
    timeScaleRegions: [],
  };
}
export function moveMarker(t: Timing, key: Marker, value: number, duration: number, fps: number): Timing {
  const step = 1 / fps;
  const at = frameTime(value, duration, fps);
  const next = { ...t };
  if (key === 'trimStart') next.trimStart = frameTime(Math.min(at, t.trimEnd - step), duration, fps);
  if (key === 'trimEnd') next.trimEnd = frameTime(Math.max(at, t.trimStart + step), duration, fps);
  if (key === 'hitStart') next.hitStart = Math.min(at, t.hitEnd);
  if (key === 'hitEnd') next.hitEnd = Math.max(at, t.hitStart);
  if (key === 'cancelTime') next.cancelTime = at;
  for (const field of ['hitStart', 'hitEnd', 'cancelTime'] as const)
    next[field] = clamp(next[field], next.trimStart, next.trimEnd);
  return next;
}
export function addRegion(t: Timing, at: number, fps: number) {
  const start = clamp(frameTime(at, t.trimEnd, fps), t.trimStart, Math.max(t.trimStart, t.trimEnd - 1 / fps));
  const end = Math.min(t.trimEnd, start + Math.round(fps * 0.25) / fps);
  return { ...t, timeScaleRegions: [...t.timeScaleRegions, { start, end, scale: 0.5 }] };
}

// The editor stores source times. Bake only the in-place rig animation here.
// Mesh references and editing metadata stay in the separate blueprint.
export function bakeMotion(
  name: string,
  parts: { clip: AnimationClip; start: number; end: number; regions: TimeScaleRegion[] }[],
  fps: number,
) {
  if (!parts.length || fps <= 0) throw Error('没有可导出的动作');
  const tracks = parts[0].clip.tracks.map((track) => ({ track, values: [] as number[] }));
  const times: number[] = [];
  let offset = 0;
  for (const [i, part] of parts.entries()) {
    const spans = buildSpeedSpans(part.start, part.end, part.regions);
    const duration = spans.at(-1)!.effEnd;
    const stamps = new Set(spans.map((s) => s.effStart));
    for (let frame = 0; frame < duration * fps; frame++) stamps.add(frame / fps);
    if (i === parts.length - 1) stamps.add(duration);
    const samples = tracks.map(({ track }) => {
      const source = part.clip.tracks.find((t) => t.name === track.name);
      if (!source || source.getValueSize() !== track.getValueSize()) throw Error('连段骨架不一致');
      return source.InterpolantFactoryMethodLinear();
    });
    for (const t of [...stamps].sort((a, b) => a - b)) {
      const timestamp = Math.fround(offset + t);
      if (timestamp <= (times.at(-1) ?? -1)) continue;
      if (i < parts.length - 1 && timestamp >= Math.fround(offset + duration)) continue;
      const sourceTime = mapPlaybackToClipTime(t, part.start, part.end, part.regions);
      times.push(timestamp);
      tracks.forEach(({ values }, j) => values.push(...samples[j].evaluate(sourceTime)));
    }
    offset += duration;
  }
  return new AnimationClip(
    name,
    offset,
    tracks.map(({ track, values }) => {
      const Track = track.getValueSize() === 4 ? QuaternionKeyframeTrack : VectorKeyframeTrack;
      return new Track(track.name, times, values);
    }),
  );
}
