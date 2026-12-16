import {
  defaultAttachment,
  type Mk11Catalog,
  type Mk11MotionInfo,
  type Mk11MotionMeta,
  type SlotAssignment,
  type Mk11WeaponInfo,
  type WeaponAttachMode,
} from './weapon.ts';

import { gripTrack } from './grip.ts';
import { initialTiming } from './timing.ts';

// Last frame and first peak of the previously generated previews. Upgrade
// only untouched ranges. An edited end or an explicitly hidden model wins.
const former: Record<string, [number, number]> = {
  kan_attack4towards_3: [141, 11],
  mil_attack2towards_3: [92, 2],
  mil_attack4towards_3: [90, 12],
  ran_attack2towards_1n3_4: [127, 17],
};
export function outdatedPreview(slot: SlotAssignment, move: Mk11MotionInfo) {
  const old = former[move.moveListId ?? ''];
  return (
    old &&
    move.parts?.some((p) => p.linked) &&
    move.id === slot.clipId &&
    slot.sourceAnim === move.sourceAnim &&
    slot.trimStart === 0 &&
    Math.abs(slot.trimEnd * 60 - old[0]) < 0.01
  );
}
export function extendPreview(
  cat: Mk11Catalog,
  slot: SlotAssignment,
  move: Mk11MotionInfo,
  meta: Mk11MotionMeta,
  duration: number,
) {
  if (!outdatedPreview(slot, move)) return slot;
  const was = initialTiming(slot.trimEnd, former[move.moveListId!][1] / 60, 60);
  const next = initialTiming(duration, meta.peaks?.[0], meta.fps);
  const end = (a: SlotAssignment['primaryWeapon']) =>
    Math.abs(a.showEnd - slot.trimEnd) < 0.001 ? { ...a, showEnd: duration } : a;
  const gear =
    !slot.primaryWeapon.gearId && !slot.secondaryWeapon
      ? autoLoadout(cat, move, meta, duration)
      : { primary: end(slot.primaryWeapon), secondary: slot.secondaryWeapon && end(slot.secondaryWeapon) };
  const markers = (['hitStart', 'hitEnd', 'cancelTime'] as const).every((k) => Math.abs(was[k] - slot[k]) < 0.001)
    ? { hitStart: next.hitStart, hitEnd: next.hitEnd, cancelTime: next.cancelTime }
    : {};
  return { ...slot, ...markers, trimEnd: duration, primaryWeapon: gear.primary, secondaryWeapon: gear.secondary };
}

export function mountMode(
  gear: Mk11WeaponInfo,
  left = gear.hand === 'left',
  grips?: Mk11MotionMeta['grips'],
): WeaponAttachMode {
  if (grips?.some((span) => gripTrack(span, gear, left))) return left ? 'gripLeft' : 'gripRight';
  return gear.mount === 'skin' || gear.mount === 'head' ? 'equipped' : left ? 'leftHand' : 'rightHand';
}

const isProp = (s: string) => !/Sheath|Holster|Victim|KrushingBlow|Brutality|Projectile|Bolt/i.test(s);
function matches(gear: Mk11WeaponInfo, text: string) {
  return isProp(text) && gear.match?.split('|').some((token) => text.toLowerCase().includes(token.toLowerCase()));
}

// A command's explicit slot wins. Narrow down by actual companion names,
// then use that character's declared signature prop when no channel exists.
export function autoLoadout(
  cat: Mk11Catalog,
  move: Mk11MotionInfo,
  meta: Mk11MotionMeta,
  duration: number,
  preferred?: string,
) {
  const keys = Object.keys(meta.weaponTracks ?? {}).filter(isProp);
  const labels = [...(move.companions ?? []), ...keys].filter(isProp);
  const slot = move.weaponSlot?.toLowerCase();
  const options = cat.weapons;
  const find = (w: Mk11WeaponInfo) => labels.some((s) => matches(w, s));
  const slotItems = slot
    ? options.filter((w) => w.slot === slot || w.id.toLowerCase().includes('_' + slot + '_'))
    : [];
  const gear =
    slotItems.find(find) ??
    slotItems[0] ??
    options.find(find) ??
    options.find((w) => w.id === preferred) ??
    options.find((w) => w.rank === 0);
  const none = () => defaultAttachment('', 'hidden', duration);
  if (!gear) return { primary: none(), secondary: none() };
  const cues = labels.filter((s) => matches(gear, s));
  const left = cues.some((s) => /(?:_L|Left|FanL)(?:_|$)/i.test(s));
  const right = cues.some((s) => /(?:_R|Right|FanR)(?:_|$)/i.test(s));
  const paired = gear.paired || (left && right && gear.mount === 'palm');
  const side = paired ? gear.hand === 'left' : left !== right ? left : gear.hand === 'left';
  const primary = defaultAttachment(gear.id, mountMode(gear, side, meta.grips), duration);
  // A partial or unrelated track must not make the attachment disappear
  // during a different section of the string.
  const key = keys.find((k) => {
    const t = meta.weaponTracks![k];
    if (!matches(gear, k) || !t.times.length) return false;
    if (!t.spans) return true;
    let covered = 0;
    for (const [start, end] of t.spans) {
      if (start > covered + 1e-4) return false;
      covered = Math.max(covered, end);
    }
    return covered >= duration - 1e-4;
  });
  if (key && !paired && gear.mount === 'palm' && !primary.mode.startsWith('grip')) {
    primary.mode = 'track6dof';
    primary.companionKey = key;
  }
  const second =
    cat.charCode === 'JAC' && gear.mount === 'skin'
      ? options.find((w) => w.mount === 'skin' && w.slot !== gear.slot && w.rank !== undefined)
      : paired
        ? gear
        : undefined;
  const secondary = second ? defaultAttachment(second.id, mountMode(second, !side, meta.grips), duration) : none();
  return { primary, secondary };
}
