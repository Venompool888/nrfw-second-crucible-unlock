// A read-only local library, separate from Vite's publicDir and fs.allow.
// Requests only select exact, pre-registered resources. Never resolve request paths.
import { closeSync, createReadStream, openSync, readFileSync, readSync, realpathSync } from 'node:fs';
import { join, sep } from 'node:path';
import { archiveReader, attachmentBones } from './archiveRig.mjs';
import { previewLinks } from './previewLinks.mjs';
import { rosterGear } from './equipment.mjs';

const prefix = '/__studio/';
const readJson = (file) => JSON.parse(readFileSync(file, 'utf8').replace(/^\uFEFF/, ''));
const codePattern = /^[A-Z0-9]{2,8}$/;
function header(file) {
  const fd = openSync(file, 'r');
  try {
    const head = Buffer.alloc(20);
    readSync(fd, head);
    const len = head.readUInt32LE(12);
    if (head.toString('ascii', 0, 4) !== 'glTF' || head.toString('ascii', 16) !== 'JSON' || len > 32 * 1024 * 1024)
      throw Error('Invalid GLB header');
    const buf = Buffer.alloc(len);
    if (readSync(fd, buf) !== len) throw Error('Incomplete GLB header');
    return JSON.parse(buf.toString('utf8'));
  } finally {
    closeSync(fd);
  }
}

function safeFile(root, relative) {
  try {
    const file = realpathSync(join(root, relative));
    if (file.startsWith(root + sep)) return file;
  } catch {
    /* optional asset */
  }
}

function label(m) {
  if (m.nameZh) return m.nameZh;
  if (m.category === 'kombo') return '连段 ' + (m.inputs ?? []).join('');
  const match = /^(Standing|Crouching|Jump Forward|Forward|Back) (Front|Back) (Punch|Kick)/.exec(m.name);
  if (!match) return m.name;
  const direction = { Standing: '站立', Crouching: '下蹲', 'Jump Forward': '前跳', Forward: '前', Back: '后' };
  return direction[match[1]] + (match[2] === 'Front' ? '轻' : '重') + (match[3] === 'Punch' ? '拳' : '踢');
}

