// Install pose recognition independently from the optional local character.
import { copyFile, mkdir, readFile, readdir, writeFile } from 'node:fs/promises';
import './bootstrap.mjs';

const dir='work/runtime';
const file=dir+'/pose_landmarker_full.task';
const valid = bytes => bytes.length>1000000 && bytes.includes('pose_detector.tflite') && bytes.includes('pose_landmarks_detector.tflite');
if (!valid(await readFile(file).catch(()=>Buffer.alloc(0)))) {
  const res=await fetch('https://storage.googleapis.com/mediapipe-models/pose_landmarker/pose_landmarker_full/float16/1/pose_landmarker_full.task');
  if (!res.ok) throw new Error('下载姿态识别模型失败 '+res.status);
  const bytes=Buffer.from(await res.arrayBuffer());
  if (!valid(bytes)) throw new Error('姿态模型格式不正确');
  await writeFile(file,bytes);
}
await mkdir(dir+'/wasm',{recursive:true});
const wasm='node_modules/@mediapipe/tasks-vision/wasm';
for(const file of await readdir(wasm)) {
  if (/\.(js|wasm)$/.test(file)) await copyFile(wasm+'/'+file,dir+'/wasm/'+file);
}
console.log('本地姿态识别模型已就绪');
