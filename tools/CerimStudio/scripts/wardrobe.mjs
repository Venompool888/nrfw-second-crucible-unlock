// Read the local character preview only. Never write to the game or copy a save into the studio.
import { closeSync, mkdirSync, openSync, readFileSync, readdirSync, readSync, writeFileSync } from 'node:fs';
import { homedir } from 'node:os';
import { join } from 'node:path';
import { zstdDecompressSync } from 'node:zlib';

import { localConfig } from './config.mjs';

const { gameRoot, catalogRoot, characterName:name } = localConfig('gameRoot','catalogRoot','characterName');
const store = join(homedir(), 'AppData/LocalLow/Moon Studios/NoRestForTheWicked/DataStore');
const items = JSON.parse(readFileSync(join(catalogRoot,'data/items.json'), 'utf8'));
const byGuid = new Map(items.map(item => [item.guid, item]));
const meta = readFileSync(join(gameRoot, 'NoRestForTheWicked_Data/il2cpp_data/Metadata/global-metadata.dat'));
const headerSize = 28;
const dictSize = 110 * 1024;
const slots = { helmet: 'HelmDataAsset', body: 'BodyDataAsset', gloves: 'GlovesDataAsset', pants: 'PantsDataAsset' };
const fields = [
  'Beard', 'BeardTexture', 'ChinDown', 'ChinNarrow', 'EyebrowsDown', 'EyesCloser', 'EyesDown',
  'EyesSize', 'EyesTexture', 'FaceTexture', 'Hair', 'HairTexture', 'HeadTypeIndex', 'JawNarrow',
  'JawUp', 'LipsNarrow', 'MouthDown', 'MouthNarrow', 'NoseDown', 'NoseNarrow', 'PupilSize',
];

function readPreview(path) {
  const fd = openSync(path, 'r');
  try {
    const read = (length, offset) => {
      const buffer = Buffer.alloc(length);
      if (readSync(fd, buffer, 0, length, offset) !== length) throw new Error('角色预览数据不完整');
      return buffer;
    };
    const header = read(headerSize, 0);
    if (header.toString('ascii', 0, 7) !== 'CERIMAL' || header[7] !== 3) throw new Error('需要 CERIMAL v3 存档');
    const schemaSize = header.readUInt32LE(8);
    const frameSize = header.readUInt32LE(12);
    if (schemaSize > 65536 || frameSize > 65536) throw new Error('不支持的角色预览长度');
    const frame = read(frameSize, headerSize + schemaSize);
    if (frame.readUInt32LE(0) !== 0xfd2fb528 || (frame[4] & 3) !== 3) throw new Error('未知的角色压缩格式');
    const marker = Buffer.concat([Buffer.from('37a430ec', 'hex'), frame.subarray(5, 9)]);
    const start = meta.indexOf(marker);
    if (start < 0) throw new Error('本地游戏版本与存档的 Zstandard 字典不匹配');
    const data = zstdDecompressSync(frame, { dictionary: meta.subarray(start, start + dictSize), maxOutputLength: 65536 });
    if (data.toString('utf8', 3, 3 + (data[2] >> 3)) !== name) return;
    const schema = read(schemaSize, headerSize);
    let cursor = 0;
    for (const field of ['Helmet', 'Body', 'Gloves', 'Pants', 'Customization', 'Level', 'XP', 'Health',
      'Strength', 'Dexterity', 'Intelligence', 'Faith', 'Focus', 'Load', 'Stamina', 'Gold', ...fields, 'Gender']) {
      const index = schema.indexOf(String.fromCharCode(field.length) + field, cursor);
      if (index < 0) throw new Error(`角色预览结构变化，缺少 ${field}`);
      cursor = index + field.length + 1;
    }
    return data;
  } finally {
    closeSync(fd);
  }
}

function latestSaves() {
  const version = readdirSync(store).filter(s => /^\d+$/.test(s)).sort((a, b) => Number(b) - Number(a))[0];
  if (!version) throw new Error('未找到本地角色存档目录');
  const directory = join(store, version);
  return readdirSync(directory).filter(s => /_Character_[\da-f-]+\.cerimal$/i.test(s)).map(s => join(directory, s));
}

const candidates = process.argv[2] ? [process.argv[2]] : latestSaves();
const matches = candidates.map(readPreview).filter(Boolean);
if (matches.length !== 1) throw new Error(`找到 ${matches.length} 个 ${name}，请传入唯一匹配的 .cerimal 路径`);
const [data] = matches;
// CharacterMetadata ends in 4 AssetRefHeroItemData, 28 bytes of customization, and 48 bytes of stats.
// Use the tail so variable-length account and realm data never enter the output.
const customization = data.length - 48 - 28;
if (customization < 32) throw new Error('角色预览已截断');
const appearance = Object.fromEntries(fields.map((field, i) => [field, data[customization + i]]));
appearance.Gender = data.readUInt32LE(customization + 24);
const gender = ['Male', 'Female'][appearance.Gender];
if (!gender) throw new Error('未知角色体型');
const outfit = {};
for (const [i, [slot, expected]] of Object.entries(slots).entries()) {
  const guid = String(data.readBigUInt64LE(customization - 32 + i * 8));
  if (guid === '0') {
    outfit[slot] = null;
    continue;
  }
  const item = byGuid.get(guid);
  if (item?.assetClass !== expected) throw new Error(`物品清单与 ${slot} 槽位不符，请检查游戏及清单版本`);
  const { id, nameZh, prefabName, modelUrl, iconUrl } = item;
  outfit[slot] = { id, guid, nameZh, prefabName, modelUrl, iconUrl };
}
mkdirSync('work', { recursive: true });
const profile = { name, gender, appearance, slots: outfit };
writeFileSync('work/wardrobe.json', JSON.stringify(profile, null, 2) + '\n');
console.log(gender, Object.values(outfit).map(item => item?.nameZh ?? '未穿戴').join(' · '));
