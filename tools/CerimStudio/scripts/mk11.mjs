import { copyFileSync, existsSync, mkdirSync, readdirSync, readFileSync, writeFileSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { join, resolve } from 'node:path';

function parseArgs(argv) {
  const opts = { inspect: false, allAnims: false, rest: [] };
  for (let i = 0; i < argv.length; i++) {
    const a = argv[i];
    if (a === '--inspect') opts.inspect = true;
    else if (a === '--all-anims') opts.allAnims = true;
    else if (a.startsWith('--') && i + 1 < argv.length) {
      opts[a.slice(2)] = argv[++i];
    } else {
      opts.rest.push(a);
    }
  }
  return opts;
}

function readOptionalLocalConfig() {
  if (!existsSync('studio.local.json')) return {};
  return JSON.parse(readFileSync('studio.local.json', 'utf8').replace(/^\uFEFF/, ''));
}

function resolveDotnet() {
  const localDotnet = resolve('../../.dotnet/dotnet.exe');
  if (existsSync(localDotnet)) return localDotnet;
  return 'dotnet';
}

export function rebuildMk11Index(mk11Root = 'work/runtime/mk11') {
  mkdirSync(mk11Root, { recursive: true });
  const characters = [];
  for (const entry of readdirSync(mk11Root, { withFileTypes: true })) {
    if (!entry.isDirectory()) continue;
    const code = entry.name.toUpperCase();
    const catPath = join(mk11Root, entry.name, 'catalog.json');
    if (!existsSync(catPath)) continue;
    const cat = JSON.parse(readFileSync(catPath, 'utf8').replace(/^\uFEFF/, ''));
    if (cat.format !== 'cerim.mk11-workshop/1') continue;
    characters.push({
      code,
      name: typeof cat.charName === 'string' ? cat.charName : code,
      nameZh: typeof cat.charNameZh === 'string' ? cat.charNameZh : code,
      catalogUrl: `/mk11/${entry.name}/catalog.json`,
      weaponCount: Array.isArray(cat.weapons) ? cat.weapons.length : 0,
      motionCount: Array.isArray(cat.motions) ? cat.motions.length : 0,
    });
  }
  characters.sort((a, b) => a.code.localeCompare(b.code));
  const index = { format: 'cerim.mk11-index/1', characters };
  writeFileSync(join(mk11Root, 'index.json'), JSON.stringify(index, null, 2));
  return index;
}

if (import.meta.url === `file://${process.argv[1].replaceAll('\\', '/')}` ||
    process.argv[1]?.endsWith('mk11.mjs')) {
  const args = parseArgs(process.argv.slice(2));
  const cfg = readOptionalLocalConfig();
  const charCode = String(args.char || 'SCO').toUpperCase();
  const mk11GameDir = args['mk11-game-dir'] || cfg.mk11GameDir;
  const mk11ArchiveDir = args['mk11-archive-dir'] || cfg.mk11ArchiveDir;

  if (!mk11GameDir || String(mk11GameDir).startsWith('<') ||
      !mk11ArchiveDir || String(mk11ArchiveDir).startsWith('<')) {
    throw new Error('请在 studio.local.json 填写 mk11GameDir 和 mk11ArchiveDir，或通过 --mk11-game-dir / --mk11-archive-dir 传入。');
  }

  const dotnet = resolveDotnet();
  const project = resolve('mk11/Mk11StudioTool.csproj');

  if (args.inspect) {
    execFileSync(dotnet, [
      'run', '--project', project, '-c', 'Release', '--',
      '--inspect',
      '--char', charCode,
      '--mk11-game-dir', resolve(mk11GameDir),
      '--mk11-archive-dir', resolve(mk11ArchiveDir),
    ], { stdio: 'inherit' });
  } else {
    const bindings = resolve('work/bindings.json');
    if (!existsSync(bindings)) {
      throw new Error('缺少 work/bindings.json，请先运行 studio:import 或 studio:actor。');
    }
    const outDir = resolve('work/runtime/mk11', charCode);
    const cli = [
      'run', '--project', project, '-c', 'Release', '--',
      '--export-studio',
      '--char', charCode,
      '--mk11-game-dir', resolve(mk11GameDir),
      '--mk11-archive-dir', resolve(mk11ArchiveDir),
      '--cerim-bindings', bindings,
      '--out', outDir,
    ];
    if (args.gears) cli.push('--gears', String(args.gears));
    if (args.filter) cli.push('--filter', String(args.filter));
    if (args.allAnims) cli.push('--all-anims');
    if (args['tex-max-res']) cli.push('--tex-max-res', String(args['tex-max-res']));

    execFileSync(dotnet, cli, { stdio: 'inherit' });

    // Copy original MK11 character & animation GLBs for synchronized 2D side-plane reference view
    const archivePublic = join(resolve(mk11ArchiveDir), 'web', 'public');
    const refDir = join(outDir, 'ref');
    mkdirSync(refDir, { recursive: true });
    const reference = {};
    const refCandidates = [
      ['bodyUrl', 'body.glb', join(archivePublic, 'assets', charCode, 'meshes', `${charCode}_SKIN_A.glb`)],
      ['faceUrl', 'face.glb', join(archivePublic, 'assets', charCode, 'meshes', `${charCode}_FACE_A.glb`)],
      ['maskUrl', 'mask.glb', join(archivePublic, 'assets', charCode, 'gear', `${charCode}_GEAR_A_001.glb`)],
      ['animsUrl', 'anims.glb', join(archivePublic, 'assets', charCode, 'anims', `${charCode}_Anims.glb`)],
    ];
    for (const [key, fileName, srcFile] of refCandidates) {
      if (existsSync(srcFile)) {
        copyFileSync(srcFile, join(refDir, fileName));
        reference[key] = `/mk11/${charCode}/ref/${fileName}`;
      }
    }
    const catPath = join(outDir, 'catalog.json');
    if (existsSync(catPath) && Object.keys(reference).length > 0) {
      const cat = JSON.parse(readFileSync(catPath, 'utf8').replace(/^\uFEFF/, ''));
      cat.reference = reference;
      writeFileSync(catPath, JSON.stringify(cat, null, 2));
    }

    const index = rebuildMk11Index();
    console.log(`Updated work/runtime/mk11/index.json (${index.characters.length} character(s)).`);
  }
}
