// First start needs no game, catalog, save or download. A real actor, once
// prepared, always wins. Do not replace a partial import with a dummy rig.
import { existsSync } from 'node:fs';
import { mkdir } from 'node:fs/promises';

await mkdir('work/runtime',{recursive:true});
const required = ['work/runtime/actor.glb','work/runtime/actor.json','work/bindings.json'];
if (required.every(path => !existsSync(path))) {
  await import('./demo.mjs');
} else if (!required.every(existsSync)) {
  throw new Error('本机角色文件不完整，请重新运行 studio:import 或 studio:actor。');
}
