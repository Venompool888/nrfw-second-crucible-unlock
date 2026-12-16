import {
  formatInputToken,
  MOVE_CATEGORY_LABELS,
  type Mk11Catalog,
  type Mk11MotionInfo,
  type SlotAssignment,
} from './weapon.ts';

export const motionKey = (m: Mk11MotionInfo) =>
  m.moveCategory === 'kombo' && !m.parts && !m.missingPart ? m.id : m.moveListId || m.id;
export const motionTitle = (m: Mk11MotionInfo) =>
  (m.moveCategory === 'kombo' && !m.parts && !m.missingPart ? '原片 · ' : '') +
  (m.moveNameZh || m.moveName || m.name);
const commands = new WeakMap<Mk11Catalog, Mk11MotionInfo[]>();

// An input can trigger a multi-hit recording. Match complete command prefixes,
// not individual button presses (directions and simultaneous buttons included).
function planCommand(m: Mk11MotionInfo, list: Mk11MotionInfo[], code: string): Mk11MotionInfo {
  if (m.moveCategory !== 'kombo' || !m.moveListId || !m.inputs?.length) return m;
  const inputs = m.inputs;
  const attack = (v: Mk11MotionInfo) => !/^(Stance|EndOfRound|Tpose|Walk|Block|Idle)/i.test(v.name);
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
  if (!parts.length && m.leadIn && attack(m.leadIn)) parts.push(m.leadIn);
  if (!parts.length || !attack(m)) {
    const missingPart =
      m.moveListId === 'kit_attack2towards_2_2'
        ? '→222 是输入前缀，未找到独立收招。完整指令为 →2222。'
        : !parts.length
          ? '缺少原始起手，未播放替代片段'
          : '缺少原始收招，未播放替代片段';
    return { ...m, id: 'kombo_' + m.moveListId, missingPart };
  }
  for (const segment of m.through ?? []) {
    if (!segment || !attack(segment))
      return { ...m, id: 'kombo_' + m.moveListId, missingPart: '缺少原始中间段，未播放替代片段' };
    if (segment.url !== parts.at(-1)?.url) parts.push(segment);
  }
  if (m.url !== parts.at(-1)?.url) parts.push(m);
  else notes.push('档案与较短指令共用收招，已去除重复片段');
  const id = 'kombo_' + m.moveListId;
  return {
    ...m,
    parts,
    companions: [...new Set(parts.flatMap((p) => p.companions ?? []))],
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
  const cmd = slot.moveListId && commandList(cat).find((m) => m.moveListId === slot.moveListId);
  if (
    cmd &&
    (cmd.missingPart ||
      (cmd.parts?.some((p) => p.linked) && slot.clipId !== cmd.id && slot.clipId !== cmd.parts.at(-1)?.id))
  )
    return undefined;
  return cmd && cmd.id === slot.clipId ? cmd : cat.motions.find((m) => m.id === slot.clipId);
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
