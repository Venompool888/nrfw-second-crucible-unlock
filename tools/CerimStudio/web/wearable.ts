import { Bone, Matrix4, Object3D, Quaternion } from 'three';
import type { AttachmentBones } from './weapon.ts';

// Wearable parts can include extra joints. Animate the overlapping joints
// in hierarchy order, leaving the others on their moving parent. Keep the
// prop skeleton independent so removing it never disposes the body rig.
export function bindWearable(
  root: Object3D,
  actor: Object3D,
  bones: Map<string, Object3D>,
  map?: AttachmentBones,
) {
  const links: { bone: Bone; source: Object3D; basis: Matrix4 }[] = [];
  root.traverse((bone) => {
    if (!(bone instanceof Bone)) return;
    const info = map?.[bone.name];
    if (map && !info) return;
    const source = bones.get(info?.target ?? bone.name);
    if (!source) return;
    const basis = new Matrix4();
    if (info) basis.makeRotationFromQuaternion(new Quaternion().fromArray(info.rotation));
    links.push({ bone, source, basis });
  });
  const toWorld = new Matrix4(),
    local = new Matrix4();
  return () => {
    actor.updateWorldMatrix(true, true);
    toWorld.copy(actor.matrixWorld).invert().premultiply(root.matrixWorld);
    for (const { bone, source, basis } of links) {
      local.copy(bone.parent!.matrixWorld).invert().multiply(toWorld).multiply(source.matrixWorld).multiply(basis);
      local.decompose(bone.position, bone.quaternion, bone.scale);
      bone.updateWorldMatrix(false, false);
    }
  };
}
