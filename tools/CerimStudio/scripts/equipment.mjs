// Map archive prop labels to the local roster's slots. Only declared
// scene props participate. Never select a random first mesh or a costume.
const loadouts = {
  SCO: ['b:Sword|Katana', 'c:Spear|Kunai|Dart'],
  SUB: ['b:Axe', 'OnoAxe_A:OnoAxe', 'LargeAxe_A_BladeNHandle:LargeAxe'],
  LIU: ['b:Nunch'],
  RAI: ['b:Staff'],
  JOH: ['BrassKnuckles_A:Knuckle', 'c:Wrap'],
  SON: ['b:Glove', 'GarroteWire_A:Garrote', 'Grenade_A:Grenade'],
  CAS: ['a:Pistol'],
  JAX: ['a:Bionic', 'c:GrenadeLauncher|Thumper'],
  JAC: ['a:Gauntlet', 'b:Battery|Barrier'],
  KIT: ['b:Fan', 'c:Sai'],
  JAD: ['c:Staff', 'b:Glaive|Rang'],
  KUN: ['a:Hat'],
  KAB: ['b:HookSword', 'SawBlade_A:SawBlade'],
  KAN: ['c:CombatKnife|Knife|Shank', 'TrickKnife_A:TrickKnife'],
  ERR: ['c:Revolver', 'b:Rifle'],
  BAR: ['a:Blade', 'c:Banner'],
  DVO: ['HandSpike_A:HandSpike', 'a:Ovipositor'],
  KOT: ['a:Sword|Macana', 'b:SnakeHook|Sickle', 'SunDisc_A:SunDisc'],
  SKA: ['b:Knife|Dagger', 'BloodScythe_A:Scythe', 'BloodSword_A:Sword', 'BloodSpear_A:Spear', 'BloodWhip_A:Whip'],
  NOO: ['b:Sickle'],
  FRO: ['Iceblade_A:Iceblade', 'IceDrill_A:IceDrill', 'IceDagger_A:IceDagger', 'IceShuriken_A:Shuriken'],
  CET: ['c:Tendril', 'Boulder_A:Boulder|ThrowRock'],
  KOL: ['c:Thurible|Chain|Mace', 'Shotel_A:Shotel', 'Kukri_A:Kukri', 'Chakram_A:Chakram', 'Bola_A:Bola'],
  TER: ['a:KnuckleDuster', 'Hammer_A:Hammer', 'Scimitar:Scimitar'],
  SHA: ['a:Hammer', 'c:Spear|Lance'],
  SHT: ['b:Scroll', 'NinjaSpear_A:NinjaSpear'],
  NIT: ['c:Tomahawk', 'b:WarClub', 'Bow_A:Bow', 'BowieKnife_A:Knife'],
  SIN: ['c:Naganata|Naginata|KwanDao'],
  TRM: ['b:Shotgun', 'SMG_A:SMG', 'Knife_A:Knife', 'c:Grenade'],
  JOK: ['b:Cane', 'c:JackInTheBox', 'BoxingGloves_A:BoxingGlove', 'Knife_A:Knife'],
  SPA: ['FightlineQuadChain_A:QuadChain', 'Mace_A:Mace', 'Axe_A:Axe', 'SMG_A:SMG'],
  FUJ: ['b:Sword|Kenshin', 'a:Crossbow'],
  SHE: ['b:Shield', 'c:DragonBlade'],
  ROB: ['b:Pistol|Auto9', 'RiotShield_A:RiotShield', 'ArmCannon_A:ArmCannon', 'DataSpike_A:DataSpike'],
  MIL: ['c:Sai'],
  RAN: ['b:Katar'],
  RAM: ['b:Knife', 'c:Bow', 'M60_A:M60'],
};

// Usable handle intervals in the local model's Z coordinates, excluding
// caps and wide ends. Other props use their own grab_location socket.
const shafts = {
  JAD: { gear_c: [-0.95, 0.95] },
  RAI: { gear_b: [-0.94, 0.94] },
  SHA: { gear_a: [-0.21, 0.71] },
  SIN: { gear_c: [-0.9, 0.75] },
};
const triple = (v, def = [0, 0, 0]) => (v?.length === 3 && v.every(Number.isFinite) ? v : def);
const grip = (p) => ({ pos: triple(p.offset), rotation: triple(p.rotation), scale: triple(p.scale, [1, 1, 1]) });

export function rosterGear(person, asset, pack = []) {
  const { code } = person;
  const out = new Map(pack.map((w) => [w.id, w]));
  const groups = person.gearSlots ?? [];
  const rules = loadouts[code] ?? [];
  const used = new Set();
  function add(item, slot, rank, match) {
    if (!item?.glb || used.has(item.glb)) return;
    const url = asset(item.glb);
    if (!url) return;
    used.add(item.glb);
    const id = item.glb
      .split('/')
      .at(-1)
      .replace(/\.glb$/i, '');
    const second = item.subParts?.find((s) => s.role === 'offhand');
    const opposite = second && asset(second.glb);
    const hand = item.handSide === 'left' ? 'left' : 'right';
    const paired = !!opposite || (code === 'MIL' && slot === 'gear_c');
    const defaultLabel = item.nameZh || item.name || id;
    // The catalog labels these two meshes as costume parts, but their
    // scene joints are SaiEnd and StringLatch respectively.
    const name =
      code === 'MIL' && slot === 'gear_c' ? '双叉' : code === 'FUJ' && slot === 'gear_a' ? '弩' : defaultLabel;
    out.set(id, {
      id,
      name,
      url,
      slot,
      rank,
      shaft: shafts[code]?.[slot],
      match,
      hand,
      paired,
      offhandUrl: opposite,
      right: grip(item),
      left: grip(second ?? item),
      mount: item.isSkinned ? 'skin' : item.attachBone === 'Head' ? 'head' : 'palm',
    });
  }
  for (const [rank, rule] of rules.entries()) {
    const [key, match] = rule.split(':');
    if (key.length === 1) {
      const group = groups.find((g) => g.slotId === 'gear_' + key);
      for (const item of group?.items ?? []) add(item, group.slotId, rank, match);
    } else {
      const item = person.extraWeapons?.find((p) => p.name?.toLowerCase() === (code + '_' + key).toLowerCase());
      add(item, undefined, rank, match);
    }
  }
  for (const group of groups)
    for (const item of group.items ?? [])
      if (!item.isSkinned && item.handSide) add(item, group.slotId, undefined, undefined);
  return [...out.values()].sort((a, b) => (a.rank ?? 999) - (b.rank ?? 999));
}
