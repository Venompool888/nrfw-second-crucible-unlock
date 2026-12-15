import { Euler, Matrix4, Quaternion, MathUtils, Object3D, Vector3 } from 'three';
import type { AttachmentBones, Mk11WeaponInfo } from './weapon.ts';

export type Side = 'Right' | 'Left';

// All coordinates are in the wrist's local glTF basis. A hand socket can
// contain the animation's prop transform instead of a rest grip. Check both
// its parent and its distance from the finger bases before trusting it.
export function palmCenters(bones: Map<string, Object3D>, reference: boolean) {
  const sides: Side[] = ['Right', 'Left'];
  if (reference)
    return sides.map((side, i) => {
      const hand = bones.get(side + 'Hand');
      const mid = bones.get(side + 'HandMiddle1'),
        thumb = bones.get(side + 'HandThumb1');
      if (mid && hand && mid.parent === hand) {
        if (thumb && thumb.parent === hand) return mid.position.clone().lerp(thumb.position, 0.15);
        return mid.position.clone().multiplyScalar(0.85);
      }
      // Some arms have no finger bones on the base body.
      return new Vector3(i ? -0.055 : 0.055, 0, 0);
    });
  const sockets = sides.map((side) => {
    const arm = 'arm' + side[0] + '1';
    const hand = bones.get(arm + '_mainJoint3_JNT');
    const socket = bones.get(arm + '_hand_weapon_socket');
    if (!socket || !hand || socket.parent !== hand) return;
    const p = socket.position;
    const mid = bones.get('middle' + side[0] + '1_base1_SKN');
    const length = mid?.position.length() || 0.143;
    if (p.length() < 0.4 * length || p.length() > 1.35 * length || (mid && p.dot(mid.position) <= 0)) return;
    return p.clone();
  });
  return sides.map(
    (_, i) =>
      sockets[i] ??
      sockets[1 - i]?.clone().negate() ??
      new Vector3(0.1223, -0.0225, 0.0176).multiplyScalar(i ? 1 : -1),
  );
}

// Map the catalog's hand-local axes to the player's grip. The long axis
// through the fingers is socket Y. The mirrored hands point in opposite
// directions along it. Preserve roll and the prop's forward/reverse grip.
export function fitRestGrip(bones: Map<string, Object3D>, left: boolean, local: Quaternion, shaft: boolean) {
  const hand = left ? 'armL1' : 'armR1';
  const socket = bones.get(hand + '_hand_weapon_socket');
  if (!socket || socket.parent !== bones.get(hand + '_mainJoint3_JNT')) return;
  const z = new Vector3(0, left ? 1 : -1, 0).applyQuaternion(socket.quaternion).normalize();
  if (Math.abs(z.z) < 0.5) return;
  const y = new Vector3().crossVectors(z, new Vector3(-1, 0, 0)).normalize();
  const x = new Vector3().crossVectors(y, z);
  const q = new Quaternion().setFromRotationMatrix(new Matrix4().makeBasis(x, y, z)).multiply(local);
  if (shaft) {
    const axis = new Vector3(0, 0, 1).applyQuaternion(q);
    if (z.dot(axis) < 0) z.negate();
    q.premultiply(new Quaternion().setFromUnitVectors(axis, z));
  }
  return q.normalize();
}

// Records contain a relative wrist rotation and both palm positions in
// prop space. A span is local to its original clip, including in a combo.
export type GripSpan = {
  start: number;
  end: number;
  duration: number;
  props: Record<string, number[]>;
  retain?: boolean;
};

// An idle channel can park the model at the hip. Keep it in the hand in
// the workshop, but allow genuine free motion for launched attachments.
// Throw_Fwd and Throw_Bwd describe the body, not a released prop.
export function makeGripSpan(name: string, props: GripSpan['props'], duration: number): GripSpan {
  const airborne =
    /Toss|(?:Glaive|Knife|Spear|Disc|Turret|Fan|Hat|Hammer)_?Throw|(?:Drill|Rock|Katar)_?Projectile|Rope_Dart_Spin|Sai_Shot|Fan_(?:Air_|Straight|Double|Low|Up)|AirAxe|Ground_Axe|Place_War_Banner|Bolas_Into|Boomerang|Telekine|Levitat/i;
  return { start: 0, end: duration, duration, props, retain: !airborne.test(name) };
}

