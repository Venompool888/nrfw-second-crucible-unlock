import {
  Box3, Box3Helper, Euler, Group, Mesh, Object3D, Quaternion, Vector3,
} from 'three';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { joints, type Correction } from './clips.ts';

export type WeaponSlotId =
  | 'normal1' | 'normal2' | 'normal3' | 'charge'
  | 'run' | 'roll' | 'quickstep' | 'plunge' | 'parry'
  | 'rune1' | 'rune2' | 'rune3' | 'rune4';

export const WEAPON_SLOTS: { id: WeaponSlotId; label: string; group: string }[] = [
  { id: 'normal1', label: '普攻 1 段', group: '基础' },
  { id: 'normal2', label: '普攻 2 段', group: '基础' },
  { id: 'normal3', label: '普攻 3 段', group: '基础' },
  { id: 'charge', label: '蓄力重击', group: '基础' },
  { id: 'run', label: '奔跑攻击', group: '机动' },
  { id: 'roll', label: '翻滚攻击', group: '机动' },
  { id: 'quickstep', label: '垫步攻击', group: '机动' },
  { id: 'plunge', label: '下落攻击', group: '机动' },
  { id: 'parry', label: '弹反', group: '防御' },
  { id: 'rune1', label: '符文 1', group: '符文' },
  { id: 'rune2', label: '符文 2', group: '符文' },
  { id: 'rune3', label: '符文 3', group: '符文' },
  { id: 'rune4', label: '符文 4', group: '符文' },
];

export type WeaponAttachMode = 'track6dof' | 'rightHand' | 'leftHand' | 'hidden';

export type WeaponAttachment = {
  gearId: string;
  mode: WeaponAttachMode;
  companionKey?: string;
  pos: [number, number, number];
  rotDeg: [number, number, number];
  scale: number;
  showStart: number;
  showEnd: number;
};

export type TimeScaleRegion = {
  start: number;
  end: number;
  scale: number;
};

export type SlotAssignment = {
  slot: WeaponSlotId;
  clipId: string;
  moveListId?: string;
  sourceAnim: string;
  trimStart: number;
  trimEnd: number;
  hitStart: number;
  hitEnd: number;
  cancelTime: number;
  timeScaleRegions: TimeScaleRegion[];
  primaryWeapon: WeaponAttachment;
  secondaryWeapon?: WeaponAttachment;
  edits: Correction[];
  notes?: string;
};

export type WeaponBlueprint = {
  format: 'cerim.weapon-blueprint/1';
  charCode: string;
  name: string;
  defaultPrimaryGear?: string;
  defaultSecondaryGear?: string;
  slots: Partial<Record<WeaponSlotId, SlotAssignment>>;
};

export type Mk11WeaponInfo = {
  id: string;
  name: string;
  url: string;
  slot?: string;
  hand?: 'left' | 'right';
  vertices?: number;
  triangles?: number;
  size?: [number, number, number];
};

export type Mk11MotionInfo = {
  parts?: Mk11MotionInfo[];
  openerCandidate?: Mk11MotionInfo;
  sequenceNote?: string;
  archive?: boolean;
  id: string;
  name: string;
  sourceAnim: string;
  category: string;
  url: string;
  frames: number;
  fps: number;
  duration: number;
  rootDisplacementZ?: number;
  maxDisplacement?: number;
  maxHipsLiftY?: number;
  weaponTrackKeys: string[];
  peaks: number[];
  inMoveList?: boolean;
  moveListId?: string | null;
  moveName?: string | null;
  moveNameZh?: string | null;
  moveCategory?: string | null;
  inputs?: string[];
  weaponSlot?: string | null;
  moveOrder?: number | null;
};

export type Mk11RefUrls = {
  bodyUrl: string;
  parts?: string[];
  faceUrl?: string;
  maskUrl?: string;
  animsUrl: string;
};

export type Mk11Catalog = {
  format: 'cerim.mk11-workshop/1';
  charCode: string;
  charName?: string;
  charNameZh?: string;
  reference?: Mk11RefUrls;
  weapons: Mk11WeaponInfo[];
  motions: Mk11MotionInfo[];
  moves?: Mk11MotionInfo[];
};