export function openArchive(base) {
  const links = previewLinks(base);
  const routes = new Map(),
    characters = [],
    unavailable = [];
  const send = (url, value) => {
    routes.set(url, { value });
    return url;
  };
  let root,
    roster = [],
    packs = [];
  try {
    const cfg = readJson(join(base, 'studio.local.json'));
    if (cfg.mk11ArchiveDir && !cfg.mk11ArchiveDir.startsWith('<')) {
      root = realpathSync(join(cfg.mk11ArchiveDir, 'web/public'));
      const entries = readJson(safeFile(root, 'data/roster.json')).characters;
      if (Array.isArray(entries)) roster = entries.filter((item) => typeof item?.code === 'string');
    }
  } catch {
    /* Optional, standalone packs still work. */
  }
  const runtime = join(base, 'work/runtime/mk11');
  try {
    const entries = readJson(join(runtime, 'index.json')).characters;
    if (Array.isArray(entries)) packs = entries.filter((p) => p && codePattern.test(p.code));
  } catch {
    /* no packs */
  }
  const packed = new Map(packs.map((p) => [p.code, p]));
  let recent;
  for (const person of roster) {
    const { code } = person;
    if (!codePattern.test(code)) continue;
    const url = prefix + code + '/';
    try {
      const sheet = readJson(safeFile(root, 'data/moves/' + code + '.json'));
      const animFile = safeFile(root, 'assets/' + code + '/anims/' + code + '_Anims.glb');
      const bodyFile = safeFile(root, person.baseModel);
      if (sheet.code !== code || !animFile || !bodyFile) throw Error('Missing input');
      const glb = header(animFile);
      const assetPrefix = 'assets/' + code + '/';
      const asset = (rel) => {
        if (typeof rel !== 'string') return;
        const portrait = rel === 'portraits/' + code + '.webp';
        if (
          !portrait &&
          (!rel.startsWith(assetPrefix) ||
            !/^(meshes|gear|anims|weapons)\/[\w.-]+\.glb$/.test(rel.slice(assetPrefix.length)))
        )
          return;
        const file = safeFile(root, rel);
        if (!file) return;
        const key = prefix + rel;
        routes.set(key, { file, type: portrait ? 'image/webp' : 'model/gltf-binary' });
        return key;
      };
      const main = asset(person.baseModel),
        anims = asset('assets/' + code + '/anims/' + code + '_Anims.glb');
      if (!main || !anims) throw Error('Invalid reference');
      const parts = person.outfits?.[0]?.parts ?? [];
      const gear = person.gearSlots ?? [];
      const mask = gear.find((g) => g.items?.[0]?.isSkinned && /mask/i.test(g.slotName))?.items[0];
      const reference = {
        bodyUrl: main,
        animsUrl: anims,
        maskUrl: asset(mask?.glb),
        parts: parts
          .filter((p) => p.slot !== 'body' && p.defaultVisible)
          .map((p) => asset(p.glb))
          .filter(Boolean),
      };
      let pack;
      if (packed.has(code)) {
        try {
          const file = readJson(join(runtime, code, 'catalog.json'));
          if (file.charCode === code && file.format === 'cerim.mk11-workshop/1') pack = file;
        } catch {
          /* use the archive */
        }
      }
      const weapons = rosterGear(person, asset, pack?.weapons);
      const motions = [...(pack?.motions ?? [])];
      const byName = new Map();
      for (const m of motions) if (!byName.has(m.name) || m.inMoveList) byName.set(m.name, m);
      for (const [i, clip] of glb.animations.entries()) {
        if (
          byName.has(clip.name) ||
          !clip.channels.some((c) => glb.nodes[c.target.node]?.name === 'Hips' && c.target.path === 'translation')
        )
          continue;
        const duration = Math.max(...clip.samplers.map((s) => glb.accessors[s.input].max?.[0] ?? 0));
        if (!(duration > 0 && duration <= 120)) continue;
        const info = {
          id: 'glb_' + clip.name,
          name: clip.name,
          sourceAnim: 'Archive.' + clip.name,
          category: '档案',
          url: url + 'clip/' + i + '.json',
          frames: Math.max(2, Math.round(duration * 60) + 1),
          fps: 60,
          duration,
          weaponTrackKeys: [],
          peaks: [],
          archive: true,
        };
        motions.push(info);
        byName.set(info.name, info);
        routes.set(info.url, {
          render: async () => {
            if (recent?.code !== code) {
              recent = {
                code,
                reader: archiveReader(animFile, header(bodyFile), readJson(join(base, 'work/bindings.json'))),
              };
            }
            const read = await recent.reader;
            return read(code, info);
          },
        });
      }
      const row = links.rows?.[code];
      for (const { name, frames, duration } of row?.linked ?? []) {
        const render = links.local(code, name);
        if (!render || byName.has(name)) continue;
        const sourceAnim = 'Attacks.' + name;
        const info = {
          id: 'linked_' + name,
          name,
          sourceAnim,
          category: 'Attacks',
          frames,
          duration,
          fps: 60,
          url: url + 'local/' + name + '.json',
          archive: true,
          linked: true,
          peaks: [],
          weaponTrackKeys: (row.props?.[sourceAnim] ?? []).map((k) => sourceAnim + '_' + k),
        };
        byName.set(name, info);
        routes.set(info.url, { render });
        motions.push(info);
      }
      const props = new Map();
      for (const [key, names] of Object.entries(row?.props ?? {})) {
        const name = key.slice(key.indexOf('.') + 1);
        if (!props.has(name) || key.startsWith('Attacks.')) props.set(name, { key, names });
      }
      const readGrips = links.gripReader?.(code);
      for (const [i, m] of motions.entries()) {
        const prop = props.get(m.name);
        if (!prop) continue;
        const key = row.props[m.sourceAnim] ? m.sourceAnim : prop.key;
        m.companions = row.props[key];
        if (!readGrips) continue;
        m.gripUrl = url + 'grips/' + i + '.json';
        routes.set(m.gripUrl, { render: () => readGrips(key) });
      }
      // Several commands can legitimately share a clip. Keep every command,
      // without duplicating the underlying animation or its editable slot ID.
      const moves = [];
      for (const [i, m] of sheet.moves.entries()) {
        // These two commands dispatch through Atk2Towards3Chores and
        // Atk4Towards3Chores. The root function also mentions a victory walk.
        const exact =
          m.id === 'mil_attack2towards_3'
            ? 'BackPunch_3_2ndFrontKick'
            : m.id === 'mil_attack4towards_3'
              ? 'BackKick_3_2ndFrontKick'
              : null;
        const clip = (exact && byName.get(exact)) || byName.get(m.animName);
        if (!clip) continue;
        const entry = {
          ...clip,
          leadIn: m.id === 'kan_attack4towards_3' ? byName.get('BackKick_3') : undefined,
          // The 1+3 grab starts in the clip labeled Miss. Its contact
          // frame enters Hit, which leads directly into the final kick.
          through:
            m.id === 'ran_attack2towards_1n3_4'
              ? ['BackPunch_2_2ndSpec_Miss', 'BackPunch_2_2ndSpec_Hit'].map((n) => byName.get(n) ?? null)
              : undefined,
          inMoveList: true,
          moveListId: m.id,
          moveOrder: i,
          moveName: m.name,
          moveNameZh: clip.moveNameZh && clip.moveListId === m.id ? clip.moveNameZh : label(m),
          inputs: m.inputs ?? [],
          moveCategory: m.category,
          weaponSlot: m.weaponSlot,
        };
        moves.push(entry);
        if (!clip.inMoveList && !(m.category === 'kombo' && /^(Stance|EndOfRound)/i.test(clip.name)))
          Object.assign(clip, entry);
      }
      if (!motions.length) throw Error('No playable clips');
      const catalog = {
        format: 'cerim.mk11-workshop/1',
        charCode: code,
        charName: person.name,
        charNameZh: person.nameZh,
        reference,
        weapons,
        attachmentBones: attachmentBones(header(bodyFile), readJson(join(base, 'work/bindings.json'))),
        motions,
        moves,
      };
      characters.push({
        code,
        name: person.name,
        nameZh: person.nameZh,
        portrait: asset('portraits/' + code + '.webp'),
        catalogUrl: send(url + 'catalog.json', catalog),
        weaponCount: weapons.length,
        motionCount: motions.length,
        moveCount: moves.length,
      });
      packed.delete(code);
    } catch {
      if (!packed.has(code)) unavailable.push(code);
    }
  }
  characters.push(...packed.values());
  const index = { format: 'cerim.mk11-index/1', characters, unavailable };
  send(prefix + 'index.json', index);
  return { index, routes };
}

