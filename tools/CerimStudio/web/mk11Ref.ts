import * as T from 'three';
import { spliceClips } from './kombo.ts';
import type { KomboSegment } from './weapon.ts';
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';

export type Mk11RefAssets = {
  bodyUrl: string;
  parts?: string[];
  faceUrl?: string;
  maskUrl?: string;
  animsUrl: string;
};

function rebindPart(root: T.Object3D, partScene: T.Object3D, boneMap: Map<string, T.Bone>) {
  partScene.updateMatrixWorld(true);
  // Face, hair and clothing can have extra joints not present on the body.
  // Keep those subtrees on the animated parent instead of their static rig.
  const extra: T.Bone[] = [];
  partScene.traverse(node => {
    if (node instanceof T.Bone && !boneMap.has(node.name)) extra.push(node);
  });
  for (const bone of extra) {
    const parent=bone.parent && boneMap.get(bone.parent.name);
    if (parent) parent.attach(bone);
  }
  for (const bone of extra) boneMap.set(bone.name,bone);
  const toAttach: T.Object3D[] = [];
  partScene.traverse(node => {
    if (node instanceof T.SkinnedMesh) {
      node.castShadow = true;
      node.receiveShadow = true;
      node.frustumCulled = false;
      const oldSkel = node.skeleton;
      const bones = oldSkel.bones.map(b => boneMap.get(b.name) ?? b);
      node.bind(new T.Skeleton(bones, oldSkel.boneInverses), node.bindMatrix.clone());
      toAttach.push(node);
    }
  });
  for (const mesh of toAttach) root.add(mesh);
}