const curls: Record<string, number[]> = {
  index: [57, 79, 51],
  middle: [61, 83, 51],
  ring: [65, 85, 54],
  pinky: [69, 83, 56],
  thumb: [16, 44, 29],
};
// The player preview drives only the main body joints. Apply and restore
// its finger pose from rest each frame, independent of playback order.
export function fingerPose(bones: Map<string, Object3D>) {
  const hands = ['R', 'L'].map((side) =>
    Object.entries(curls).flatMap(([finger, angles]) =>
      angles.flatMap((angle, i) => {
        const joint = bones.get(finger + side + '1_base' + (i + 1) + '_SKN');
        if (!joint) return [];
        const rest = joint.quaternion.clone();
        const pose = new Euler().setFromQuaternion(rest, 'YXZ');
        if (finger === 'thumb' && !i) {
          pose.x = MathUtils.degToRad(76);
          pose.y = MathUtils.degToRad(-13);
        }
        pose.z = -MathUtils.degToRad(angle);
        return [{ joint, rest, closed: new Quaternion().setFromEuler(pose) }];
      }),
    ),
  );
  const active = [false, false];
  return (right: number, left: number) => {
    for (let i = 0; i < 2; i++) {
      const amount = i ? left : right;
      if (!active[i] && !amount) continue;
      for (const { joint, rest, closed } of hands[i]) joint.quaternion.copy(rest).slerp(closed, amount);
      active[i] = amount > 0;
    }
  };
}

export function gripTrack(span: GripSpan, gear: Mk11WeaponInfo, left: boolean) {
  if (!gear.match || gear.mount !== 'palm') return;
  const tokens = gear.match.toLowerCase().split('|');
  let neutral;
  for (const [name, data] of Object.entries(span.props)) {
    if (
      !data.length ||
      data.length % 10 ||
      /Sheath|Holster|Victim|KrushingBlow|Brutality|Projectile|Bolt/i.test(name)
    )
      continue;
    if (!tokens.some((k) => name.toLowerCase().includes(k))) continue;
    const side = /(?:_L|Left|FanL)(?:_|$)/i.test(name)
      ? true
      : /(?:_R|Right|FanR)(?:_|$)/i.test(name)
        ? false
        : undefined;
    if (side === left) return data;
    if (side === undefined && (!gear.paired || left === (gear.hand === 'left'))) neutral ??= data;
  }
  return neutral;
}

const weight = (d: number) => 1 - MathUtils.smoothstep(d, 0.1, 0.2);
const clamp = MathUtils.clamp;