export function archivePlugin(base) {
  return {
    name: 'cerim-local-library',
    apply: 'serve',
    configureServer(server) {
      let library;
      server.middlewares.use((req, res, next) => {
        const key = req.url?.split('?')[0];
        if (!key?.startsWith(prefix)) return next();
        const fail = (status) => {
          res.statusCode = status;
          res.end();
        };
        if (!['GET', 'HEAD'].includes(req.method)) return fail(405);
        if (
          !/^(127\.0\.0\.1|localhost)(:\d+)?$/.test(req.headers.host ?? '') ||
          (req.headers.origin && req.headers.origin !== 'http://' + req.headers.host) ||
          ['cross-site', 'same-site'].includes(req.headers['sec-fetch-site'])
        )
          return fail(403);
        res.setHeader('Cache-Control', 'no-store');
        res.setHeader('Cross-Origin-Resource-Policy', 'same-origin');
        res.setHeader('X-Content-Type-Options', 'nosniff');
        try {
          if (!library || key === prefix + 'index.json') library = openArchive(base);
          const entry = library.routes.get(key);
          if (!entry) return fail(404);
          res.setHeader('Content-Type', entry.type ?? 'application/json; charset=utf-8');
          if (req.method === 'HEAD') return res.end();
          if (entry.file)
            return createReadStream(entry.file)
              .on('error', () => fail(404))
              .pipe(res);
          if (!entry.render) return res.end(JSON.stringify(entry.value));
          entry
            .render()
            .then((data) => res.end(JSON.stringify(data)))
            .catch(() => fail(422));
        } catch {
          fail(500);
        }
      });
    },
  };
}