export async function loadMk11RefStage(host: HTMLDivElement, assets: Mk11RefAssets, signal?: AbortSignal) {
  const loader = new GLTFLoader();
  const [bodyGltf, animsGltf, ...parts] = await Promise.all([
    loader.loadAsync(assets.bodyUrl),
    loader.loadAsync(assets.animsUrl),
    ...[assets.faceUrl, assets.maskUrl, ...(assets.parts ?? [])].flatMap(url =>
      url ? [loader.loadAsync(url).catch(() => undefined)] : []),
  ]);

  signal?.throwIfAborted();
  const body = bodyGltf.scene;
  const scene = new T.Scene();
  const renderer = new T.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' });
  renderer.setPixelRatio(Math.min(2, devicePixelRatio));
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = T.PCFSoftShadowMap;
  const canvas = renderer.domElement;
  host.append(canvas);

  // Subtle dark fighting-stage backdrop & 2D ground fight-line
  const bg = new T.Mesh(
    new T.PlaneGeometry(2, 2),
    new T.ShaderMaterial({
      vertexShader: 'varying vec2 v; void main(){v=uv; gl_Position=vec4(position.xy,1.,1.);}',
      fragmentShader: [
        'varying vec2 v;',
        'void main(){',
        'vec3 top = vec3(.065,.085,.095);',
        'vec3 bot = vec3(.14,.17,.18);',
        'vec3 c = mix(bot, top, smoothstep(.15, .95, v.y));',
        'gl_FragColor = vec4(c, 1.);}',
      ].join('\n'),
      depthTest: false,
      depthWrite: false,
    }),
  );
  bg.frustumCulled = false;
  bg.renderOrder = -100;
  scene.add(bg);

  scene.add(new T.HemisphereLight(0xfff4e6, 0x7e8d98, 1.55));
  const key = new T.DirectionalLight(0xffe6c2, 2.4);
  key.position.set(-2.5, 4.2, 2.5);
  key.castShadow = true;
  key.shadow.mapSize.set(1024, 1024);
  key.shadow.normalBias = 0.01;
  Object.assign(key.shadow.camera, { left: -3.5, right: 3.5, top: 3.5, bottom: -3.5, near: 0.3, far: 14 });
  const rim = new T.DirectionalLight(0xffb46b, 2.4);
  rim.position.set(2.5, 2.5, -2.5);
  scene.add(key, rim);

  const shadowFloor = new T.Mesh(new T.PlaneGeometry(30, 30), new T.ShadowMaterial({ opacity: 0.38, color: 0x050708 }));
  shadowFloor.rotation.x = -Math.PI / 2;
  shadowFloor.position.y = -0.004;
  shadowFloor.receiveShadow = true;
  const lineMat = new T.LineBasicMaterial({ color: 0xe9c790, transparent: true, opacity: 0.48 });
  const pts: number[] = [-3, 0.002, 0, 5, 0.002, 0];
  for (let z = -2; z <= 4; z++) {
    pts.push(0, 0.002, z, 0, 0.002, z);
    pts.push(-0.25, 0.002, z, 0.25, 0.002, z);
  }
  const fightLinePts = [-0.25, 0.002, -2, -0.25, 0.002, 4, 0.25, 0.002, -2, 0.25, 0.002, 4, ...pts];
  const fightGrid = new T.LineSegments(
    new T.BufferGeometry().setAttribute('position', new T.Float32BufferAttribute(fightLinePts, 3)),
    lineMat,
  );
  scene.add(shadowFloor, fightGrid);

  const boneMap = new Map<string, T.Bone>();
  body.traverse(node => {
    if (node instanceof T.Bone) boneMap.set(node.name, node);
    if (node instanceof T.Mesh) {
      node.castShadow = true;
      node.receiveShadow = true;
      node.frustumCulled = false;
    }
  });
  body.updateMatrixWorld(true);
  for (const part of parts) if (part) rebindPart(body, part.scene, boneMap);
  scene.add(body);

  const weaponGroup = new T.Group();
  const rightHand = boneMap.get('RightHand') ?? body;
  const leftHand = boneMap.get('LeftHand') ?? body;
  rightHand.add(weaponGroup);
  const weaponCache = new Map<string, Promise<T.Group>>();
  let currentWeaponUrl = '';
  let weaponGen = 0;
  let disposed = false;

  const hips = boneMap.get('Hips');
  const clipsByName = new Map<string, T.AnimationClip>();
  for (const c of animsGltf.animations) clipsByName.set(c.name.toLowerCase(), c);

  const mixer = new T.AnimationMixer(body);
  let activeAction: T.AnimationAction | undefined;
  let activeClipName = '';
  let priorHipsZ = 0;

  const camera = new T.PerspectiveCamera(26, 1, 0.02, 100);
  const controls = new OrbitControls(camera, canvas);
  controls.minDistance = 1.2;
  controls.maxDistance = 12;
  controls.maxPolarAngle = Math.PI * 0.53;
  controls.enableDamping = true;

  function reset2D() {
    const hz = hips ? hips.getWorldPosition(new T.Vector3()).z : 0;
    const zFocus = hz + 0.08;
    controls.target.set(0, 1.0, zFocus);
    // Camera on -X looking toward +X: +Z facing direction points right (2D Player-1 view)
    camera.position.set(-5.8, 1.12, zFocus);
    controls.update();
  }

  const resize = new ResizeObserver(() => {
    const { clientWidth: w, clientHeight: h } = host;
    if (!w || !h) return;
    camera.aspect = w / h;
    camera.fov = 2 * Math.atan(Math.tan(13 * Math.PI / 180) / Math.min(1, camera.aspect / .86)) * 180 / Math.PI;
    camera.updateProjectionMatrix();
    renderer.setSize(w, h);
  });
  resize.observe(host);
  reset2D();

  return {
    reset2D,
    hasMove(animName: string) {
      return clipsByName.has(animName.toLowerCase());
    },
    setMove(animName: string, sequence?: KomboSegment[]): boolean {
      if (disposed) return false;
      const keyName = sequence ? JSON.stringify(sequence) : animName.toLowerCase();
      if (activeClipName === keyName && activeAction) return true;
      const parts = sequence?.map(s=>clipsByName.get(s.name.toLowerCase()));
      let clip = clipsByName.get(keyName);
      if (sequence && parts?.every((p):p is T.AnimationClip=>!!p)) {
        try { clip = spliceClips(animName,parts,sequence,true); }
        catch { /* A mismatched reference pack must not stop the target rig. */ }
      }
      if (!clip) {
        if (activeAction) {
          activeAction.stop();
          mixer.uncacheClip(activeAction.getClip());
          activeAction = undefined;
        }
        activeClipName = '';
        return false;
      }
      if (activeAction) {
        activeAction.stop();
        mixer.uncacheClip(activeAction.getClip());
      }
      activeClipName = keyName;
      activeAction = mixer.clipAction(clip);
      activeAction.setLoop(T.LoopOnce, 1).play();
      activeAction.clampWhenFinished = activeAction.paused = true;
      priorHipsZ = hips ? hips.getWorldPosition(new T.Vector3()).z : 0;
      reset2D();
      return true;
    },
    setWeapon(url: string | null, hand: 'right' | 'left' = 'right') {
      if (disposed) return;
      const targetBone = hand === 'left' ? leftHand : rightHand;
      if (weaponGroup.parent !== targetBone) targetBone.add(weaponGroup);
      const next = url ?? '';
      if (!next) {
        currentWeaponUrl = '';
        weaponGroup.visible = false;
        return;
      }
      weaponGroup.visible = true;
      if (currentWeaponUrl === next) return;
      currentWeaponUrl = next;
      const gen = ++weaponGen;
      while (weaponGroup.children.length) weaponGroup.remove(weaponGroup.children[0]);
      let p = weaponCache.get(next);
      if (!p) {
        p = loader.loadAsync(next).then(g => {
          g.scene.traverse(n => {
            if (n instanceof T.Mesh) {
              n.castShadow = true;
              n.frustumCulled = false;
            }
          });
          return g.scene;
        });
        weaponCache.set(next, p);
      }
      void p.then(proto => {
        if (gen !== weaponGen || currentWeaponUrl !== next) return;
        while (weaponGroup.children.length) weaponGroup.remove(weaponGroup.children[0]);
        weaponGroup.add(proto.clone(true));
      }).catch(() => {});
    },
    draw(time: number) {
      if (disposed) return;
      if (activeAction) {
        const clipDur = activeAction.getClip().duration;
        activeAction.time = Math.max(0, Math.min(clipDur, time));
        mixer.update(0);
      }
      if (hips) {
        const hz = hips.getWorldPosition(new T.Vector3()).z;
        const dz = hz - priorHipsZ;
        controls.target.z += dz;
        camera.position.z += dz;
        priorHipsZ = hz;
      }
      controls.update();
      renderer.render(scene, camera);
    },
    dispose() {
      if (disposed) return;
      disposed = true;
      weaponGen++;
      resize.disconnect();
      mixer.stopAllAction();
      controls.dispose();
      weaponCache.forEach(p => {
        void p.then(g => g.traverse(n => {
          if (n instanceof T.Mesh) {
            n.geometry.dispose();
            const mats = Array.isArray(n.material) ? n.material : [n.material];
            for (const m of mats) {
              m?.map?.dispose();
              m?.normalMap?.dispose();
              m?.roughnessMap?.dispose();
              m?.metalnessMap?.dispose();
              m?.emissiveMap?.dispose();
              m?.dispose();
            }
          }
        })).catch(() => {});
      });
      weaponCache.clear();
      scene.traverse(n => {
        if (n instanceof T.Mesh || n instanceof T.Line || n instanceof T.Points) {
          n.geometry.dispose();
          const mats = Array.isArray(n.material) ? n.material : [n.material];
          for (const m of mats) {
            m?.map?.dispose();
            m?.dispose();
          }
        }
        if (n instanceof T.SkinnedMesh) n.skeleton.dispose();
        if (n instanceof T.DirectionalLight) n.shadow.dispose();
      });
      renderer.dispose();
      renderer.forceContextLoss();
      canvas.remove();
    },
  };
}

export type Mk11RefStage = Awaited<ReturnType<typeof loadMk11RefStage>>;
