// Optional, offline acceptance check for the user's configured archive.
// No model or derived animation is written to disk.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { openArchive } from './archive.mjs';
import { readClip } from '../web/clips.ts';
import { Object3D, Quaternion, Vector3 } from 'three';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { commandList } from '../web/library.ts';
import { makeGripSpan } from '../web/grip.ts';
import { probes, checkContact, checkMounts } from './checkGrips.mjs';
import { autoLoadout } from '../web/loadout.ts';
import { composeKombo, spliceClips, linkedReference } from '../web/kombo.ts';

const read = (file) => JSON.parse(readFileSync(file, 'utf8').replace(/^\uFEFF/, ''));
const { index, routes } = openArchive('.');
const rig = new Object3D();
for (const { name } of read('work/bindings.json').bones) {
  const node = new Object3D();
  node.name = name;
  rig.add(node);
}
assert.deepEqual(index.unavailable, []);
const root = read('studio.local.json').mk11ArchiveDir + '/web/public/data/';
const roster = read(root + 'roster.json').characters;
assert(roster.length > 0);
let clips = 0,
  commands = 0,
  kombos = 0,
  parts = 0,
  aliases = 0;
const missing = [];
let fittedClips = 0,
  fittedProps = 0,
  mounts = 0;
const joins = new Map([
  ['kan_attack4towards_3', [0, 'BackKick_3', 26]],
  ['mil_attack2towards_3', [1, 'BackPunch_3_2ndFrontKick', 19]],
  ['mil_attack4towards_3', [1, 'BackKick_3_2ndFrontKick', 31]],
]);
const lengths = {},
  notes = [];
