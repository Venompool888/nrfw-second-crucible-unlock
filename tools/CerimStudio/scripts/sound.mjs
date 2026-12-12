// Prepare a local sound kit. Only the cut takes are served by the studio.
import { readFile, writeFile, mkdir, open, mkdtemp, rm } from 'node:fs/promises';
import { execFileSync } from 'node:child_process';
import path from 'node:path';
import { parseAkpkIndex } from './akpk.mjs';

import { localConfig } from './config.mjs';

const {gameRoot,vgmstream='vgmstream-cli'} = localConfig('gameRoot');
const root = path.join(gameRoot, 'NoRestForTheWicked_Data/StreamingAssets/Audio/GeneratedSoundBanks/Windows');
const dir = 'work/runtime/sound';
await mkdir(dir, {recursive:true});
const { SoundBanksInfo } = JSON.parse(await readFile(path.join(root,'SoundbanksInfo.json'), 'utf8'));
const main = SoundBanksInfo.SoundBanks.find(b => b.ShortName === 'Main');
const pack = path.join(root, 'Packages/Main.pck');
const index = await parseAkpkIndex(pack);
const rate = 48000;
const takes = {
  // Closed-mouth efforts, cut separately so their accents follow the pose.
  lift: ['emoteFisticuffsVOMale001', 2.233, 2.656],
  double: ['emoteFisticuffsVOMale001', 2.682, 3.165],
  light: ['emoteFisticuffsVOMale002', 1.34, 1.61],
  low: ['emoteFisticuffsVOMale006', 1.978, 2.257],
  short: ['emoteFisticuffsVOMale006', 2.306, 2.581],
  turn: ['emotePushupsVOMale003', 1.247, 1.706],
  return: ['emotePushupsVOMale003', 1.738, 2.173],
  toss: ['emotePushupsVOMale003', 3.67, 3.982],
  catch: ['emotePushupsVOMale006', 3.35, 3.642],
  gather: ['emotePushupsVOMale004', .476, .93],
  hitClosed1: ['emoteFisticuffsVOMale004', 1.023, 1.365],
  hitClosed2: ['emoteFisticuffsVOMale005', .765, 1.053],
  hitClosed3: ['emoteFisticuffsVOMale005', 1.112, 1.411],
  hitClosed4: ['emoteFisticuffsVOMale006', 1.256, 1.547],
  release: ['emotePushupsVOMale002', 1.822, 2.248],
  inhale: ['playerVOXMaleABreathHeavy008', .014, .403],
  exhale: ['playerVOXMaleABreathHeavy006', 0, .508],
};
function wav(samples, peak) {
  const bytes = Buffer.alloc(44+samples.length*2);
  bytes.write('RIFF'); bytes.writeUInt32LE(bytes.length-8,4); bytes.write('WAVEfmt ',8);
  bytes.writeUInt32LE(16,16); bytes.writeUInt16LE(1,20); bytes.writeUInt16LE(1,22);
  bytes.writeUInt32LE(rate,24); bytes.writeUInt32LE(rate*2,28);
  bytes.writeUInt16LE(2,32); bytes.writeUInt16LE(16,34);
  bytes.write('data',36); bytes.writeUInt32LE(bytes.length-44,40);
  let max=0;
  for (const v of samples) max=Math.max(max,Math.abs(v));
  if (!max) throw new Error('Empty sound');
  for(let i=0;i<samples.length;i++) bytes.writeInt16LE(Math.round(samples[i]*peak*32767/max),44+2*i);
  return bytes;
}

const tmp=await mkdtemp('work/sound-');
const fh=await open(pack,'r');
try {
  const decoded = new Map();
  for(const [key,[name,from,to]] of Object.entries(takes)){
    if(!decoded.has(name)){
      const media=main.Media.find(m=>m.ShortName===name+'.wav');
      const entry=media && index.get(media.Id);
      if(!entry) throw new Error('Missing Main.pck sound: '+name);
      const wem=Buffer.alloc(entry.size);
      await fh.read(wem,0,entry.size,entry.offset);
      await writeFile(tmp+'/take.wem',wem);
      execFileSync(vgmstream,['-i','-o',tmp+'/take.wav',tmp+'/take.wem'],{windowsHide:true});
      const b=await readFile(tmp+'/take.wav');
      if(b.readUInt32LE(24)!==rate || b.readUInt16LE(22)!==1 || b.readUInt16LE(34)!==16 || b.indexOf('data')<36)
        throw new Error('Expected mono 48 kHz PCM: '+name);
      decoded.set(name,b.subarray(b.indexOf('data')+8));
    }
    const b=decoded.get(name), start=Math.round(from*rate);
    const samples=new Float32Array(Math.round((to-from)*rate));
    // A short fade at either cut keeps the breath airy even at low volume.
    for(let i=0;i<samples.length;i++)
      samples[i]=b.readInt16LE(2*(start+i))*Math.min(1,i/360,(samples.length-1-i)/1450);
    await writeFile(dir+'/'+key+'.wav',wav(samples,.68));
  }
  // Four real, isolated impacts. Retain ~2 ms of pre-roll and vary the
  // room return. Origins and licence are in sounds/README.md.
  const pcm=execFileSync('ffmpeg',['-v','error','-i','scripts/sounds/dribble.mp3',
      '-af','highpass=f=48,bass=g=3:f=125','-ac','1','-ar',String(rate),'-f','s16le','-'],{windowsHide:true});
  const starts=[.162,1.536,3.009,4.647];
  for (const [i,time] of starts.entries()) {
    const samples=new Float32Array(.39*rate);
    const start=Math.round(time*rate);
    for(let j=0;j<samples.length;j++){
      const at=start+j;
      const onset=Math.min(1,j/65);
      const tail=Math.min(1,Math.max(0,(samples.length-j)/8700));
      let value=pcm.readInt16LE(2*at);
      for(const [ms,gain] of [[16,.135],[31,-.09],[49,.074],[72,.044],[92,-.032]]) {
        if(j>=ms*48) value+=gain*pcm.readInt16LE(2*(at-ms*48));
      }
      samples[j]=value*onset*tail*tail;
    }
    await writeFile(dir+'/ball'+(i+1)+'.wav',wav(samples,.88));
  }
} finally {
  await fh.close();
  await rm(tmp,{recursive:true,force:true});
}
console.log('动作音效已就绪 · '+Object.keys(takes).length+' 段呼吸与发力，4 种篮球触地声');
