import { AnimationClip, Quaternion, Vector3, QuaternionKeyframeTrack, VectorKeyframeTrack } from 'three';
import {
  sampleQuatTrack,
  sampleVec3Track,
  type KomboSegment,
  type Mk11MotionInfo,
  type Mk11MotionMeta,
  type Mk11WeaponTrack,
  type SlotAssignment,
} from './weapon.ts';

export type LoadedMove = { clip: AnimationClip; meta: Mk11MotionMeta };

// Resolve local preview offsets against this actor's unanimated bind pose.
// The same source frames drive the retargeter and the reference viewport.
export function linkedReference(
  name: string,
  meta: Mk11MotionMeta | undefined,
  bind: Map<string, { quaternion: Quaternion; position: Vector3 }>,
) {
  const view =
    meta?.linkedViews?.[name] ??
    (meta?.viewOffsets && meta.rootMotion
      ? { times: meta.rootMotion.times, offsets: meta.viewOffsets }
      : undefined);
  if (!view) return;
  const tracks = [];
  for (const [path, data] of Object.entries(view.offsets)) {
    const [bone, property] = path.split('.');
    const rest = bind.get(bone);
    if (!rest) continue;
    const values: number[] = [];
    if (property === 'quaternion') {
      const q = new Quaternion();
      for (let i = 0; i < data.length; i += 4)
        q.fromArray(data, i).premultiply(rest.quaternion).normalize().toArray(values, i);
      tracks.push(new QuaternionKeyframeTrack(path, view.times, values));
    } else if (property === 'position') {
      const p = new Vector3();
      for (let i = 0; i < data.length; i += 3) p.fromArray(data, i).add(rest.position).toArray(values, i);
      tracks.push(new VectorKeyframeTrack(path, view.times, values));
    }
  }
  if (tracks.length) return new AnimationClip(name, view.times.at(-1)!, tracks);
}
const fps = 60;
const frames = (c: AnimationClip) => Math.max(1, Math.round(c.duration * fps));

// A follow-up normally starts on the exact outgoing pose, well before
// recovery. Compare all shared rotations. |dot| treats q and -q identically.
function handoff(a: AnimationClip, b: AnimationClip, peaks: number[]) {
  const targets = new Map(b.tracks.map((t) => [t.name, t]));
  const pairs = a.tracks.flatMap((t) => {
    const target = targets.get(t.name);
    if (!target || !t.name.endsWith('.quaternion')) return [];
    return [
      { curve: t.InterpolantFactoryMethodLinear(), start: new Quaternion().fromArray(target.values).normalize() },
    ];
  });
  if (!pairs.length) throw Error('连段缺少共用的骨骼旋转轨道');
  const q = new Quaternion();
  const limit = frames(a);
  let error = Infinity,
    cut = limit;
  for (let frame = Math.min(4, limit); frame <= limit; frame++) {
    let d = 0;
    for (const { curve, start } of pairs) {
      q.fromArray(curve.evaluate(frame / fps)).normalize();
      d += 8 * (1 - Math.min(1, Math.abs(q.dot(start))));
      if (d >= error) break;
    }
    if (d < error) {
      cut = frame;
      error = d;
    }
  }
  // Some poses match only after the source clip returns to rest.
  // Avoid waiting for a full recovery between strikes in that case.
  if (cut > limit * 0.84 || error > 2) {
    const active = peaks.find((v) => v * fps >= 6 && v * fps < limit * 0.65);
    cut = Math.min(limit, Math.round(active !== undefined ? active * fps + 6 : limit * 0.34));
    error = Math.max(error, 2.01);
  }
  return { cut: Math.max(1, cut), error };
}