for (const { code } of roster) {
  const c = index.characters.find((c) => c.code === code);
  const cat = routes.get(c?.catalogUrl)?.value;
  assert(cat?.motions.length, code + ' unavailable');
  const sheet = read(root + 'moves/' + code + '.json').moves;
  assert.deepEqual(
    cat.moves.map((m) => m.moveListId),
    sheet.map((m) => m.id),
    code + ' missing commands',
  );
  assert.equal(new Set(cat.motions.map((m) => m.id)).size, cat.motions.length);
  assert(cat.moves.every((m) => cat.motions.some((f) => f.id === m.id && f.url === m.url)));
  assert(routes.has(cat.reference.bodyUrl) && routes.has(cat.reference.animsUrl));
  assert(
    cat.weapons.some((w) => w.rank === 0),
    code + ' missing signature prop',
  );
  for (const w of cat.weapons) {
    assert(routes.has(w.url) || w.url.startsWith('/mk11/'), w.id);
    if (w.offhandUrl) assert(routes.has(w.offhandUrl));
  }
  commands += cat.moves.length;
  aliases += cat.moves.length - new Set(cat.moves.map((m) => m.id)).size;
  const samples = new Map();
  if (code === 'JAD')
    assert(
      cat.motions.some((m) => m.name === 'Spinning_Bo_Miss' && m.gripUrl),
      'staff spin must carry contact data',
    );
  for (const m of cat.motions) {
    const data = m.archive ? await routes.get(m.url).render() : read('work/runtime' + m.url);
    assert.equal(data.mk11.char, code);
    const anim = readClip(JSON.stringify(data), rig);
    if (m.gripUrl) {
      const props = await routes.get(m.gripUrl).render();
      for (const values of Object.values(props)) {
        assert(values.length >= 10 && values.length % 10 === 0 && values.every(Number.isFinite), m.name);
        fittedProps++;
      }
      if (Object.keys(props).length) fittedClips++;
      data.mk11.grips = [makeGripSpan(m.name, props, anim.duration)];
      if (code === 'JAD' && m.name === 'Spinning_Bo_Miss') {
        const { primary } = autoLoadout(cat, m, data.mk11, anim.duration);
        assert.match(primary.mode, /^grip/, 'staff spin must use measured contact');
      }
    }
    samples.set(m.id, { clip: anim, meta: data.mk11 });
    assert.equal(anim.tracks.length, 22);
    assert(data.mk11.rootMotion.positions.every(Number.isFinite));
    assert(data.mk11.peaks.every((t) => t >= 0 && t <= anim.duration + 0.0001));
    assert(Math.abs(anim.duration - m.duration) < 0.002, code + ' ' + m.name);
    for (const track of anim.tracks.slice(1)) {
      const q = track.values;
      for (let i = 0; i < q.length; i += 4)
        assert(
          Math.abs(Math.hypot(q[i], q[i + 1], q[i + 2], q[i + 3]) - 1) < 0.001,
          code + ' ' + m.name + ' ' + track.name,
        );
    }
    clips++;
  }
  // Check the reference GLB independently: a present canvas does not prove
  // that the earlier parts are present or that both views use the same cuts.
  const bytes = readFileSync(routes.get(cat.reference.animsUrl).file);
  const glb = await new GLTFLoader().parseAsync(
    bytes.buffer.slice(bytes.byteOffset, bytes.byteOffset + bytes.byteLength),
    '',
  );
  const refs = new Map(glb.animations.map((a) => [a.name.toLowerCase(), a]));
  const body = readFileSync(routes.get(cat.reference.bodyUrl).file);
  const bodyNodes = JSON.parse(body.subarray(20, 20 + body.readUInt32LE(12))).nodes;
  const playerNodes = read('work/bindings.json').bones;
  mounts += await checkMounts(cat, routes, bodyNodes, playerNodes);
  const bind = new Map(
    bodyNodes.map((n) => [
      n.name,
      {
        quaternion: new Quaternion().fromArray(n.rotation ?? [0, 0, 0, 1]),
        position: new Vector3().fromArray(n.translation ?? [0, 0, 0]),
      },
    ]),
  );
  if (probes[code]) {
    const move = cat.motions.find((m) => m.name === probes[code][0]);
    const { clip, meta } = samples.get(move.id);
    checkContact(cat, move, meta, clip, playerNodes, false);
    checkContact(cat, move, meta, refs.get(move.name.toLowerCase()), bodyNodes, true);
  }
  for (const m of commandList(cat)) {
    if (m.missingPart) continue;
    const { primary, secondary } = autoLoadout(cat, m, samples.get(m.parts?.at(-1)?.id ?? m.id).meta, m.duration);
    const w = cat.weapons.find((w) => w.id === primary.gearId);
    assert(w && primary.mode !== 'hidden', m.moveListId);
    if (m.weaponSlot) assert.equal(w.slot, m.weaponSlot, m.moveListId);
    if (w.paired) assert(secondary.gearId && primary.mode !== secondary.mode, m.moveListId);
  }
  const combos = commandList(cat).filter((m) => m.moveCategory === 'kombo');
  assert.equal(combos.length, sheet.filter((m) => m.category === 'kombo').length);
  for (const m of combos) {
    const id = m.moveListId;
    if (m.missingPart) {
      assert(!m.parts);
      missing.push(id);
      continue;
    }
    assert(m.parts?.length >= 2, id + ' plays a fragment');
    const raw = m.parts.map((p) => samples.get(p.id));
    const { clip, meta } = composeKombo(m, raw);
    const seq = meta.sequence;
    if (id === 'ran_attack2towards_1n3_4') {
      assert.deepEqual(
        seq.map((s) => s.startFrame),
        [0, 23, 40, 116],
      );
      assert(seq.every((s) => s.blendFrames === 0));
    }
    if (joins.has(id)) {
      const [idx, name, start] = joins.get(id);
      assert.equal(seq[idx].name, name, id);
      assert.equal(seq[1].startFrame, start, id);
      assert.equal(seq[1].blendFrames, 0, id);
      assert(!meta.sequenceNote, id);
      joins.delete(id);
    }
    if (raw.some((part) => part.meta.grips)) {
      assert.equal(meta.grips.length, seq.length, id);
      for (const [i, span] of meta.grips.entries()) {
        assert.equal(span.start, seq[i].startFrame / 60);
        assert.equal(span.end, seq[i].endFrame / 60);
        assert.equal(span.duration, raw[i].clip.duration);
        assert.equal(span.retain, raw[i].meta.grips?.[0]?.retain);
      }
    }
    assert.equal(seq.length, m.parts.length);
    assert.equal(seq[0].startFrame, 0);
    assert.equal(seq.at(-1).endFrame, meta.frames - 1);
    assert(clip.validate() && clip.duration > raw.at(-1).clip.duration, id);
    assert.equal(clip.tracks.length, 22);
    assert.equal(meta.rootMotion.times.length, meta.frames);
    assert.equal(meta.rootMotion.positions.length, 3 * meta.frames);
    assert(meta.rootMotion.positions.every(Number.isFinite));
    assert(meta.peaks.every((t) => t >= 0 && t <= clip.duration));
    for (const t of Object.values(meta.weaponTracks)) {
      assert(t.times.every((v, j) => v <= clip.duration && (!j || v > t.times[j - 1])));
      assert(t.positions.every(Number.isFinite) && t.rotations.every(Number.isFinite));
    }
    const source = seq.map((s) => refs.get(s.name.toLowerCase()) ?? linkedReference(s.name, meta, bind));
    assert(source.every(Boolean), id + ' missing reference segment');
    const ref = spliceClips(id, source, seq, true);
    assert(ref.validate() && ref.duration === clip.duration, id + ' reference timing');
    for (const [i, seg] of seq.entries()) {
      assert(seg.endFrame > seg.startFrame);
      if (i) assert.equal(seg.startFrame, seq[i - 1].endFrame);
      assert(!/^(Stance|EndOfRound)/i.test(seg.name), id + ' placeholder');
      assert.equal(seg.name, m.parts[i].name);
      const target = raw[i].clip;
      const frame = Math.max(seg.blendFrames, Math.floor((seg.endFrame - seg.startFrame) / 2));
      // Confirm actual source poses survive in both rigs at interior frames.
      for (const [baked, original] of [
        [ref, source[i]],
        [clip, target],
      ]) {
        const bones = baked.tracks.filter((track) => track.name.endsWith('.quaternion'));
        assert(bones.length >= 21, id);
        for (const bone of bones) {
          const originalTrack = original.tracks.find((t) => t.name === bone.name);
          const q = originalTrack.InterpolantFactoryMethodLinear().evaluate(frame / 60);
          const off = (seg.startFrame + frame) * 4;
          const dot = q.reduce((sum, v, k) => sum + v * bone.values[off + k], 0);
          assert(Math.abs(Math.abs(dot) - 1) < 0.002, id + ' mismatched pose at ' + seg.name + ' / ' + bone.name);
        }
      }
    }
    if (meta.sequenceNote) notes.push(id + ' ' + meta.sequenceNote);
    lengths[seq.length] = (lengths[seq.length] ?? 0) + 1;
    parts += seq.length;
    kombos++;
  }
  console.log('PASS', code, cat.moves.length, 'commands,', cat.motions.length, 'clips');
}
console.log('PASS · relative contacts', { fittedClips, fittedProps, mounts });
console.log('Unplayable commands', missing);
assert.deepEqual(missing, ['kit_attack2towards_2_2']);
assert.equal(joins.size, 0);
console.log('PASS · joined commands on both rigs', { kombos, parts, lengths, notes });
console.log('PASS · archive', { characters: roster.length, commands, aliases, clips });
