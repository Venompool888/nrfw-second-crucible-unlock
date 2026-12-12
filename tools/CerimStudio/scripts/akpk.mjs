import fs from 'node:fs/promises';

// Parse AKPK header (loose WEMs + embedded BNK DIDX/DATA memory WEMs) and return Map<mediaId, { offset, size }>
export async function parseAkpkIndex(pckPath) {
  const fh = await fs.open(pckPath, 'r');
  try {
    const head = Buffer.alloc(64);
    await fh.read(head, 0, 64, 0);
    if (head.toString('ascii', 0, 4) !== 'AKPK') throw new Error(`Not AKPK: ${pckPath}`);
    const langLen = head.readUInt32LE(12);
    const bnkLen = head.readUInt32LE(16);
    const wemLen = head.readUInt32LE(20);
    const map = new Map();

    // 1. Parse embedded BNKs (DIDX + DATA chunks)
    if (bnkLen >= 4) {
      const bnkTbl = Buffer.alloc(bnkLen + 16);
      await fh.read(bnkTbl, 0, bnkTbl.length, 28 + langLen);
      const bnkCount = bnkTbl.readUInt32LE(0);
      for (let i = 0; i < bnkCount; i++) {
        const base = 4 + i * 20;
        if (base + 20 > bnkTbl.length) break;
        const mult = bnkTbl.readUInt32LE(base + 4);
        const bnkSize = bnkTbl.readUInt32LE(base + 8);
        const startBlock = bnkTbl.readUInt32LE(base + 12);
        const bnkOff = startBlock * mult;
        const bnkHead = Buffer.alloc(Math.min(bnkSize, 2 * 1024 * 1024));
        await fh.read(bnkHead, 0, bnkHead.length, bnkOff);
        let pos = 0;
        let didxSlice = null;
        let dataBaseOff = -1;
        while (pos + 8 <= bnkHead.length) {
          const tag = bnkHead.toString('ascii', pos, pos + 4);
          const clen = bnkHead.readUInt32LE(pos + 4);
          if (tag === 'DIDX' && pos + 8 + clen <= bnkHead.length) {
            didxSlice = bnkHead.subarray(pos + 8, pos + 8 + clen);
          } else if (tag === 'DATA') {
            dataBaseOff = bnkOff + pos + 8;
            break;
          }
          pos += 8 + clen;
        }
        if (didxSlice && dataBaseOff >= 0) {
          const cnt = Math.floor(didxSlice.length / 12);
          for (let j = 0; j < cnt; j++) {
            const mid = didxSlice.readUInt32LE(j * 12);
            const relOff = didxSlice.readUInt32LE(j * 12 + 4);
            const size = didxSlice.readUInt32LE(j * 12 + 8);
            map.set(String(mid), { offset: dataBaseOff + relOff, size });
          }
        }
      }
    }

    // 2. Parse loose WEM table
    const wemOff = 28 + langLen + bnkLen;
    const tbl = Buffer.alloc(wemLen + 16);
    await fh.read(tbl, 0, tbl.length, wemOff);
    const count = tbl.readUInt32LE(0);
    for (let i = 0; i < count; i++) {
      const base = 4 + i * 20;
      if (base + 20 > tbl.length) break;
      const id = tbl.readUInt32LE(base);
      const mult = tbl.readUInt32LE(base + 4);
      const size = tbl.readUInt32LE(base + 8);
      const startBlock = tbl.readUInt32LE(base + 12);
      map.set(String(id), { offset: startBlock * mult, size });
    }
    return map;
  } finally {
    await fh.close();
  }
}
