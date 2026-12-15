import {
  formatInputToken,
  MOVE_CATEGORY_LABELS,
  type Mk11Catalog,
  type Mk11MotionInfo,
  type SlotAssignment,
} from './weapon.ts';

export const motionKey = (m: Mk11MotionInfo) =>
  m.moveCategory === 'kombo' && !m.parts ? m.id : m.moveListId || m.id;
export const motionTitle = (m: Mk11MotionInfo) =>
  (m.moveCategory === 'kombo' && !m.parts ? '原片 · ' : '') + (m.moveNameZh || m.moveName || m.name);
const commands = new WeakMap<Mk11Catalog, Mk11MotionInfo[]>();

// An input can trigger a multi-hit recording. Match complete command prefixes,
// not individual button presses (directions and simultaneous buttons included).
function planCommand(m: Mk11MotionInfo, list: Mk11MotionInfo[], code: string): Mk11MotionInfo {
  if (m.moveCategory !== 'kombo' || !m.moveListId || !m.inputs?.length) return m;
  const inputs = m.inputs;
  const attack = (v: Mk11MotionInfo) => !/^(Stance|EndOfRound|Tpose|Walk|Block|Idle)/i.test(v.name);
  const normals = list.filter((p) => p.moveCategory === 'normal' && attack(p));
  const prior = list.filter(
    (p) =>
      (p.moveCategory === 'normal' || p.moveCategory === 'kombo') &&
      attack(p) &&
      p.inputs?.length &&
      p.inputs.length < inputs.length &&
      p.inputs.every((t, i) => t === inputs[i]),
  );
  const parts: Mk11MotionInfo[] = [];
  const notes: string[] = [];
  for (let n = 1; n < inputs.length; n++) {
    const candidates = prior.filter((p) => p.inputs!.length === n);
    const p =
      candidates.find((v) => v.moveListId && m.moveListId!.startsWith(v.moveListId + '_')) ??
      (candidates.length === 1 ? candidates[0] : undefined);
    if (p && p.url !== parts.at(-1)?.url) parts.push(p);
  }
  if (!parts.length) {
    const button = inputs.find((v) => /^[1-4]$/.test(v));
    const opener = normals.find((p) => p.inputs?.length === 1 && p.inputs[0] === button);
    if (opener) {
      parts.push(opener);
      notes.push('档案缺少起手，以同键普攻近似预览');
    }
  }
  if (!attack(m)) {
    // Some archives use idle or a victory walk as a placeholder. Never
    // accidentally use it as a strike, including as another move's prefix.
    const longer = list.filter(
      (p) =>
        p.moveCategory === 'kombo' &&
        attack(p) &&
        p.moveListId?.startsWith(m.moveListId + '_') &&
        inputs.every((v, i) => v === p.inputs?.[i]),
    );
    const replacement =
      longer.length === 1
        ? longer[0]
        : normals.find((p) => p.inputs?.length === 1 && p.inputs[0] === inputs.at(-1));
    if (replacement) parts.push(replacement);
    notes.push(replacement ? '档案缺少收招，使用同角色相近片段预览' : '档案缺少收招');
  } else if (m.url !== parts.at(-1)?.url) parts.push(m);
  else notes.push('档案与较短指令共用收招，已去除重复片段');
  if (!parts.length) return m;
  const stem = parts[1]?.name.match(/^(.+)_2nd/)?.[1];
  const openerCandidate =
    stem && !parts[0].name.startsWith(stem) ? normals.find((p) => p.name === stem) : undefined;
  const id = 'kombo_' + m.moveListId;
  return {
    ...m,
    parts,
    openerCandidate,
    id,
    url: 'kombo:' + code + '/' + id,
    sourceAnim: 'Kombo.' + m.moveListId,
    sequenceNote: notes.join('。') || undefined,
    weaponTrackKeys: [...new Set(parts.flatMap((p) => p.weaponTrackKeys))],
  };
}

export function commandList(cat: Mk11Catalog) {
  const cached = commands.get(cat);
  if (cached) return cached;
  const raw =
    cat.moves ??
    cat.motions.filter((m) => m.inMoveList).sort((a, b) => (a.moveOrder ?? 9999) - (b.moveOrder ?? 9999));
  const result = raw.map((m) => planCommand(m, raw, cat.charCode));
  commands.set(cat, result);
  return result;
}

export function slotMotion(cat: Mk11Catalog, slot: SlotAssignment) {
  return (
    (slot.moveListId && commandList(cat).find((m) => m.id === slot.clipId && m.moveListId === slot.moveListId)) ||
    cat.motions.find((m) => m.id === slot.clipId)
  );
}
export function category(m: Mk11MotionInfo) {
  return MOVE_CATEGORY_LABELS[m.moveCategory ?? ''] || m.moveCategory || m.category;
}
const fold = (s: string) =>
  s
    .normalize('NFKC')
    .replace(/[，,·+\s_-]/g, '')
    .toLowerCase();
export function matchesMove(m: Mk11MotionInfo, text: string) {
  const query = fold(text);
  if (!query) return true;
  const tokens = m.inputs ?? [];
  const inputs = [tokens.join(''), tokens.map(formatInputToken).join('')];
  const names = [m.name, m.sourceAnim, m.moveName, m.moveNameZh, category(m)];
  return [...inputs, ...names].some((s) => s && fold(s).includes(query));
}
export function matchesCharacter(c: { name?: string; nameZh?: string; code: string }, text: string) {
  const names = [c.code, c.nameZh, c.name];
  if (c.code === 'JAD') names.push('捷德');
  return names.some((n) => n && fold(n).includes(fold(text)));
}
export function stored(key: string) {
  try {
    return localStorage.getItem('cerim.workshop.' + key);
  } catch {
    return null;
  }
}
export function remember(key: string, value: string) {
  try {
    localStorage.setItem('cerim.workshop.' + key, value);
    return true;
  } catch {
    return false;
  }
}