export type Mk11CharacterIndex = {
  format: 'cerim.mk11-index/1';
  unavailable?: string[];
  characters: {
    code: string;
    portrait?: string;
    moveCount?: number;
    name?: string;
    nameZh?: string;
    catalogUrl: string;
    weaponCount: number;
    motionCount: number;
  }[];
};

export const MOVE_CATEGORY_LABELS: Record<string, string> = {
  special: '必杀技',
  kombo: '连段',
  normal: '普攻',
  throw: '投技',
  fatal_blow: '致命一击',
  stance: '基础',
  victory: '胜利/嘲讽',
  intro: '开场',
};

export function formatInputToken(token: string): string {
  switch (token.toUpperCase()) {
    case 'F': return '→';
    case 'B': return '←';
    case 'D': return '↓';
    case 'U': return '↑';
    case 'UF': return '↗';
    case 'UB': return '↖';
    case 'DF': return '↘';
    case 'DB': return '↙';
    case 'BLK': return '格挡';
    case 'THROW': return '投';
    case 'STANCE': return '切架势';
    default: return token;
  }
}

export type Mk11TrackVec3 = { times: number[]; positions: number[] };
export type Mk11WeaponTrack = {
  bone: string; times: number[]; positions: number[]; rotations: number[];
  spans?: [number, number][];
};
export type KomboSegment = {
  name: string;
  startFrame: number;
  endFrame: number;
  blendFrames: number;
};
export type Mk11MotionMeta = {
  sequence?: KomboSegment[];
  sequenceNote?: string;
  char: string;
  sourceAnim: string;
  category: string;
  fps: number;
  frames: number;
  rootDisplacementZ: number;
  maxDisplacement: number;
  maxHipsLiftY: number;
  rootMotion?: Mk11TrackVec3;
  weaponTracks?: Record<string, Mk11WeaponTrack>;
  peaks?: number[];
};

export function defaultAttachment(gearId = '', mode: WeaponAttachMode = 'hidden', duration = 10): WeaponAttachment {
  return {
    gearId,
    mode,
    pos: [0, 0, 0],
    rotDeg: [0, 0, 0],
    scale: 1,
    showStart: 0,
    showEnd: duration,
  };
}

type SpeedSpan = { rawStart: number; rawEnd: number; scale: number; effStart: number; effEnd: number };

export function buildSpeedSpans(trimStart: number, trimEnd: number, regions: TimeScaleRegion[]): SpeedSpan[] {
  const s = Math.max(0, trimStart);
  const e = Math.max(s + 1e-4, trimEnd);
  const pts = new Set<number>([s, e]);
  const clean = regions
    .filter(r => Number.isFinite(r.start) && Number.isFinite(r.end) && Number.isFinite(r.scale) && r.end > r.start)
    .map(r => ({
      start: Math.max(s, Math.min(e, r.start)),
      end: Math.max(s, Math.min(e, r.end)),
      scale: Math.max(0.1, Math.min(4, r.scale)),
    }))
    .filter(r => r.end > r.start + 1e-5);
  for (const r of clean) {
    pts.add(r.start);
    pts.add(r.end);
  }
  const sorted = [...pts].sort((a, b) => a - b);
  const spans: SpeedSpan[] = [];
  let eff = 0;
  for (let i = 0; i + 1 < sorted.length; i++) {
    const a = sorted[i], b = sorted[i + 1];
    const mid = (a + b) * 0.5;
    let scale = 1;
    for (const r of clean) {
      if (mid >= r.start && mid <= r.end) scale = r.scale;
    }
    const effLen = (b - a) / scale;
    spans.push({ rawStart: a, rawEnd: b, scale, effStart: eff, effEnd: eff + effLen });
    eff += effLen;
  }
  return spans;
}

export function computeEffectiveDuration(trimStart: number, trimEnd: number, regions: TimeScaleRegion[] = []): number {
  const spans = buildSpeedSpans(trimStart, trimEnd, regions);
  return spans.length ? spans[spans.length - 1].effEnd : 0;
}

