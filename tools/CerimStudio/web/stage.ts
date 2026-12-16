import * as T from 'three';
import { OrbitControls } from 'three/examples/jsm/controls/OrbitControls.js';
import { GLTFLoader } from 'three/examples/jsm/loaders/GLTFLoader.js';
import { clone } from 'three/examples/jsm/utils/SkeletonUtils.js';
import { pelvis } from './motion.ts';
import { createBall, hasBall } from './basketball.ts';
import { createWeaponRig, sampleVec3Track, type Mk11TrackVec3, type WeaponRigConfig } from './weapon.ts';

export type CameraPreset = 'studio' | 'isometric' | 'side' | 'top';

export type Profile = {
  name: string; mapped: number; transforms: number; slots: number;
  outfit: { slot: string; label: string }[]; source: string;
};

function overlay(root: T.Object3D) {
  const chains = [
    [pelvis, 'spineC1_mainJoint2_JNT', 'spineC1_mainJoint3_JNT', 'spineC1_mainJoint4_JNT',
      'spineC1_mainJoint5_JNT', 'neckC1_base2_JNT', 'headC1_base1_JNT'],
    ...['L', 'R'].flatMap(s => [
      ['spineC1_mainJoint5_JNT', ...[1, 2, 3, 4].map(i => 'arm' + s + '1_mainJoint' + i + '_JNT')],
      [pelvis, ...[1, 2, 3].map(i => 'leg' + s + '1_mainJoint' + i + '_JNT'), 'foot' + s + '1_tipJoint_JNT'],
    ]),
  ];
  const points = [...new Set(chains.flat())];
  const joints = points.map(name => root.getObjectByName(name)!);
  const xyz = new T.BufferAttribute(new Float32Array(points.length * 3), 3);
  const edges = chains.flatMap(names => names.slice(1).flatMap((name, i) => [points.indexOf(names[i]), points.indexOf(name)]));
  const group = new T.Group();
  const style = { depthTest: false, depthWrite: false, transparent: true };
  const lines = new T.LineSegments(new T.BufferGeometry().setAttribute('position', xyz).setIndex(edges),
    new T.LineBasicMaterial({ ...style, color: 0x94ffea }));
  const dots = new T.Points(new T.BufferGeometry().setAttribute('position', xyz),
    new T.PointsMaterial({ ...style, color: 0xffda92, size: 5, sizeAttenuation: false }));
  lines.frustumCulled = dots.frustumCulled = false;
  lines.renderOrder = 10;
  dots.renderOrder = 11;
  group.add(lines, dots);
  return { group, update() {
    const p = new T.Vector3();
    joints.forEach((node, i) => {
      node.getWorldPosition(p);
      xyz.setXYZ(i, p.x, p.y, p.z);
    });
    xyz.needsUpdate = true;
  } };
}

