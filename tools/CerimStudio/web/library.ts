import {
  formatInputToken,
  MOVE_CATEGORY_LABELS,
  type Mk11Catalog,
  type Mk11MotionInfo,
  type SlotAssignment,
} from './weapon.ts';

export const motionKey = (m: Mk11MotionInfo) => m.moveListId || m.id;
export const motionTitle = (m: Mk11MotionInfo) => m.moveNameZh || m.moveName || m.name;
export function commandList(cat: Mk11Catalog) {
  return (
    cat.moves ?? cat.motions.filter((m) => m.inMoveList).sort((a, b) => (a.moveOrder ?? 9999) - (b.moveOrder ?? 9999))
  );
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
