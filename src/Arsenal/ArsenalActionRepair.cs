using System;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;

namespace Arsenal
{
    /// <summary>
    /// Repairs and polishes all 11 shield-exclusive rune MeleeAttackData assets (T-131):
    /// 1) Segments, FrameCount, Duration, AttackSections, and interrupt/mobility/immunity/dodge/air Sections
    ///    (never assigns seg.DurationTime to avoid native 1-frame truncation).
    /// 2) TimeScaleRegions to compress sluggish hold/dead-air frames cleanly with EaseIn/EaseOut.
    /// 3) Steering curves (QuantumFPCurveId.RotateToTargetMultiplier = 3) so multi-hit combos &amp; charges track.
    /// 4) Sliced RootMotion &amp; LeftHandShieldSocket (1006) bone curves with per-hit differentiated colliders.
    /// 5) Physical DamageSchool + CrushLight/CrushHeavy VisualType, HasBlock/PowerArmour, optional rebalance &amp; shockwave.
    /// </summary>
    internal static class ArsenalActionRepair
    {
        internal static void PatchAllShieldRunes(Frame f, ArsenalConfig config)
        {
            if (f == null) return;
            config ??= new ArsenalConfig();

            PatchAllShieldWeaponColliders(f);

            int fixedCount = 0;
            foreach (var spec in ArsenalShieldPolishCatalog.All)
            {
                try
                {
                    if (RepairShieldAction(f, spec, config))
                        ++fixedCount;
                }
                catch (Exception e)
                {
                    ArsenalMod.WriteLog("WARN shield-polish error " + spec.Key + ": " + e.GetType().Name + ": " + e.Message);
                }
            }
            ArsenalMod.WriteLog("shield-runes-polish repaired=" + fixedCount + "/" + ArsenalShieldPolishCatalog.All.Length +
                                " rebalance=" + config.EnableShieldRuneRebalance +
                                " shockwave=" + config.EnableShieldShockwave +
                                " viewFeedback=" + config.EnableShieldViewFeedback);
        }

        private static void PatchAllShieldWeaponColliders(Frame f)
        {
            var defaultRef = new AssetRefWeaponColliderData
            {
                Id = new AssetGuid { Value = ArsenalCatalog.ShieldDefaultWeaponColliderDataGuid },
            };
            int patched = 0, alreadySet = 0, missing = 0;
            foreach (long guid in ArsenalCatalog.AllShieldWeaponStaticGuids)
            {
                try
                {
                    var ws = ResolveAsset<WeaponStaticData>(f, guid);
                    if (ws == null)
                    {
                        ++missing;
                        continue;
                    }
                    if (ws.WeaponCollider.Id.Value == 0L)
                    {
                        ArsenalQdbSnapshot.CaptureWeaponColliderRef(ws);
                        ws.WeaponCollider = defaultRef;
                        ++patched;
                    }
                    else
                    {
                        ++alreadySet;
                    }
                }
                catch (Exception e)
                {
                    ArsenalMod.WriteLog("WARN shield-weapon-collider error " + guid + ": " + e.GetType().Name + ": " + e.Message);
                }
            }
            ArsenalMod.WriteLog("shield-weapon-colliders patched=" + patched +
                                " alreadySet=" + alreadySet +
                                " missing=" + missing +
                                " total=" + ArsenalCatalog.AllShieldWeaponStaticGuids.Length);
        }