// Integrate through region boundaries even if a render takes longer than a
// short speed region. Use the very same time map as the combo preview.
export function advanceClip(t: number, elapsed: number, start: number, end: number, regions: TimeScaleRegion[], repeat: boolean) {
  if (end <= start) return start;
  if (!regions.length) {
    const offset = Math.max(0, t - start) + elapsed;
    return repeat ? start + offset % (end - start) : Math.min(end, start + offset);
  }
  const spans = buildSpeedSpans(start, end, regions);
  const total = spans.at(-1)!.effEnd;
  const span = spans.find(s => t < s.rawEnd);
  const at = span ? span.effStart + Math.max(0, t - span.rawStart) / span.scale : total;
  return mapPlaybackToClipTime(repeat ? (at + elapsed) % total : Math.min(total, at + elapsed), start, end, regions);
}

export function mapPlaybackToClipTime(
  playbackTime: number,
  trimStart: number,
  trimEnd: number,
  regions: TimeScaleRegion[] = [],
): number {
  const spans = buildSpeedSpans(trimStart, trimEnd, regions);
  if (!spans.length) return trimStart;
  const total = spans[spans.length - 1].effEnd;
  const t = Math.max(0, Math.min(total, playbackTime));
  for (const sp of spans) {
    if (t <= sp.effEnd + 1e-6) {
      const len = sp.effEnd - sp.effStart;
      const u = len > 1e-6 ? Math.max(0, Math.min(1, (t - sp.effStart) / len)) : 0;
      return sp.rawStart + (sp.rawEnd - sp.rawStart) * u;
    }
  }
  return spans[spans.length - 1].rawEnd;
}

export type ChainSegment = {
  assignment: SlotAssignment;
  segmentTrimStart: number;
  segmentTrimEnd: number;
  startTime: number;
  endTime: number;
  effDuration: number;
};

export type ChainTimeline = {
  totalDuration: number;
  segments: ChainSegment[];
};

export function buildChainTimeline(assignments: SlotAssignment[]): ChainTimeline {
  const segments: ChainSegment[] = [];
  let cursor = 0;
  for (let i = 0; i < assignments.length; i++) {
    const a = assignments[i];
    const isLast = i === assignments.length - 1;
    const segStart = Math.max(0, a.trimStart);
    const hasCancel = !isLast && a.cancelTime > segStart && a.cancelTime < a.trimEnd;
    const segEnd = hasCancel ? a.cancelTime : Math.max(segStart + .0001, a.trimEnd);
    const effDuration = computeEffectiveDuration(segStart, segEnd, a.timeScaleRegions);
    segments.push({
      assignment: a,
      segmentTrimStart: segStart,
      segmentTrimEnd: segEnd,
      startTime: cursor,
      endTime: cursor + effDuration,
      effDuration,
    });
    cursor += effDuration;
  }
  return { totalDuration: cursor, segments };
}

export function sampleChainSegment(chain: ChainTimeline, globalTime: number): {
  segment?: ChainSegment;
  localClipTime: number;
} {
  if (!chain.segments.length) return { localClipTime: 0 };
  const clamped = Math.max(0, Math.min(chain.totalDuration, globalTime));
  for (const seg of chain.segments) {
    if (clamped < seg.endTime || seg === chain.segments[chain.segments.length - 1]) {
      const localEff = Math.max(0, clamped - seg.startTime);
      const localClipTime = mapPlaybackToClipTime(
        localEff,
        seg.segmentTrimStart,
        seg.segmentTrimEnd,
        seg.assignment.timeScaleRegions,
      );
      return { segment: seg, localClipTime };
    }
  }
  const last = chain.segments[chain.segments.length - 1];
  return { segment: last, localClipTime: last.segmentTrimEnd };
}

const VALID_SLOTS = new Set<string>(WEAPON_SLOTS.map(s => s.id));
const VALID_MODES = new Set<string>(['track6dof', 'rightHand', 'leftHand', 'hidden']);