function lighting(scene: T.Scene) {
  // Full-screen studio sweep, also rendered into the recorded video.
  const sweep = new T.Mesh(new T.PlaneGeometry(2, 2), new T.ShaderMaterial({
    vertexShader: 'varying vec2 v; void main(){v=uv; gl_Position=vec4(position.xy,1.,1.);}',
    fragmentShader: [
      'varying vec2 v;',
      'void main(){',
      'float d = length((v-vec2(.49,.6))*vec2(1.48,1.03));',
      'vec3 c=mix(vec3(.071,.098,.108),vec3(.245,.316,.319),exp(-5.8*d*d));',
      'c+=vec3(.045,.028,.009)*smoothstep(.6,1.,v.y);',
      'float n=fract(sin(dot(gl_FragCoord.xy,vec2(12.9898,78.233)))*43758.5453);',
      'gl_FragColor=vec4(c+(n-.5)*.009,1.);}',
    ].join('\n'), depthTest: false, depthWrite: false,
  }));
  sweep.frustumCulled = false;
  sweep.renderOrder = -100;
  scene.add(sweep);
  scene.add(new T.HemisphereLight(0xfff7eb, 0x9faec0, 1.6));
  const sun = new T.DirectionalLight(0xffebc9, 2.5);
  sun.position.set(2, 4, 3);
  sun.castShadow = true;
  sun.shadow.mapSize.set(1536, 1536);
  sun.shadow.normalBias = .009;
  Object.assign(sun.shadow.camera, { left: -3, right: 3, top: 3, bottom: -3, near: .3, far: 12 });
  sun.shadow.camera.updateProjectionMatrix();
  const rim = new T.DirectionalLight(0xffd58d, 3.5);
  rim.position.set(-1.8, 3, -3);
  const fill = new T.DirectionalLight(0xb7dfff, 1.3);
  fill.position.set(-3, 1, 1);
  scene.add(sun, rim, fill);
  const floor = new T.Group();
  const shadow = new T.Mesh(new T.PlaneGeometry(50, 50), new T.ShadowMaterial({ opacity: .36, color: 0x050807 }));
  shadow.rotation.x = -Math.PI / 2;
  shadow.position.y = -.006;
  shadow.receiveShadow = true;
  floor.add(shadow);
  for (const r of [.62, 1.09, 1.12, 2.18]) {
    const ring = new T.Mesh(new T.RingGeometry(r, r + .003, 192),
      new T.MeshBasicMaterial({ color: 0xe2cb97, transparent: true, opacity: r === 1.09 ? .42 : .13, side: T.DoubleSide }));
    ring.rotation.x = -Math.PI / 2;
    floor.add(ring);
  }
  const ticks = [];
  for (let i = 0; i < 120; i++) {
    const a = i * Math.PI / 60;
    for (const r of [1.09, i % 10 ? 1.07 : 1.015]) ticks.push(r * Math.cos(a), 0, r * Math.sin(a));
  }
  floor.add(new T.LineSegments(
    new T.BufferGeometry().setAttribute('position', new T.Float32BufferAttribute(ticks, 3)),
    new T.LineBasicMaterial({ color: 0xe5c88f, transparent: true, opacity: .44 })));
  scene.add(floor);
  return floor;
}

