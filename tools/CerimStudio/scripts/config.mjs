import { readFileSync } from 'node:fs';
import { resolve, relative, isAbsolute, sep } from 'node:path';

export function localConfig(...fields) {
  let cfg;
  try { cfg = JSON.parse(readFileSync('studio.local.json','utf8').replace(/^\uFEFF/,'')); }
  catch { throw new Error('请按 studio.example.json 填写本机 studio.local.json。'); }
  for (const key of fields) {
    if (typeof cfg[key] !== 'string' || !cfg[key].trim() || cfg[key].startsWith('<'))
      throw new Error('本地配置缺少 '+key);
  }
  return cfg;
}

export function catalogFile(root, url) {
  if (!url.startsWith('/game-assets/')) throw new Error('模型或图标不在图鉴资源目录');
  const file = resolve(root, url.slice('/game-assets/'.length));
  const rel = relative(root, file);
  if (isAbsolute(rel) || rel === '..' || rel.startsWith('..'+sep)) throw new Error('无效资源路径');
  return file;
}