        private static bool RepairShieldAction(Frame f, ShieldRunePolishSpec spec, ArsenalConfig config)
        {
            var action = ResolveAsset<ActionData>(f, spec.ActionGuid);
            if (action == null)
            {
                ArsenalMod.WriteLog("WARN missing shield ActionData: " + spec.Key + " " + spec.ActionGuid);
                return false;
            }
            var anim = ResolveAsset<QuantumAnimationData>(f, spec.AnimationGuid);
            if (anim == null)
            {
                ArsenalMod.WriteLog("WARN missing shield QuantumAnimationData: " + spec.Key + " " + spec.AnimationGuid);
                return false;
            }
            var td = action.TimelineData;
            if (td == null)
            {
                ArsenalMod.WriteLog("WARN null TimelineData on " + spec.Key);
                return false;
            }

            ArsenalQdbSnapshot.CaptureActionForPolish(action);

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
                // Never assign seg.DurationTime: native setter back-computes and truncates FrameCount by 1.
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
            int tsCount = RebuildTimeScaleRegions(td, spec);
            int curveCount = RebuildSteeringCurves(td, spec, totalDuration);
            int rmKeys = CopyCurveKeys(anim.RootMotion, td.RmCurve, totalDuration, spec.TotalFrames);
            int colliderCount = RebuildWeaponColliders(td, anim, spec, totalDuration, config);
            int shockCount = RebuildShockwaveSpawns(td, spec, config);

            // Boomerang event for shield_throw is always cleared in prefix and attached by
            // ArsenalBucklerRepair.EnsureSimulationReady in OnInit postfix after storage readback.
            if (spec.IsBoomerangProjectile)
                td.ProjectileEvents?.Clear();

            action.UseProceduralInterrupts = false;
            action.UseProceduralRTTMForPlayer = false;
            action.UseProceduralAttackSections = false;

            ApplyDamageAndMechanics(action, spec, config);

            string cidTag = spec.Colliders != null && spec.Colliders.Length > 0 ? " cid=impact" : " cid=proj";
            ArsenalMod.WriteLog("polished shield action=" + spec.Key +
                                " frames=" + spec.TotalFrames +
                                " segs=" + segments[0].FrameCount + "+" + segments[1].FrameCount + "+" + segments[2].FrameCount +
                                " bone=" + spec.BoneId +
                                cidTag +
                                " cols=" + colliderCount +
                                " ts=" + tsCount +
                                " curves=" + curveCount +
                                " shock=" + shockCount +
                                " rmKeys=" + rmKeys);
            return true;
        }

