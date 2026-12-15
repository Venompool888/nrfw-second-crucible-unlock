import { execFile, execFileSync } from 'node:child_process';
import { existsSync, readFileSync, writeFileSync } from 'node:fs';
import { join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';

const run = promisify(execFile);
const helper = (base) => join(base, 'mk11/bin/Release/Mk11StudioTool.dll');
const dotnet = (base) =>
  existsSync(resolve(base, '../../.dotnet/dotnet.exe')) ? resolve(base, '../../.dotnet/dotnet.exe') : 'dotnet';
const read = (file) => JSON.parse(readFileSync(file, 'utf8').replace(/^\uFEFF/, ''));
const manifest = 'work/preview-links.json';
const known = {
  KAN: ['BackKick_3'],
  RAN: ['BackPunch_2_2ndSpec_Miss', 'BackPunch_2_2ndSpec_Hit'],
  MIL: ['BackPunch_3_2ndFrontKick', 'BackKick_3_2ndFrontKick'],
};

export function previewLinks(base) {
  try {
    const { mk11GameDir } = read(join(base, 'studio.local.json'));
    const rows = read(join(base, manifest));
    if (rows.format !== 1 || !mk11GameDir) return {};
    const pending = new Map();
    return {
      rows: rows.characters,
      local(code, name) {
        if (
          !known[code]?.includes(name) ||
          !existsSync(helper(base)) ||
          !existsSync(join(mk11GameDir, 'Asset', 'CHAR_' + code + '_ScriptAssets.xxx'))
        )
          return;
        return async () => {
          const id = code + '/' + name;
          if (!pending.has(id)) {
            const task = run(
              dotnet(base),
              [helper(base), '--preview-link', '--char', code, '--link', name, '--mk11-game-dir', mk11GameDir],
              { cwd: base, maxBuffer: 6 * 1024 * 1024, timeout: 20000, windowsHide: true },
            )
              .then(({ stdout }) => JSON.parse(stdout))
              .catch((e) => {
                pending.delete(id);
                throw e;
              });
            pending.set(id, task);
          }
          return pending.get(id);
        };
      },
    };
  } catch {
    return {};
  }
}

// Explicit local preparation. Cache only action names, lengths and attachment
// labels. Existing standalone studios don't need .NET or game files.
if (process.argv[1] && resolve(process.argv[1]) === fileURLToPath(import.meta.url)) {
  const base = process.cwd();
  const { mk11GameDir, mk11ArchiveDir } = read('studio.local.json');
  const roster = read(join(mk11ArchiveDir, 'web/public/data/roster.json')).characters;
  execFileSync(dotnet(base), ['build', 'mk11/Mk11StudioTool.csproj', '-c', 'Release', '-v:q'], {
    stdio: 'inherit',
  });
  const characters = {};
  for (const { code } of roster) {
    if (
      !/^[A-Z0-9]{3}$/.test(code) ||
      !existsSync(join(mk11GameDir, 'Asset', 'CHAR_' + code + '_ScriptAssets.xxx'))
    )
      continue;
    const { stdout } = await run(
      dotnet(base),
      [helper(base), '--preview-index', '--char', code, '--mk11-game-dir', mk11GameDir],
      { cwd: base, timeout: 30000, maxBuffer: 2 * 1024 * 1024, windowsHide: true },
    );
    const row = JSON.parse(stdout);
    if (row.code !== code) throw Error('Unexpected character');
    characters[code] = row;
    console.log(code, Object.keys(row.props).length, 'companion groups,', row.linked.length, 'local links');
  }
  writeFileSync(manifest, JSON.stringify({ format: 1, characters }));
}
