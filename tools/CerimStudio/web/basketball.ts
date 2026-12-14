import * as T from 'three';
import type { Document } from '@gltf-transform/core';

export const ballName = 'Basketball';
export const hasBall = (clip: T.AnimationClip) => clip.tracks.some(t => t.name === ballName + '.position');

// Leather and recessed channels in spherical coordinates. Match the native UV
// convention of SphereGeometry in the viewport and the exported glTF.
let skin: HTMLCanvasElement | undefined;
function texture() {
  if (skin) return skin;
  const canvas = document.createElement('canvas');
  const w = canvas.width = 1024, h = canvas.height = 512;
  const ctx = canvas.getContext('2d')!;
  const pixels = ctx.createImageData(w, h);
  let seed = 417;
  for (let j = 0; j < h; j++) {
    const theta = (j + .5) * Math.PI / h;
    const y = Math.cos(theta), r = Math.sin(theta);
    for (let i = 0; i < w; i++) {
      const u = (i + .5) * Math.PI * 2 / w;
      const x = -Math.cos(u) * r, z = Math.sin(u) * r;
      const distance = Math.min(Math.abs(x), Math.abs(y), Math.abs(Math.abs(y) - .32 - .48 * z * z));
      const leather = T.MathUtils.smoothstep(distance, .018, .039);
      seed = Math.imul(seed, 1664525) + 1013904223 | 0;
      const grain = (seed / 2147483648) * 14 + 5 * Math.cos(j * 2) * Math.sin(i * 2);
      const k = (j * w + i) * 4;
      pixels.data[k] = 27 + (202 + grain) * leather;
      pixels.data[k + 1] = 16 + (73 + grain) * leather;
      pixels.data[k + 2] = 12 + (9 + grain * .6) * leather;
      pixels.data[k + 3] = 255;
    }
  }
  ctx.putImageData(pixels, 0, 0);
  skin = canvas;
  return canvas;
}

export function createBall() {
  const map = new T.CanvasTexture(texture());
  map.colorSpace = T.SRGBColorSpace;
  map.wrapS = T.RepeatWrapping;
  map.flipY = false;
  const ball = new T.Mesh(new T.SphereGeometry(1, 64, 48),
    new T.MeshStandardMaterial({ map, roughness: .66, metalness: 0 }));
  const uv = ball.geometry.getAttribute('uv');
  for (let i = 0; i < uv.count; i++) uv.setY(i, 1 - uv.getY(i));
  ball.name = ballName;
  ball.scale.setScalar(0);
  ball.castShadow = ball.receiveShadow = true;
  return ball;
}

export async function writeBall(doc: Document, radius: number) {
  const mesh = createBall();
  const png = await new Promise<Blob>((ok, fail) => texture().toBlob(value => value ? ok(value) : fail(new Error('篮球贴图生成失败'))));
  const map = doc.createTexture('Leather').setMimeType('image/png').setImage(new Uint8Array(await png.arrayBuffer()));
  const material = doc.createMaterial('Basketball leather').setMetallicFactor(0).setRoughnessFactor(.66).setBaseColorTexture(map);
  const buffer = doc.getRoot().listBuffers()[0];
  const accessor = () => doc.createAccessor().setBuffer(buffer);
  const g = mesh.geometry;
  const prim = doc.createPrimitive().setMaterial(material)
    .setAttribute('POSITION', accessor().setType('VEC3').setArray(Float32Array.from(g.getAttribute('position').array)))
    .setAttribute('NORMAL', accessor().setType('VEC3').setArray(Float32Array.from(g.getAttribute('normal').array)))
    .setAttribute('TEXCOORD_0', accessor().setType('VEC2').setArray(Float32Array.from(g.getAttribute('uv').array)))
    .setIndices(accessor().setType('SCALAR').setArray(Uint16Array.from(g.index!.array)));
  const node = doc.createNode(ballName).setMesh(doc.createMesh(ballName).addPrimitive(prim)).setScale([radius,radius,radius]);
  doc.getRoot().listScenes()[0].addChild(node);
  g.dispose();
  mesh.material.map?.dispose();
  mesh.material.dispose();
}