export function serializeBlueprint(bp: WeaponBlueprint): string {
  return JSON.stringify(bp, null, 2);
}

function triple(value:unknown) {
  return Array.isArray(value) && value.length===3 && value.every(Number.isFinite);
}

function validAttachment(a: WeaponAttachment) {
  return a && VALID_MODES.has(a.mode) && typeof a.gearId==='string' &&
    triple(a.pos) && triple(a.rotDeg) && Number.isFinite(a.scale) && a.scale>0 &&
    Number.isFinite(a.showStart) && Number.isFinite(a.showEnd) &&
    (a.companionKey===undefined || typeof a.companionKey==='string');
}

export function parseBlueprint(raw: string): WeaponBlueprint {
  const data = JSON.parse(raw);
  if (!data || data.format !== 'cerim.weapon-blueprint/1' || typeof data.charCode !== 'string' ||
      !/^[A-Z0-9]{2,8}$/.test(data.charCode) || typeof data.name !== 'string' ||
      typeof data.slots !== 'object' || !data.slots || Array.isArray(data.slots)) {
    throw new Error('需要 cerim.weapon-blueprint/1 格式的武器蓝图 JSON');
  }
  const cleanSlots: Partial<Record<WeaponSlotId, SlotAssignment>> = {};
  for (const [k, v] of Object.entries(data.slots)) {
    if (!VALID_SLOTS.has(k) || !v || typeof v !== 'object') throw new Error('蓝图中存在未知槽位');
    const s = v as SlotAssignment;
    if (s.slot !== k || typeof s.clipId !== 'string' || typeof s.sourceAnim !== 'string' ||
        ![s.trimStart,s.trimEnd,s.hitStart,s.hitEnd,s.cancelTime].every(Number.isFinite) ||
        s.trimStart<0 || s.trimEnd<=s.trimStart || s.hitStart<0 || s.hitEnd<s.hitStart ||
        !Array.isArray(s.timeScaleRegions) || !s.timeScaleRegions.every(r=>r &&
          [r.start,r.end,r.scale].every(Number.isFinite) && r.start>=0 && r.end>r.start && r.scale>=.1 && r.scale<=4) ||
        !Array.isArray(s.edits) || !s.edits.every(e=>e && joints.has(e.bone) && Number.isFinite(e.time) && triple(e.angles)) ||
        !validAttachment(s.primaryWeapon) || (s.secondaryWeapon!==undefined && !validAttachment(s.secondaryWeapon))) {
      throw new Error(`蓝图槽位 ${k} 数据无效`);
    }
    cleanSlots[k as WeaponSlotId] = s;
  }
  return {
    format: 'cerim.weapon-blueprint/1',
    charCode: data.charCode,
    name: data.name,
    defaultPrimaryGear: typeof data.defaultPrimaryGear === 'string' ? data.defaultPrimaryGear : undefined,
    defaultSecondaryGear: typeof data.defaultSecondaryGear === 'string' ? data.defaultSecondaryGear : undefined,
    slots: cleanSlots,
  };
}

export function sampleVec3Track(times: number[], values: number[], t: number, out = new Vector3()): Vector3 {
  if (!times.length) return out.set(0, 0, 0);
  if (t <= times[0]) return out.set(values[0], values[1], values[2]);
  const n = times.length;
  if (t >= times[n - 1]) {
    const i = (n - 1) * 3;
    return out.set(values[i], values[i + 1], values[i + 2]);
  }
  let lo = 0, hi = n - 1;
  while (lo + 1 < hi) {
    const mid = (lo + hi) >> 1;
    if (times[mid] <= t) lo = mid; else hi = mid;
  }
  const dt = times[hi] - times[lo];
  const a = dt > 1e-6 ? (t - times[lo]) / dt : 0;
  const i0 = lo * 3, i1 = hi * 3;
  return out.set(
    values[i0] + (values[i1] - values[i0]) * a,
    values[i0 + 1] + (values[i1 + 1] - values[i0 + 1]) * a,
    values[i0 + 2] + (values[i1 + 2] - values[i0 + 2]) * a,
  );
}