export async function loadStage(host: HTMLDivElement) {
  const [gltf, profile] = await Promise.all([new GLTFLoader().loadAsync('/actor.glb'),
    fetch('/actor.json').then(r => r.json() as Promise<Profile>)]);
  const actor = gltf.scene;
  const rest = clone(actor);
  const scene = new T.Scene();
  const renderer = new T.WebGLRenderer({ antialias: true, powerPreference: 'high-performance' });
  renderer.setPixelRatio(Math.min(2, devicePixelRatio));
  renderer.shadowMap.enabled = true;
  renderer.shadowMap.type = T.PCFSoftShadowMap;
  const canvas = renderer.domElement;
  host.append(canvas);
  const camera = new T.PerspectiveCamera(30, 1, .015, 100);
  const controls = new OrbitControls(camera, canvas);
  controls.minDistance = .45;
  controls.maxDistance = 16;
  controls.maxPolarAngle = Math.PI * .53;
  controls.enableDamping = true;
  const floor = lighting(scene);
  const bones = overlay(actor);
  const hip = actor.getObjectByName(pelvis)!;
  bones.group.visible = false;
  scene.add(actor, bones.group);

  const combatGrid = new T.Group();
  const gridHelper = new T.GridHelper(10, 10, 0xe2cb97, 0x4b5c5b);
  gridHelper.position.y = .003;
  (gridHelper.material as T.Material).transparent = true;
  (gridHelper.material as T.Material).opacity = .36;
  const fwdArrow = new T.ArrowHelper(new T.Vector3(0, 0, 1), new T.Vector3(0, .01, 0), 1.6, 0x94ffea, .28, .14);
  const trailAttr = new T.BufferAttribute(new Float32Array(6), 3);
  const trailLine = new T.Line(
    new T.BufferGeometry().setAttribute('position', trailAttr),
    new T.LineBasicMaterial({ color: 0xe9c790, transparent: true, opacity: .85 }),
  );
  trailLine.frustumCulled = false;
  combatGrid.add(gridHelper, fwdArrow, trailLine);
  combatGrid.visible = false;
  scene.add(combatGrid);

  const weaponRig = createWeaponRig(actor);
  actor.traverse(node => {
    if (node instanceof T.Mesh) {
      node.castShadow = node.receiveShadow = true;
      node.frustumCulled = false;
      if (node.material instanceof T.MeshStandardMaterial) {
        node.material.metalness = .1;
        node.material.roughness = .8;
      }
    }
  });
  const mixer = new T.AnimationMixer(actor);
  const ball = createBall();
  actor.add(ball);
  ball.visible = false;
  let fixed = false;
  let action: T.AnimationAction | undefined;
  let priorX = 0;
  let priorRootX = 0;
  let priorRootZ = 0;
  let rootTrack: Mk11TrackVec3 | null = null;
  let applyRootTravel = true;
  const tmpRoot = new T.Vector3();

  function home(angle = .24) {
    const x = actor.position.x + (fixed ? 0 : hip.position.x);
    const z = actor.position.z;
    controls.target.set(x, 1.045, z);
    const d = 4.95;
    camera.position.set(x + Math.sin(angle) * d, 1.75, z + Math.cos(angle) * d);
    controls.update();
  }
  function setCamera(preset: CameraPreset) {
    if (preset === 'studio') {
      home();
      return;
    }
    const tx = actor.position.x + (fixed ? 0 : hip.position.x);
    const tz = actor.position.z;
    if (preset === 'isometric') {
      controls.target.set(tx, .88, tz + .35);
      camera.position.set(tx - 4.4, 5.4, tz - 4.4);
    } else if (preset === 'side') {
      controls.target.set(tx, 1.0, tz + .3);
      camera.position.set(tx + 4.8, 1.45, tz + .3);
    } else {
      controls.target.set(tx, .4, tz + .3);
      camera.position.set(tx, 7.2, tz - 1.1);
    }
    controls.update();
  }
  const resize = new ResizeObserver(() => {
    const { clientWidth: w, clientHeight: h } = host;
    if (!w || !h) return;
    camera.aspect = w / h;
    // Resize a split viewport without resetting a selected camera preset.
    camera.fov = 2 * Math.atan(Math.tan(15 * Math.PI / 180) / Math.min(1, camera.aspect / .84)) * 180 / Math.PI;
    camera.updateProjectionMatrix();
    renderer.setSize(w, h);
  });
  resize.observe(host);
  home();
  return {
    canvas, profile, rest, clips: gltf.animations, floor, bones: bones.group, home, setCamera,
    setCombatGrid(visible: boolean) {
      combatGrid.visible = visible;
    },
    setRootMotion(track: Mk11TrackVec3 | null, applyTravel: boolean) {
      rootTrack = track;
      applyRootTravel = applyTravel;
      if (!track || !applyTravel) {
        controls.target.x -= actor.position.x;
        controls.target.z -= actor.position.z;
        camera.position.x -= actor.position.x;
        camera.position.z -= actor.position.z;
        actor.position.set(0, 0, 0);
        priorRootX = 0;
        priorRootZ = 0;
      }
    },
    setWeaponConfig(cfg: WeaponRigConfig) {
      weaponRig.setConfig(cfg);
    },
    setClip(clip: T.AnimationClip) {
      if (action) {
        action.stop();
        mixer.uncacheClip(action.getClip());
      }
      const isBall = hasBall(clip);
      if (fixed !== isBall) {
        fixed = isBall;
        priorX = 0;
        home(fixed ? 0 : .24);
      }
      action = mixer.clipAction(clip);
      action.setLoop(T.LoopOnce, 1).play();
      action.clampWhenFinished = action.paused = true;
    },
    draw(time: number) {
      if (action) {
        action.time = time;
        mixer.update(0);
      }
      if (rootTrack && applyRootTravel && rootTrack.times.length) {
        sampleVec3Track(rootTrack.times, rootTrack.positions, time, tmpRoot);
        actor.position.set(tmpRoot.x, 0, tmpRoot.z);
      } else {
        actor.position.set(0, 0, 0);
      }
      weaponRig.update(time,canvas);
      ball.visible = fixed && ball.scale.x > 0;
      const dx = (fixed ? 0 : hip.position.x - priorX) + (actor.position.x - priorRootX);
      const dz = actor.position.z - priorRootZ;
      controls.target.x += dx;
      controls.target.z += dz;
      camera.position.x += dx;
      camera.position.z += dz;
      priorX = hip.position.x;
      priorRootX = actor.position.x;
      priorRootZ = actor.position.z;
      if (combatGrid.visible) {
        trailAttr.setXYZ(0, 0, .015, 0);
        trailAttr.setXYZ(1, actor.position.x, .015, actor.position.z);
        trailAttr.needsUpdate = true;
      }
      controls.update();
      if (bones.group.visible) bones.update();
      renderer.render(scene, camera);
    },
    dispose() {
      resize.disconnect();
      mixer.stopAllAction();
      controls.dispose();
      weaponRig.dispose();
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
      canvas.remove();
    },
  };
}

export type Stage = Awaited<ReturnType<typeof loadStage>>;