// Use one frame map on both rigs. Only the original reference carries
// horizontal travel in Hips. The target rig has a separate root curve.
export function spliceClips(name: string, clips: AnimationClip[], segments: KomboSegment[], reference = false) {
  const count = segments.at(-1)!.endFrame + 1;
  const times = Float32Array.from({ length: count }, (_, i) => i / fps);
  const byName = clips.map((clip) => new Map(clip.tracks.map((t) => [t.name, t])));
  const tracks = clips[0].tracks.flatMap((first) => {
    const sources = byName.map((map) => map.get(first.name));
    const size = first.getValueSize();
    if (sources.some((t) => !t || t.getValueSize() !== size)) {
      if (reference) return []; // optional facial curves can differ
      throw Error('连段骨架不一致。' + first.name);
    }
    if (size !== 3 && size !== 4) return [];
    const travel = reference && /^(Hips|position_locator|CenterOfMass)\.position$/.test(first.name);
    const values = new Float32Array(size * count);
    const q = new Quaternion(),
      last = new Quaternion();
    for (const [i, seg] of segments.entries()) {
      const curve = sources[i]!.InterpolantFactoryMethodLinear();
      const start = seg.startFrame * size;
      const from = values.slice(start, start + size);
      const at = curve.evaluate(0);
      const offsetZ = i && travel ? from[2] - at[2] : 0;
      for (let f = 0; f <= seg.endFrame - seg.startFrame; f++) {
        const dst = start + f * size;
        const v = curve.evaluate(f / fps);
        const weight = f < seg.blendFrames ? f / seg.blendFrames : 1;
        if (size === 4) {
          q.fromArray(v).normalize();
          if (weight < 1) q.slerp(last.fromArray(from), 1 - weight);
          const sign = dst && q.dot(last.fromArray(values, dst - 4)) < 0 ? -1 : 1;
          values[dst] = q.x * sign;
          values[dst + 1] = q.y * sign;
          values[dst + 2] = q.z * sign;
          values[dst + 3] = q.w * sign;
        } else {
          for (let k = 0; k < 3; k++) {
            const value = v[k] + (k === 2 ? offsetZ : 0);
            values[dst + k] = from[k] * (1 - weight) + value * weight;
          }
        }
      }
    }
    const track = first.clone();
    track.times = times;
    track.values = values;
    return [track];
  });
  if (!tracks.length) throw Error('未找到连段的共用轨道');
  return new AnimationClip(name, (count - 1) / fps, tracks);
}

function companions(parts: LoadedMove[], segments: KomboSegment[]) {
  // Companion names include the source clip. Join only matching suffixes,
  // keep the last original key for blueprint compatibility, and hide gaps.
  const groups = new Map<string, { key: string; tracks: Map<number, Mk11WeaponTrack> }>();
  for (const [i, { meta }] of parts.entries()) {
    for (const [key, track] of Object.entries(meta.weaponTracks ?? {})) {
      const suffix = key.startsWith(meta.sourceAnim + '_') ? key.slice(meta.sourceAnim.length) : key;
      const group = groups.get(suffix) ?? { key, tracks: new Map<number, Mk11WeaponTrack>() };
      group.key = key;
      group.tracks.set(i, track);
      groups.set(suffix, group);
    }
  }
  const result: Record<string, Mk11WeaponTrack> = {};
  const p = new Vector3(),
    q = new Quaternion();
  for (const { key, tracks } of groups.values()) {
    const out: Mk11WeaponTrack = { bone: '', times: [], positions: [], rotations: [], spans: [] };
    for (const [i, track] of tracks) {
      const seg = segments[i];
      const last = seg.endFrame - (i < segments.length - 1 ? 1 : 0);
      out.bone = track.bone;
      out.spans!.push([seg.startFrame / fps, (last + 1) / fps]);
      for (let f = seg.startFrame; f <= last; f++) {
        const t = (f - seg.startFrame) / fps;
        out.times.push(f / fps);
        sampleVec3Track(track.times, track.positions, t, p).toArray(out.positions, out.positions.length);
        sampleQuatTrack(track.times, track.rotations, t, q).toArray(out.rotations, out.rotations.length);
      }
    }
    result[key] = out;
  }
  return result;
}