        private static void RebuildSections(TimelineActionData td, ShieldRunePolishSpec spec, FP totalDuration)
        {
            var sections = td.Sections;
            if (sections == null) return;
            sections.Clear();
            sections.Add(MakeSection((QuantumActionSectionId)ArsenalShieldPolishCatalog.SectionInterruptibleByAction,
                FrameFP(spec.InterruptActionFrame), totalDuration));
            sections.Add(MakeSection((QuantumActionSectionId)ArsenalShieldPolishCatalog.SectionInterruptibleByNextAttack,
                FrameFP(spec.InterruptActionFrame), totalDuration));
            sections.Add(MakeSection((QuantumActionSectionId)ArsenalShieldPolishCatalog.SectionInterruptibleByMovement,
                FrameFP(spec.InterruptMoveFrame), totalDuration));
            sections.Add(MakeSection((QuantumActionSectionId)ArsenalShieldPolishCatalog.SectionInterruptibleByAll,
                FrameFP(spec.InterruptAllFrame), totalDuration));
            sections.Add(MakeSection((QuantumActionSectionId)ArsenalShieldPolishCatalog.SectionAllowActionQueueing,
                FrameFP(spec.QueueingStartFrame), totalDuration));

            if (spec.ExtraSections == null) return;
            foreach (var extra in spec.ExtraSections)
            {
                sections.Add(MakeSection(
                    (QuantumActionSectionId)extra.SectionId,
                    FrameFP(extra.StartFrame),
                    FrameFP(extra.EndFrame)));
            }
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

        private static int RebuildTimeScaleRegions(TimelineActionData td, ShieldRunePolishSpec spec)
        {
            var regions = td.TimeScaleRegions;
            if (regions == null) return 0;
            regions.Clear();
            if (spec.TimeScales == null) return 0;

            foreach (var ts in spec.TimeScales)
            {
                regions.Add(new QuantumTimeScaleRegion
                {
                    BaseLine = ValFP(ts.BaseLine),
                    StartTime = FrameFP(ts.StartFrame),
                    EndTime = FrameFP(ts.EndFrame),
                    EaseIn = (FPEasing)ts.EaseIn,
                    EaseInDuration = FrameFP(ts.EaseInFrames),
                    EaseOut = (FPEasing)ts.EaseOut,
                    EaseOutDuration = FrameFP(ts.EaseOutFrames),
                });
            }
            return regions.Count;
        }

        private static int RebuildSteeringCurves(TimelineActionData td, ShieldRunePolishSpec spec, FP totalDuration)
        {
            var curves = td.Curves;
            if (curves == null) return 0;
            curves.Clear();
            if (spec.SteeringWindows == null || spec.SteeringWindows.Length == 0) return 0;

            var keyData = ArsenalShieldPolishCatalog.BuildSteeringCurveKeys(spec.SteeringWindows, spec.TotalFrames);
            var arr = new Il2CppReferenceArray<CurveKeyValuePair<FP>>(keyData.Count);
            for (int i = 0; i < keyData.Count; ++i)
            {
                arr[i] = new CurveKeyValuePair<FP>
                {
                    Time = FrameFP(keyData[i].Frame),
                    Value = ValFP(keyData[i].Value),
                };
            }

            var curve = new FPCurve();
            curve.Keys = arr;

            curves.Add(new FPCurveSection
            {
                Id = (QuantumFPCurveId)ArsenalShieldPolishCatalog.CurveIdRotateToTargetMultiplier,
                Start = FP._0,
                End = totalDuration,
                WindowsStartTime = FP._0,
                WindowEndTime = totalDuration,
                Curve = curve,
            });
            return curves.Count;
        }

        private static int CopyCurveKeys<T>(CurveKeyStorage<T> src, CurveKeyStorage<T> dst, FP totalDuration, int maxFrames)
            where T : new()
        {
            if (src == null || dst == null || src.Keys == null || src.Keys.Length == 0)
                return 0;

            var srcKeys = src.Keys;
            int count = Math.Min(srcKeys.Length, Math.Max(1, maxFrames));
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
            ShieldRunePolishSpec spec,
            FP totalDuration,
            ArsenalConfig config)
        {
            var list = td.WeaponColliders;
            if (list == null) return 0;

            list.Clear();
            if (spec.Colliders == null || spec.Colliders.Length == 0)
                return 0;

            var boneId = (CharacterBoneId)spec.BoneId;
            bool hasBone = anim.GetBoneInfo(boneId, out var boneInfo) && boneInfo != null;
            var srcPos = hasBone ? boneInfo.Positions : null;
            var srcRot = hasBone ? boneInfo.Rotations : null;

            foreach (var w in spec.Colliders)
            {
                FP start = FrameFP(w.StartFrame);
                FP end = FrameFP(w.EndFrame);
                var posCurve = new FPVector3Curve();
                CopyCurveKeys(srcPos, posCurve, totalDuration, spec.TotalFrames);
                var rotCurve = new FPQuaternionCurve();
                CopyCurveKeys(srcRot, rotCurve, totalDuration, spec.TotalFrames);

                bool useAlt = config.EnableShieldRuneRebalance && w.UseAlternateStrike;
                DamageBalanceData strike = useAlt
                    ? new DamageBalanceData
                    {
                        BaseDamage = FP._0,
                        DamagePercentageModifier = FP._0,
                        DamageCompoundingPercentageModifier = ValFP(w.DamageCompoundingMod),
                        FocusGainOnHitPercentageModifier = FP._0,
                        BasePoiseOffset = ValFP(w.BasePoiseOffset),
                        PoisePercentageModifier = FP._0,
                        BaseStaggerOffset = FP._0,
                        KickbackMulti = ValFP(w.KickbackMulti),
                        DamageSchool = (DamageSchool)spec.DamageSchool,
                        Parryable = (ParryableMode)(spec.Parryable
                            ? ArsenalShieldPolishCatalog.ParryableModeForceParryable
                            : ArsenalShieldPolishCatalog.ParryableModeForceNonParryable),
                        KnockDown = w.KnockDown,
                        DestroyDestructible = w.KnockDown,
                        VisualType = (DamageVisualType)spec.VisualType,
                        AttackDirection = (AttackDirection)w.AttackDirection,
                    }
                    : new DamageBalanceData
                    {
                        DamagePercentageModifier = FP.FromRaw(-65536L),
                    };

                list.Add(new QuantumWeaponCollider
                {
                    BoneId = boneId,
                    ColliderIdRef = new AssetRefWeaponColliderID
                    {
                        Id = new AssetGuid { Value = w.ColliderGuid },
                    },
                    StartTime = start,
                    EndTime = end,
                    WindowsStartTime = start,
                    WindowEndTime = end,
                    SubDamageId = w.SubDamageId,
                    UseAlternateStrikeData = useAlt,
                    IsProjectile = false,
                    IsOptional = false,
                    PositionCurve = posCurve,
                    RotationCurve = rotCurve,
                    DirectionCurve = new FPVector3Curve(),
                    StrikeData = strike,
                });
            }
            return list.Count;
        }

        private static int RebuildShockwaveSpawns(TimelineActionData td, ShieldRunePolishSpec spec, ArsenalConfig config)
        {
            var list = td.SpawnEntityEvents;
            if (list == null) return 0;

            list.Clear();
            if (!config.EnableShieldShockwave || spec.Shockwave == null)
                return 0;

            FP spawnTime = FrameFP(spec.Shockwave.SpawnFrame);
            FP unspawnTime = FrameFP(spec.Shockwave.UnspawnFrame);
            list.Add(new ActionSpawnEntityEvent
            {
                WindowsStartTime = spawnTime,
                WindowEndTime = unspawnTime,
                spawnTime = spawnTime,
                unspawnTime = unspawnTime,
                fireAndForget = true,
                TerrainCheckHeight = new FPVector2 { X = FP.FromRaw(-65536L), Y = FP.FromRaw(65536L) },
                SpawnInSafePosition = false,
                IgnoreTriggersForSafePosition = true,
                entityToSpawn = new AssetRefEntityData
                {
                    Id = new AssetGuid { Value = ArsenalShieldPolishCatalog.SeismicCrushCascadeGuid },
                },
                SpawnParams = new SpawnTransformParams
                {
                    BoneId = (CharacterBoneId)0,
                    PosType = SpawnPositioningType.PlayerPosition,
                    OrientationType = SpawnOrientationType.PlayerOrientation,
                    LocalPos = new FPVector3 { X = FP._0, Y = FP._0, Z = ValFP(spec.Shockwave.ForwardOffsetMeters) },
                    LocalRot = new FPQuaternion { W = FP._1 },
                    UseSpawnDirection = false,
                    UseSpawnDirectionAsFallback = false,
                    SpawnDirection = default,
                },
            });
            return list.Count;
        }

        private static void ApplyDamageAndMechanics(ActionData action, ShieldRunePolishSpec spec, ArsenalConfig config)
        {
            action.PowerArmour = ValFP(spec.PowerArmour);

            var melee = action.TryCast<MeleeAttackDataBase>();
            if (melee != null)
            {
                melee.HasBlock = spec.HasBlock;
                melee.BlockingItemSize = (BlockingItemSizeType)spec.BlockingItemSize;
                melee.BlockHalfAngle = ValFP(spec.BlockHalfAngleDeg);
            }

            var dc = action.DamageConfig;
            if (dc != null)
            {
                dc.BreaksBlock = spec.BreaksBlock;
                dc.Parryable = spec.Parryable;
                var d = dc.Damage;
                d.DamageSchool = (DamageSchool)spec.DamageSchool;
                d.VisualType = (DamageVisualType)spec.VisualType;
                d.Parryable = (ParryableMode)(spec.Parryable
                    ? ArsenalShieldPolishCatalog.ParryableModeForceParryable
                    : ArsenalShieldPolishCatalog.ParryableModeForceNonParryable);
                if (config.EnableShieldRuneRebalance && spec.Colliders != null && spec.Colliders.Length > 0)
                {
                    var lead = spec.Colliders[0];
                    d.DamageCompoundingPercentageModifier = ValFP(lead.DamageCompoundingMod);
                    d.BasePoiseOffset = ValFP(lead.BasePoiseOffset);
                    d.KickbackMulti = ValFP(lead.KickbackMulti);
                    d.KnockDown = lead.KnockDown;
                    d.AttackDirection = (AttackDirection)lead.AttackDirection;
                }
                else if (config.EnableShieldRuneRebalance && spec.IsBoomerangProjectile)
                {
                    // Clear vanilla ActionData compounding (+3.0 = 4.0x!) so boomerang ricochet scaling computes from true 1.0x.
                    d.DamageCompoundingPercentageModifier = FP._0;
                    d.BasePoiseOffset = FP._0;
                    d.KickbackMulti = FP._1;
                }
                dc.Damage = d;
            }

            if (config.EnableShieldRuneRebalance && spec.FocusCostRebalance > 0)
            {
                var costs = action.Cost?.Costs;
                if (costs != null && costs.Length > 0 && costs[0]?.Entries != null && costs[0].Entries.Count > 0)
                {
                    var helper = costs[0];
                    helper.Resource = Il2Cpp.ResourceType.Focus;
                    var entry = helper.Entries[0];
                    entry.Mode = CostMode.Flat;
                    entry.Amount = new FP { RawValue = (long)spec.FocusCostRebalance << 16 };
                    helper.Entries[0] = entry;
                }
            }
        }

        private static FP FrameFP(int frame) => FP.FromRaw(ArsenalPolicy.FrameToRawFP(frame));
        private static FP ValFP(double value) => FP.FromRaw((long)Math.Round(value * 65536.0));

        private static T ResolveAsset<T>(Frame f, long guid) where T : AssetObject =>
            f.Context.ResourceManager.GetAsset(new AssetGuid { Value = guid })?.TryCast<T>();
    }
}