const q0Tmp = new Quaternion();
const q1Tmp = new Quaternion();
export function sampleQuatTrack(times: number[], values: number[], t: number, out = new Quaternion()): Quaternion {
  if (!times.length) return out.identity();
  if (t <= times[0]) return out.set(values[0], values[1], values[2], values[3]).normalize();
  const n = times.length;
  if (t >= times[n - 1]) {
    const i = (n - 1) * 4;
    return out.set(values[i], values[i + 1], values[i + 2], values[i + 3]).normalize();
  }
  let lo = 0, hi = n - 1;
  while (lo + 1 < hi) {
    const mid = (lo + hi) >> 1;
    if (times[mid] <= t) lo = mid; else hi = mid;
  }
  const dt = times[hi] - times[lo];
  const a = dt > 1e-6 ? (t - times[lo]) / dt : 0;
  const i0 = lo * 4, i1 = hi * 4;
  q0Tmp.set(values[i0], values[i0 + 1], values[i0 + 2], values[i0 + 3]);
  q1Tmp.set(values[i1], values[i1 + 1], values[i1 + 2], values[i1 + 3]);
  return out.copy(q0Tmp).slerp(q1Tmp, a).normalize();
}

export type WeaponRigConfig = {
  primary?: WeaponAttachment;
  secondary?: WeaponAttachment;
  weaponUrlById: Record<string, string>;
  weaponTracks?: Record<string, Mk11WeaponTrack>;
  hitWindow?: { start: number; end: number; show: boolean };
};