// Solve the prop in its parent wrist's local coordinates. The original
// animation remains untouched, even when the player changes the hand pose.
export function gripSolver(bones: Map<string, Object3D>, palms: Vector3[], reference: boolean) {
  const right = bones.get(reference ? 'RightHand' : 'armR1_mainJoint3_JNT');
  const left = bones.get(reference ? 'LeftHand' : 'armL1_mainJoint3_JNT');
  const inv = new Matrix4(),
    rel = new Matrix4();
  const r = new Vector3(),
    l = new Vector3(),
    srcR = new Vector3(),
    srcL = new Vector3();
  const tmp = new Vector3(),
    delta = new Vector3(),
    axis = new Vector3(),
    spanAxis = new Vector3();
  const srcQ = new Quaternion(),
    next = new Quaternion(),
    align = new Quaternion(),
    rest = new Quaternion();
  const contacts = [0, 0];

  return (
    node: Object3D,
    gear: Mk11WeaponInfo,
    map: AttachmentBones | undefined,
    span: GripSpan,
    data: number[],
    time: number,
    scale: number,
    paired = !!gear.paired,
  ) => {
    if (!right || !left || !node.parent) return;
    const last = data.length / 10 - 1;
    const f = clamp((time - span.start) / Math.max(0.00001, span.duration), 0, 1) * last;
    const i = Math.floor(f) * 10,
      j = Math.min(last * 10, i + 10),
      alpha = f - Math.floor(f);
    srcQ.fromArray(data, i).normalize().slerp(next.fromArray(data, j).normalize(), alpha);
    srcR.fromArray(data, i + 4).lerp(tmp.fromArray(data, j + 4), alpha);
    srcL.fromArray(data, i + 7).lerp(tmp.fromArray(data, j + 7), alpha);

    right.updateWorldMatrix(true, false);
    left.updateWorldMatrix(true, false);
    inv.copy(node.parent.matrixWorld).invert();
    rel.multiplyMatrices(inv, right.matrixWorld);
    r.copy(palms[0]).applyMatrix4(rel);
    rest.copy(node.quaternion);
    const q = node.quaternion.setFromRotationMatrix(rel);
    if (!reference && map?.RightHand) q.multiply(next.fromArray(map.RightHand.rotation));
    q.multiply(srcQ).normalize();
    l.copy(palms[1]).applyMatrix4(rel.multiplyMatrices(inv, left.matrixWorld));

    const [lo, hi] = gear.shaft ?? [0, 0];
    const zR = clamp(srcR.z, lo, hi),
      zL = clamp(srcL.z, lo, hi);
    const dr = Math.hypot(srcR.x, srcR.y, srcR.z - zR),
      dl = Math.hypot(srcL.x, srcL.y, srcL.z - zL);
    const parked = span.retain && Math.min(dr, dl) >= 0.2;
    const dominant = paired || parked ? node.parent === right : dr <= dl;
    const hand = dominant ? r : l;
    let grip = (dominant ? zR : zL) * scale;
    const confidence = weight(dominant ? dr : dl);
    const hold = span.retain ? 1 : confidence;
    // Blend from the parked pose into a measured grip. When the channel
    // is parked the catalog rotation is more reliable than its hip pose.
    if (span.retain && confidence < 1 && (node.parent === right) === dominant) q.slerp(rest, 1 - confidence);
    // In flight preserve both hand-relative offsets. On the reference rig
    // the two reconstructed origins coincide. The same weights carry the
    // motion across the player's different proportions.
    const bias = (dr + 0.06) / (dr + dl + 0.12);
    const out = node.position.copy(r).sub(tmp.copy(srcR).applyQuaternion(q));
    out.lerp(delta.copy(l).sub(tmp.copy(srcL).applyQuaternion(q)), bias);
    contacts[0] = dominant ? hold : 0;
    contacts[1] = dominant ? 0 : hold;
    if (!hold) return contacts;
    const spanVec = spanAxis.subVectors(r, l);
    const distance = spanVec.length();
    const dual = paired ? 0 : weight(dr) * weight(dl);
    axis.set(0, 0, 1).applyQuaternion(q);
    if (dual > 0 && Math.abs(zR - zL) > 0.1 && distance > 0.001 && distance <= (hi - lo) * scale) {
      const sign = Math.sign(zR - zL);
      spanVec.multiplyScalar(sign / distance);
      align.setFromUnitVectors(axis, spanVec);
      q.premultiply(next.identity().slerp(align, dual)).normalize();
      axis.set(0, 0, 1).applyQuaternion(q);
      const half = distance * 0.5;
      const mid = clamp((zR + zL) * 0.5 * scale, lo * scale + half, hi * scale - half);
      grip = MathUtils.lerp(grip, mid + (dominant ? sign : -sign) * half, dual);
      contacts[dominant ? 1 : 0] = dual;
    }
    delta.copy(hand).addScaledVector(axis, -grip);
    out.lerp(delta, hold);
    return contacts;
  };
}
