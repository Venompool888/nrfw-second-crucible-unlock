#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace NRFWJadeStaff
{
    // The external D2 contains both a rising stroke and a return stroke. Only the
    // return stroke can hit. Preparing it must not move the hero or replay D2 cues.
    internal static class JadeCombatClips
    {
        internal const float StaffHalfLength = 1.44f;
        internal const float Floor = .04f;
        private const int Apex = 22;
        private const int RiposteCut = 6;

        internal static void Prepare(IDictionary<string, JadeMotionClip> clips, string root, string? local,
            Action<string> log)
        {
            // These two clips are derived here. Never retain stale or unverified copies.
            clips.Remove(JadeStaffPolicy.ClipChargeHold);
            clips.Remove(JadeStaffPolicy.ClipRiposte);
            clips.TryGetValue(JadeStaffPolicy.ClipJadeB2, out var reference);
            bool Compatible(JadeMotionClip c, string id, int frames) =>
                reference != null && c.ClipId == id && c.FrameRate == 60 && c.FrameCount == frames &&
                c.BoneNames.SequenceEqual(reference.BoneNames) && c.HasWeaponTrack &&
                c.WeaponTrack.All(w => w.Visible && w.LocalScale.Z > 0);

            if (clips.TryGetValue(JadeStaffPolicy.ClipChargeD2, out var d2) &&
                Compatible(d2, JadeStaffPolicy.ClipChargeD2, Apex + JadeStaffPolicy.DefaultChargeD2Spec.TotalFrames))
            {
                clips[JadeStaffPolicy.ClipChargeHold] = Raise(d2);
                clips[JadeStaffPolicy.ClipChargeD2] = Cut(d2, Apex, JadeStaffPolicy.DefaultChargeD2Spec, reference);
            }
            else
            {
                clips.Remove(JadeStaffPolicy.ClipChargeD2);
                log("WARN incompatible charge source, using native fallback");
            }

            // A native melee action plays the forward contact from the short thrust.
            // No step input, rune, extra stamina cost or second strike is involved.
            if (clips.TryGetValue(JadeStaffPolicy.ClipQuickstepStrike, out var jab) &&
                Compatible(jab, JadeStaffPolicy.ClipQuickstepStrike, RiposteCut + JadeStaffPolicy.RiposteSpec.TotalFrames))
                clips[JadeStaffPolicy.ClipRiposte] = Cut(jab, RiposteCut, JadeStaffPolicy.RiposteSpec);

            // Legacy jade_parry is the reflect spin. Never treat it as the DB4 gesture.
            const string key = JadeStaffPolicy.ClipParry;
            clips.Remove("jade_parry");
            if (clips.TryGetValue(key, out var db4) && Compatible(db4, key, JadeStaffPolicy.DefaultParrySpec.TotalFrames))
                return;
            clips.Remove(key);
            foreach (string path in new[]
            {
                Path.Combine(root, "motions", key + ".jmotion"),
                string.IsNullOrEmpty(local) ? "" : Path.Combine(local, "NRFW", "CerimStudio", "exports", "JadeStaff", key + ".jmotion"),
            })
            {
                if (!File.Exists(path)) continue;
                try
                {
                    var loaded = JadeMotionFormat.ReadFile(path);
                    if (!Compatible(loaded, key, JadeStaffPolicy.DefaultParrySpec.TotalFrames))
                        throw new InvalidDataException("Incompatible DB4 take");
                    clips[key] = loaded;
                    return;
                }
                catch (Exception e) { log("WARN DB4 take rejected: " + e.GetType().Name); }
            }
            log("WARN DB4 gesture unavailable, retaining native parry view");
        }

        // The return stroke and thrust lower the grip below half a staff length.
        // Retract only the end below the local floor. The opposite end stays fixed,
        // and the unmodified source track still drives the simulation.
        internal static WeaponPose6DoF ClearFloor(WeaponPose6DoF pose, float modelScale = 1f)
        {
            float half = StaffHalfLength * pose.LocalScale.Z * modelScale;
            var q = pose.LocalRotation;
            float y = 2f * (q.Y * q.Z - q.W * q.X);
            float depth = Floor + half * MathF.Abs(y) - pose.LocalPosition.Y;
            if (!pose.Visible || depth <= 0 || half <= 0 || MathF.Abs(y) < 0.001f) return pose;
            float shift = MathF.Min(half * 0.5f, 0.5f * depth / MathF.Abs(y));
            float delta = MathF.CopySign(shift, y);
            var p = pose.LocalPosition;
            var scale = pose.LocalScale;
            return pose with
            {
                LocalPosition = new Vec3(p.X + delta * 2f * (q.X * q.Z + q.W * q.Y),
                    p.Y + delta * y, p.Z + delta * (1f - 2f * (q.X * q.X + q.Y * q.Y))),
                LocalScale = scale with { Z = scale.Z * (1f - shift / half) },
            };
        }

        private static JadeMotionClip Raise(JadeMotionClip source)
        {
            int count = JadeStaffPolicy.ChargeHoldSpec.TotalFrames;
            int stride = source.BoneNames.Length;
            var hips = new Vec3[count];
            var poses = new Quat[count * stride];
            var weapon = new WeaponPose6DoF[count];
            var sample = new Quat[stride];
            for (int i = 0; i < count; i++)
            {
                // Lift for eight frames. Settle slowly into the apex while held.
                float frame = i < 8 ? 10 + i : 18 + 4 * Math.Min(1f, (i - 8f) / (JadeStaffPolicy.ChargeFullFrame - 8));
                source.Sample(frame / 60f, sample, out hips[i], out _, out _, out weapon[i]);
                sample.CopyTo(poses, i * stride);
            }
            return new JadeMotionClip
            {
                ClipId = JadeStaffPolicy.ClipChargeHold, FrameCount = count, BoneNames = source.BoneNames,
                HipsLocalPosition = hips, BoneLocalRotations = poses, WeaponTrack = weapon,
                RootPosition = new Vec3[count], RootYawDeg = new float[count],
            };
        }

        private static JadeMotionClip Cut(
            JadeMotionClip source,
            int start,
            JadeActionTimingSpec spec,
            JadeMotionClip? standPose = null)
        {
            // Omit the original root curve. D2's recovery retreats and the step has
            // already begun. Both cuts use the action's own short forward movement.
            int count = spec.TotalFrames;
            int stride = source.BoneNames.Length;
            var hips = source.HipsLocalPosition[start..];
            var rots = source.BoneLocalRotations[(start * stride)..];
            var weapon = source.WeaponTrack[start..];

            // MK11 D2 ends in a deep crouch (hipY ~0.34m vs ~0.85m standing). Preserve the apex
            // handoff and slam (relF0..19) and rise smoothly to B2's standing neutral pose over relF20..39.
            const int riseStart = 20;
            if (standPose != null && count > riseStart && standPose.FrameCount > 0 &&
                standPose.HasWeaponTrack && standPose.BoneNames.Length == stride)
            {
                int refLast = standPose.FrameCount - 1;
                Vec3 targetHips = standPose.HipsLocalPosition[refLast];
                WeaponPose6DoF targetWeapon = standPose.WeaponTrack[refLast];
                for (int i = riseStart; i < count; ++i)
                {
                    float t = (i - (riseStart - 1f)) / (count - riseStart);
                    float u = t * t * (3f - 2f * t);
                    hips[i] = Vec3.Lerp(hips[i], targetHips, u);
                    for (int j = 0; j < stride; ++j)
                        rots[i * stride + j] = Quat.Slerp(
                            rots[i * stride + j],
                            standPose.BoneLocalRotations[refLast * stride + j],
                            u).Normalized();
                    var w = weapon[i];
                    weapon[i] = new WeaponPose6DoF(
                        Vec3.Lerp(w.LocalPosition, targetWeapon.LocalPosition, u),
                        Quat.Slerp(w.LocalRotation, targetWeapon.LocalRotation, u).Normalized(),
                        Vec3.Lerp(w.LocalScale, targetWeapon.LocalScale, u),
                        w.Visible && targetWeapon.Visible);
                }
            }

            return new JadeMotionClip
            {
                ClipId = spec.ClipId, FrameCount = count, BoneNames = source.BoneNames,
                HipsLocalPosition = hips,
                BoneLocalRotations = rots,
                WeaponTrack = weapon,
            };
        }
    }
}