export function composeKombo(move: Mk11MotionInfo, parts: LoadedMove[]): LoadedMove {
  if (
    !move.parts?.length ||
    move.parts.length !== parts.length ||
    parts.some((part) => part.meta.char !== parts[0].meta.char)
  )
    throw Error('连段来源不完整');
  // Keep the source command's opener even if a different command
  // happens to reach a similar pose at its cut point.
  const note = move.sequenceNote;
  const sequence: KomboSegment[] = [];
  const linkedViews: NonNullable<Mk11MotionMeta['linkedViews']> = {};
  const peaks: number[] = [],
    times: number[] = [],
    positions: number[] = [];
  const base = new Vector3(),
    point = new Vector3(),
    origin = new Vector3();
  let cursor = 0,
    blend = 0,
    maxDisplacement = 0,
    approximate = false;
  for (const [i, { clip, meta }] of parts.entries()) {
    if (meta.viewOffsets && meta.rootMotion)
      linkedViews[move.parts[i].name] = { times: meta.rootMotion.times, offsets: meta.viewOffsets };
    const next = parts[i + 1];
    const { cut, error } = next ? handoff(clip, next.clip, meta.peaks ?? []) : { cut: frames(clip), error: 0 };
    const endFrame = cursor + cut;
    sequence.push({
      name: move.parts[i].name,
      startFrame: cursor,
      endFrame,
      blendFrames: Math.min(cut, blend),
    });
    approximate ||= error > 2;
    blend = error > 2 ? 6 : error > 0.05 ? 3 : 0;
    for (const t of meta.peaks ?? []) {
      const f = Math.round(t * fps);
      if (f < cut || (!next && f === cut)) peaks.push((cursor + f) / fps);
    }
    const travel = meta.rootMotion;
    if (travel) sampleVec3Track(travel.times, travel.positions, 0, origin);
    for (let f = 0; f <= cut; f++) {
      point.copy(base);
      if (travel)
        sampleVec3Track(travel.times, travel.positions, f / fps, point)
          .sub(origin)
          .add(base);
      maxDisplacement = Math.max(maxDisplacement, point.length());
      if (f < cut || !next) {
        times.push((cursor + f) / fps);
        positions.push(point.x, point.y, point.z);
      }
    }
    base.copy(point);
    cursor = endFrame;
  }
  return {
    clip: spliceClips(
      move.id,
      parts.map((p) => p.clip),
      sequence,
    ),
    meta: {
      char: parts[0].meta.char,
      sourceAnim: move.sourceAnim,
      category: move.category,
      fps,
      frames: cursor + 1,
      sequence,
      linkedViews,
      peaks,
      rootMotion: { times, positions },
      rootDisplacementZ: base.z,
      maxDisplacement,
      maxHipsLiftY: Math.max(...parts.map((p) => p.meta.maxHipsLiftY)),
      grips: parts.some((p) => p.meta.grips)
        ? parts.map(({ clip, meta }, i) => ({
            start: sequence[i].startFrame / fps,
            end: sequence[i].endFrame / fps,
            duration: clip.duration,
            props: meta.grips?.[0]?.props ?? {},
            retain: meta.grips?.[0]?.retain,
          }))
        : undefined,
      weaponTracks: companions(parts, sequence),
      sequenceNote: note ?? (approximate ? '源片段姿势不匹配，衔接处使用短过渡' : undefined),
    },
  };
}

export function describeMove(m: Mk11MotionInfo, loaded: LoadedMove): Mk11MotionInfo {
  const { clip, meta } = loaded;
  return m.parts
    ? {
        ...m,
        duration: clip.duration,
        frames: meta.frames,
        fps: meta.fps,
        peaks: meta.peaks ?? [],
        sequenceNote: meta.sequenceNote,
        weaponTrackKeys: Object.keys(meta.weaponTracks ?? {}),
      }
    : m;
}

// Old, untrimmed command slots point to the last raw clip. Preserve their
// edits on that clip and expand the visible range to include the lead-in.
export function expandSlot(slot: SlotAssignment, move: Mk11MotionInfo, loaded: LoadedMove): SlotAssignment {
  const shift = loaded.meta.sequence!.at(-1)!.startFrame / fps;
  const shiftTime = (t: number) => Math.min(loaded.clip.duration, t + shift);
  const extend = (a: SlotAssignment['primaryWeapon']) => ({
    ...a,
    showStart: a.showStart ? shiftTime(a.showStart) : 0,
    showEnd: shiftTime(a.showEnd),
  });
  return {
    ...slot,
    clipId: move.id,
    sourceAnim: move.sourceAnim,
    trimEnd: loaded.clip.duration,
    hitStart: shiftTime(slot.hitStart),
    hitEnd: shiftTime(slot.hitEnd),
    cancelTime: shiftTime(slot.cancelTime),
    timeScaleRegions: slot.timeScaleRegions
      .map((r) => ({ ...r, start: shiftTime(r.start), end: shiftTime(r.end) }))
      .filter((r) => r.end > r.start),
    edits: slot.edits.map((e) => ({ ...e, time: shiftTime(e.time) })),
    primaryWeapon: extend(slot.primaryWeapon),
    secondaryWeapon: slot.secondaryWeapon && extend(slot.secondaryWeapon),
  };
}
