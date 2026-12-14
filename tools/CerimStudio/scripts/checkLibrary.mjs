// Optional, offline acceptance check for the user's configured archive.
// No model or derived animation is written to disk.
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { openArchive } from './archive.mjs';
import { readClip } from '../web/clips.ts';
import { Object3D } from 'three';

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
  aliases = 0;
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
  commands += cat.moves.length;
  aliases += cat.moves.length - new Set(cat.moves.map((m) => m.id)).size;
  for (const m of cat.motions) {
    const data = m.archive ? await routes.get(m.url).render() : read('work/runtime' + m.url);
    assert.equal(data.mk11.char, code);
    const anim = readClip(JSON.stringify(data), rig);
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
  console.log('PASS', code, cat.moves.length, 'commands,', cat.motions.length, 'clips');
}
console.log('PASS · archive', { characters: roster.length, commands, aliases, clips });
