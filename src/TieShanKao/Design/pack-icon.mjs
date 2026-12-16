// Pack the authored RGBA artwork for the wheel's white, tintable sprites.
// Convert sRGB white pigment to linear coverage before filtering the alpha mask.
import sharp from 'sharp';
import path from 'node:path';
import { mkdir } from 'node:fs/promises';
const file = name => path.join(import.meta.dirname, name);
const stem = 'TieShanKaoGestureIcon';
const { data, info: { width, height } } = await sharp(file(stem+'-source.png'))
  .ensureAlpha().raw().toBuffer({resolveWithObject:true});
const mask = Buffer.alloc(width*height);
let x0 = width, y0 = height, x1 = 0, y1 = 0;
function linear(x) {
  const v = x / 255;
  return v <= .04045 ? v/12.92 : ((v+.055)/1.055)**2.4;
}
for (let j=0; j<mask.length; j++) {
  const i = 4*j;
  const coverage = data[i+3] * (.2126*linear(data[i]) + .7152*linear(data[i+1]) + .0722*linear(data[i+2]));
  mask[j] = Math.round(coverage);
  if (coverage > 32) {
    const x = j%width, y = Math.floor(j/width);
    x0=Math.min(x0,x); x1=Math.max(x1,x); y0=Math.min(y0,y); y1=Math.max(y1,y);
  }
}
const side = Math.ceil(Math.max(x1-x0+1,y1-y0+1)*128/120);
const left = Math.round((x0+x1+1-side)/2), top = Math.round((y0+y1+1-side)/2);
await mkdir(file('../Assets'),{recursive:true});
for(const size of [128,256]) {
  const alpha=await sharp(mask,{raw:{width,height,channels:1}})
    .extract({left,top,width:side,height:side}).resize(size,size).greyscale().raw().toBuffer();
  const rgba=Buffer.alloc(size*size*4,255);
  for(let k=0;k<alpha.length;k++)rgba[k*4+3]=alpha[k];
  const out=file(size===128 ? '../Assets/'+stem+'.png' : stem+'-256.png');
  await sharp(rgba,{raw:{width:size,height:size,channels:4}}).png({compressionLevel:9}).toFile(out);
}
