using System;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Arsenal
{
    /// <summary>
    /// Repairs unbaked 100-frame stub timelines on the 4 Greatshield rune MeleeAttackData assets
    /// so their segments, interrupt/recovery gates, root motion, and per-hit weapon colliders
    /// match their actual QuantumAnimationData lengths.
    /// </summary>
    internal static class ArsenalActionRepair
    {
        internal static void PatchGreatshieldActionTimelines(Frame f)
        {
            int fixedCount = 0;
            foreach (var spec in ArsenalCatalog.GreatshieldActionTimelines)
            {
                try
                {
                    if (RepairGreatshieldAction(f, spec))
                        ++fixedCount;
                }
                catch (Exception e)
                {
                    ArsenalMod.WriteLog("WARN greatshield-timeline error " + spec.Key + ": " + e.GetType().Name + ": " + e.Message);
                }
            }
            ArsenalMod.WriteLog("greatshield-timelines repaired=" + fixedCount + "/" +
                                ArsenalCatalog.GreatshieldActionTimelines.Length);
        }

        private static bool RepairGreatshieldAction(Frame f, ShieldActionTimelineSpec spec)
        {
            var action = ResolveAsset<ActionData>(f, spec.ActionGuid);
            if (action == null)
            {
                ArsenalMod.WriteLog("WARN missing greatshield ActionData: " + spec.Key + " " + spec.ActionGuid);
                return false;
            }
            var anim = ResolveAsset<QuantumAnimationData>(f, spec.AnimationGuid);
            if (anim == null)
            {
                ArsenalMod.WriteLog("WARN missing greatshield QuantumAnimationData: " + spec.Key + " " + spec.AnimationGuid);
                return false;
            }
            var td = action.TimelineData;
            if (td == null)
            {
                ArsenalMod.WriteLog("WARN null TimelineData on " + spec.Key);
                return false;
            }

            int[] segFrames = { spec.StartupFrames, spec.ActiveFrames, spec.RecoveryFrames };
            var segments = action.Segments;
            if (segments == null || segments.Count < segFrames.Length)
            {
                ArsenalMod.WriteLog("WARN unexpected Segments count on " + spec.Key);
                return false;
            }
            for (int i = 0; i < segFrames.Length; ++i)
            {
                var seg = segments[i];
                if (seg == null)
                {
                    ArsenalMod.WriteLog("WARN null Segment[" + i + "] on " + spec.Key);
                    return false;
                }
                // Do not assign seg.DurationTime: native set_DurationTime back-computes and overwrites FrameCount,
                // shortening segments by 1 frame when FrameToRawFP truncates. get_DurationTime derives from FrameCount.
                seg.FrameCount = segFrames[i];
                seg.RetimingFrames = 0;
            }

            if (action.Animations != null && action.Animations.Count > 0 && action.Animations[0] != null)
                action.Animations[0].FrameCount = spec.TotalFrames;

            FP totalDuration = FrameFP(spec.TotalFrames);
            td.Duration = totalDuration;
            if (td.StateInfos != null && td.StateInfos.Length > 0 && td.StateInfos[0] != null)
                td.StateInfos[0].End = totalDuration;

            td.AttackSections = new AttackSections
            {
                ActiveStartTime = FrameFP(spec.ActiveStartFrame),
                RecoveryStartTime = FrameFP(spec.RecoveryStartFrame),
            };

            RebuildSections(td, spec, totalDuration);
            int rmKeys = CopyCurveKeys(anim.RootMotion, td.RmCurve, totalDuration);
            int colliderCount = RebuildWeaponColliders(td, anim, spec, totalDuration);

            ArsenalMod.WriteLog("repaired greatshield action=" + spec.Key +
                                " frames=" + spec.TotalFrames +
                                " segs=" + segments[0].FrameCount + "+" + segments[1].FrameCount + "+" + segments[2].FrameCount +
                                " colliders=" + colliderCount +
                                " rmKeys=" + rmKeys);
            return true;
        }

        private static void RebuildSections(TimelineActionData td, ShieldActionTimelineSpec spec, FP totalDuration)
        {
            var sections = td.Sections;
            if (sections == null) return;
            sections.Clear();
            sections.Add(MakeSection(QuantumActionSectionId.InterruptibleByAction, FrameFP(spec.InterruptActionFrame), totalDuration));
            sections.Add(MakeSection(QuantumActionSectionId.InterruptibleByNextAttack, FrameFP(spec.InterruptActionFrame), totalDuration));
            sections.Add(MakeSection(QuantumActionSectionId.InterruptibleByAll, FrameFP(spec.InterruptAllFrame), totalDuration));
            sections.Add(MakeSection(QuantumActionSectionId.AllowActionQueueing, FrameFP(spec.QueueingStartFrame), totalDuration));
        }

        private static ActionSection2 MakeSection(QuantumActionSectionId id, FP start, FP end) => new()
        {
            Id = id,
            Start = start,
            End = end,
            WindowsStartTime = start,
            WindowEndTime = end,
            Mask = ActionType.Everything,
        };

        private static int CopyCurveKeys<T>(CurveKeyStorage<T> src, CurveKeyStorage<T> dst, FP totalDuration)
            where T : new()
        {
            if (src == null || dst == null || src.Keys == null || src.Keys.Length == 0)
                return 0;

            var srcKeys = src.Keys;
            int count = srcKeys.Length;
            var converted = new Il2CppReferenceArray<CurveKeyValuePair<T>>(count + 1);
            for (int i = 0; i < count; ++i)
            {
                converted[i] = new CurveKeyValuePair<T>
                {
                    Time = FrameFP(i),
                    Value = srcKeys[i].Value,
                };
            }
            converted[count] = new CurveKeyValuePair<T>
            {
                Time = totalDuration,
                Value = srcKeys[count - 1].Value,
            };
            dst.Keys = converted;
            return converted.Length;
        }

        private static int RebuildWeaponColliders(
            TimelineActionData td,
            QuantumAnimationData anim,
            ShieldActionTimelineSpec spec,
            FP totalDuration)
        {
            var list = td.WeaponColliders;
            if (list == null) return 0;

            const CharacterBoneId boneId = (CharacterBoneId)ArsenalCatalog.CharacterBoneLeftHandWeaponSocket;
            bool hasBone = anim.GetBoneInfo(boneId, out var boneInfo) && boneInfo != null;
            var srcPos = hasBone ? boneInfo.Positions : null;
            var srcRot = hasBone ? boneInfo.Rotations : null;

            list.Clear();
            var colliderId = new AssetRefWeaponColliderID
            {
                Id = new AssetGuid { Value = ArsenalCatalog.WeaponColliderImpactGuid },
            };

            foreach (var w in spec.ColliderWindows)
            {
                FP start = FrameFP(w.StartFrame);
                FP end = FrameFP(w.EndFrame);
                var posCurve = new FPVector3Curve();
                CopyCurveKeys(srcPos, posCurve, totalDuration);
                var rotCurve = new FPQuaternionCurve();
                CopyCurveKeys(srcRot, rotCurve, totalDuration);

                list.Add(new QuantumWeaponCollider
                {
                    BoneId = boneId,
                    ColliderIdRef = colliderId,
                    StartTime = start,
                    EndTime = end,
                    WindowsStartTime = start,
                    WindowEndTime = end,
                    SubDamageId = w.SubDamageId,
                    UseAlternateStrikeData = false,
                    IsProjectile = false,
                    IsOptional = false,
                    PositionCurve = posCurve,
                    RotationCurve = rotCurve,
                    DirectionCurve = new FPVector3Curve(),
                    StrikeData = new DamageBalanceData { DamagePercentageModifier = FP.FromRaw(-65536L) },
                });
            }
            return list.Count;
        }

        private static FP FrameFP(int frame) => FP.FromRaw(ArsenalPolicy.FrameToRawFP(frame));

        private static T ResolveAsset<T>(Frame f, long guid) where T : AssetObject =>
            f.Context.ResourceManager.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>();
    }
}