export function createWeaponRig(actor: Object3D) {
  const loader = new GLTFLoader();
  const meshCache = new Map<string, Promise<Group>>();
  const rightHand = actor.getObjectByName('armR1_mainJoint3_JNT') ?? actor;
  const leftHand = actor.getObjectByName('armL1_mainJoint3_JNT') ?? actor;

  const slotNodes = [new Group(), new Group()];
  const innerNodes = [new Group(), new Group()];
  slotNodes[0].add(innerNodes[0]);
  slotNodes[1].add(innerNodes[1]);
  slotNodes[0].visible = false;
  slotNodes[1].visible = false;
  actor.add(slotNodes[0], slotNodes[1]);

  const hitBox = new Box3();
  const hitHelper = new Box3Helper(hitBox, 0xf7c85c);
  hitHelper.visible = false;
  actor.add(hitHelper);

  let currentConfig: WeaponRigConfig = { weaponUrlById: {} };
  const loadedUrls: [string, string] = ['', ''];
  let disposed = false;

  function releaseMesh(p: Promise<Group>) {
    void p.then(g => g.traverse(n => {
      if (!(n instanceof Mesh)) return;
      n.geometry.dispose();
      for (const m of Array.isArray(n.material) ? n.material : [n.material]) {
        m?.map?.dispose();
        m?.normalMap?.dispose();
        m?.roughnessMap?.dispose();
        m?.metalnessMap?.dispose();
        m?.emissiveMap?.dispose();
        m?.dispose();
      }
    })).catch(() => {});
  }

  function loadWeaponUrl(url: string) {
    let p = meshCache.get(url);
    if (!p) {
      p = loader.loadAsync(url).then(gltf => {
        const g = gltf.scene;
        g.traverse(n => {
          if (n instanceof Mesh) {
            n.castShadow = true;
            n.receiveShadow = true;
            n.frustumCulled = false;
          }
        });
        return g;
      });
      meshCache.set(url, p);
    }
    return p;
  }

  function applyAttachmentSlot(slotIdx: number, att: WeaponAttachment | undefined, urlById: Record<string, string>) {
    const outer = slotNodes[slotIdx];
    const inner = innerNodes[slotIdx];
    const url = att && att.mode !== 'hidden' ? (urlById[att.gearId] ?? '') : '';

    if (!att || att.mode === 'hidden' || !url) {
      outer.visible = false;
      return;
    }

    const parent = att.mode === 'rightHand' ? rightHand : att.mode === 'leftHand' ? leftHand : actor;
    if (outer.parent !== parent) parent.add(outer);

    if (loadedUrls[slotIdx] !== url) {
      loadedUrls[slotIdx] = url;
      while (inner.children.length) inner.remove(inner.children[0]);
      void loadWeaponUrl(url).then(proto => {
        if (disposed || loadedUrls[slotIdx] !== url) return;
        while (inner.children.length) inner.remove(inner.children[0]);
        inner.add(proto.clone(true));
      }).catch(() => {
        meshCache.delete(url);
        if (loadedUrls[slotIdx] === url) loadedUrls[slotIdx] = '';
      });
    }
  }

  const eulerTmp = new Euler();
  const posTmp = new Vector3();
  const quatTmp = new Quaternion();

  return {
    setConfig(cfg: WeaponRigConfig) {
      if (cfg.weaponUrlById !== currentConfig.weaponUrlById) {
        const keep = new Set(Object.values(cfg.weaponUrlById));
        for (const [url,promise] of meshCache) if (!keep.has(url)) {
          for (const i of [0,1]) if (loadedUrls[i]===url) {
            loadedUrls[i]='';
            innerNodes[i].clear();
          }
          meshCache.delete(url);
          releaseMesh(promise);
        }
      }
      currentConfig = cfg;
      applyAttachmentSlot(0, cfg.primary, cfg.weaponUrlById);
      applyAttachmentSlot(1, cfg.secondary, cfg.weaponUrlById);
    },
    update(time: number) {
      const pairs: [WeaponAttachment | undefined, number][] = [
        [currentConfig.primary, 0],
        [currentConfig.secondary, 1],
      ];
      for (const [att, idx] of pairs) {
        const outer = slotNodes[idx];
        const inner = innerNodes[idx];
        const url = att ? (currentConfig.weaponUrlById[att.gearId] ?? '') : '';
        if (!att || att.mode === 'hidden' || !url || time < att.showStart - 1e-4 || time > att.showEnd + 1e-4) {
          outer.visible = false;
          continue;
        }
        outer.visible = true;
        if (att.mode === 'track6dof') {
          const track = att.companionKey ? currentConfig.weaponTracks?.[att.companionKey] : undefined;
          if (track && track.times.length && (!track.spans || track.spans.some(([a,b])=>time>=a && time<b))) {
            outer.position.copy(sampleVec3Track(track.times, track.positions, time, posTmp));
            outer.quaternion.copy(sampleQuatTrack(track.times, track.rotations, time, quatTmp));
          } else {
            outer.visible = false;
            continue;
          }
        } else {
          outer.position.set(0, 0, 0);
          outer.quaternion.identity();
        }
        inner.position.set(att.pos[0], att.pos[1], att.pos[2]);
        eulerTmp.set(
          att.rotDeg[0] * Math.PI / 180,
          att.rotDeg[1] * Math.PI / 180,
          att.rotDeg[2] * Math.PI / 180,
          'XYZ',
        );
        inner.quaternion.setFromEuler(eulerTmp);
        const sc = Number.isFinite(att.scale) && att.scale > 0.05 ? att.scale : 1;
        inner.scale.setScalar(sc);
      }

      const hw = currentConfig.hitWindow;
      const inHit = !!hw && hw.show && slotNodes[0].visible && innerNodes[0].children.length > 0 &&
        time >= hw.start - 1e-4 && time <= hw.end + 1e-4;
      if (inHit) {
        actor.updateMatrixWorld(true);
        hitBox.setFromObject(innerNodes[0]);
        const worldToActor = actor.matrixWorld.clone().invert();
        hitBox.applyMatrix4(worldToActor);
        hitHelper.visible = !hitBox.isEmpty();
      } else {
        hitHelper.visible = false;
      }
    },
    dispose() {
      disposed = true;
      meshCache.forEach(releaseMesh);
      meshCache.clear();
      hitHelper.geometry.dispose();
      (hitHelper.material as any)?.dispose?.();
    },
  };
}
