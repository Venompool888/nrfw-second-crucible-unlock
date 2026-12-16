#nullable enable
using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Nrfw;

namespace NRFWJadeStaff
{
    // Phase B Module 3: Golden Unique Weapon configuration (ItemRarity.Gold + validated Golden Weapon affixes),
    // 3 non-extractable static rune slots (_RuneSlots_[0..2]), and Bonus Runes 2 & 3:
    // - Rune 2: Emerald Spinning Bo (jade_spinning_bo, 4-hit advancing windmill bo flurry)
    // - Rune 3: Edenian Staff Slam (jade_staff_slam, heavy overhead crush + wide ground shockwave AoE)
    internal static unsafe class JadeBonusRunes
    {
        internal static void RegisterAll(
            Frame f,
            InstanceDataStorageSystem storage,
            ActionData meleeTemplate,
            ArmamentPublication publication,
            float globalSpeedMult,
            IDictionary<long, ActionData> outActions,
            IDictionary<long, JadeActionTimingSpec> outSpecs,
            IDictionary<long, HeroRuneData> outRunes)
        {
            // ---- Rune 2: Emerald Spinning Bo (jade_spinning_bo) ----
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipSpinningBo, out var spinClip);
            var spinSpec = JadeStaffPolicy.ResolveTimingFromClip(spinClip, JadeStaffPolicy.DefaultSpinningBoSpec);
            var spinAction = JadeStaffRegistry.BuildCustomAction(
                f, meleeTemplate, spinSpec, spinClip,
                isSpecial: true, attachProjectile: false, publication);
            JadeHeavyAndParryMoves.ApplyPacingAndFeel(spinAction, JadeStaffPolicy.ActionRuneSpinningBoGuid, spinSpec, globalSpeedMult);
            outActions[JadeStaffPolicy.ActionRuneSpinningBoGuid] = spinAction;
            outSpecs[JadeStaffPolicy.ActionRuneSpinningBoGuid] = spinSpec;

            // ---- Rune 3: Edenian Staff Slam (jade_staff_slam, 76f, 50 Focus) ----
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipStaffSlam, out var slamClip);
            var baseSlamSpec = JadeStaffPolicy.ResolveTimingFromClip(slamClip, JadeStaffPolicy.DefaultStaffSlamSpec);

            // Runtime verification of shipped SeismicCrushCascadeGuid (4114976018804110809L):
            // QDB build 22928553 defines Events[0].Reaction = DamageArea (1) with 1.00x weapon damage and UniqueDamageId = true.
            // Anti-double-damage red line (#118 5.2): when Cascade carries built-in damage, remove the invisible SubDamageId=1
            // horizontal sweep OBB and cap main staff hit SubDamageId=0 to <= 0.00 (1.00x) so total = 1.00x + 1.00x = 2.00x max.
            var cascadeAsset = JadeStaffMod.ResolveAsset<CascadeStaticData>(f, JadeStaffPolicy.SeismicCrushCascadeGuid);
            bool hasCascade = cascadeAsset != null;
            bool cascadeHasDamage = hasCascade && CascadeHasBuiltInDamage(cascadeAsset!);

            JadeActionTimingSpec slamSpec = baseSlamSpec;
            if (cascadeHasDamage && baseSlamSpec.HitWindows.Length > 0)
            {
                var mainHit = baseSlamSpec.HitWindows[0] with
                {
                    SubDamageId = 0,
                    DamageCompoundingMod = Math.Min(baseSlamSpec.HitWindows[0].DamageCompoundingMod, 0.00),
                };
                slamSpec = baseSlamSpec with { HitWindows = new[] { mainHit } };
            }

            var slamAction = JadeStaffRegistry.BuildCustomAction(
                f, meleeTemplate, slamSpec, slamClip,
                isSpecial: true, attachProjectile: false, publication);

            if (hasCascade)
            {
                AttachSeismicCrushCascade(slamAction, slamSpec);
                if (!cascadeHasDamage)
                    AttachGroundShockwaveSweep(slamAction, slamSpec);
            }
            else
            {
                AttachGroundShockwaveSweep(slamAction, slamSpec);
            }

            JadeHeavyAndParryMoves.ApplyPacingAndFeel(slamAction, JadeStaffPolicy.ActionRuneStaffSlamGuid, slamSpec, globalSpeedMult);
            outActions[JadeStaffPolicy.ActionRuneStaffSlamGuid] = slamAction;
            outSpecs[JadeStaffPolicy.ActionRuneStaffSlamGuid] = slamSpec;

            // ---- Companion unextractable HeroRuneData records for Rune 2 & Rune 3 ----
            for (int i = 0; i < JadeStaffPolicy.AllRuneDescriptors.Length; ++i)
            {
                var desc = JadeStaffPolicy.AllRuneDescriptors[i];
                if (desc.SlotIndex == 0) continue; // Slot 0 (Razor-Rang) registered by JadeStaffRegistry
                var rune = JadeStaffRegistry.TryRegisterCustomRune(f, storage, desc, publication);
                if (rune != null)
                    outRunes[desc.RuneItemGuid] = rune;
            }

            JadeStaffMod.Write("bonus runes registered: spinningBo(f" + spinSpec.TotalFrames +
                               ", hits=" + spinSpec.HitWindows.Length + ", focus=" + spinSpec.FocusCost +
                               ") staffSlam(f" + slamSpec.TotalFrames +
                               ", hits=" + slamSpec.HitWindows.Length + ", focus=" + slamSpec.FocusCost +
                               ", cascade=" + hasCascade + ", cascadeDmg=" + cascadeHasDamage + ")");
        }

        internal static bool CascadeHasBuiltInDamage(CascadeStaticData cascade)
        {
            var events = cascade?.Events;
            if (events == null || events.Count == 0) return false;
            for (int i = 0; i < events.Count; ++i)
            {
                var ev = events[i];
                if (ev == null) continue;
                var reaction = ev.Settings.Reaction;
                if (reaction == CascadeReactionType.DamageArea ||
                    reaction == CascadeReactionType.DirectDamage)
                    return true;
            }
            return false;
        }

        private static void AttachSeismicCrushCascade(ActionData slamAction, JadeActionTimingSpec spec)
        {
            var list = slamAction.TimelineData?.SpawnEntityEvents;
            if (list == null) return;
            list.Clear();

            int maxFrame = Math.Max(2, spec.TotalFrames - 1);
            int spawnFrame = Math.Clamp(JadeStaffPolicy.SeismicCrushSpawnFrame, 1, Math.Max(1, maxFrame - 1));
            int unspawnFrame = Math.Clamp(JadeStaffPolicy.SeismicCrushUnspawnFrame, spawnFrame + 1, maxFrame);
            FP spawnTime = JadeStaffRegistry.FrameFP(spawnFrame);
            FP unspawnTime = JadeStaffRegistry.FrameFP(unspawnFrame);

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
                    Id = JadeStaffMod.MakeGuid(JadeStaffPolicy.SeismicCrushCascadeGuid),
                },
                SpawnParams = new SpawnTransformParams
                {
                    BoneId = (CharacterBoneId)0,
                    PosType = SpawnPositioningType.PlayerPosition,
                    OrientationType = SpawnOrientationType.PlayerOrientation,
                    LocalPos = new FPVector3
                    {
                        X = FP._0,
                        Y = FP._0,
                        Z = JadeStaffRegistry.MakeFp(JadeStaffPolicy.SeismicCrushForwardOffsetMeters),
                    },
                    LocalRot = new FPQuaternion { W = FP._1 },
                    UseSpawnDirection = false,
                    UseSpawnDirectionAsFallback = false,
                    SpawnDirection = default,
                },
            });
        }

        /// <summary>
        /// Enhances Rune 3 (Edenian Staff Slam) with a wide horizontal ground-impact shockwave sweep
        /// at the slam frame so the AoE burst reliably crushes enemies around the point of impact.
        /// </summary>
        private static void AttachGroundShockwaveSweep(ActionData slamAction, JadeActionTimingSpec spec)
        {
            var td = slamAction.TimelineData;
            var list = td?.WeaponColliders;
            if (td == null || list == null || spec.HitWindows.Length == 0) return;

            // Replace the secondary shockwave window (SubDamageId == 1, or append if single window)
            // with a wide horizontal ground sweep centered ahead of the hero at ground/knee height.
            JadeHitWindowSpec shockHit = spec.HitWindows.Length >= 2
                ? spec.HitWindows[1]
                : new JadeHitWindowSpec(
                    Math.Min(spec.TotalFrames - 2, spec.HitWindows[0].StartFrame + 3),
                    Math.Min(spec.TotalFrames - 1, spec.HitWindows[0].EndFrame + 2),
                    1, -0.30, 24.0, 1.75, true, JadeStaffPolicy.DamageVisualCrushHeavy);

            for (int i = list.Count - 1; i >= 0; --i)
            {
                if (list[i] != null && list[i].SubDamageId == shockHit.SubDamageId)
                    list.RemoveAt(i);
            }

            int frames = Math.Max(1, spec.TotalFrames);
            FP totalDuration = JadeStaffRegistry.FrameFP(frames);
            var posKeys = new Il2CppReferenceArray<CurveKeyValuePair<FPVector3>>(frames + 1);
            var rotKeys = new Il2CppReferenceArray<CurveKeyValuePair<FPQuaternion>>(frames + 1);

            // Sweeping horizontal bar at y=0.45m, z=1.35m expanding across x=[-0.95..+0.95] during impact.
            int startF = Math.Clamp(shockHit.StartFrame, 0, frames - 1);
            int endF = Math.Clamp(shockHit.EndFrame, startF + 1, frames);
            for (int i = 0; i <= frames; ++i)
            {
                FP t = i == frames ? totalDuration : JadeStaffRegistry.FrameFP(i);
                double u = Math.Clamp((i - startF) / (double)Math.Max(1, endF - startF), 0.0, 1.0);
                double sweepAngle = (u - 0.5) * Math.PI; // -90 deg to +90 deg wide arc across ground
                double half = sweepAngle * 0.5;
                // Base OBB local +Y rotated 90 deg around Z -> horizontal bar along X, then yawed by sweepAngle around Y.
                var yawQ = new Quat(0f, (float)Math.Sin(half), 0f, (float)Math.Cos(half));
                var horizZ = new Quat(0f, 0f, 0.70710678f, 0.70710678f);
                // Hamilton product yawQ * horizZ
                float rx = yawQ.W * horizZ.X + yawQ.X * horizZ.W + yawQ.Y * horizZ.Z - yawQ.Z * horizZ.Y;
                float ry = yawQ.W * horizZ.Y - yawQ.X * horizZ.Z + yawQ.Y * horizZ.W + yawQ.Z * horizZ.X;
                float rz = yawQ.W * horizZ.Z + yawQ.X * horizZ.Y - yawQ.Y * horizZ.X + yawQ.Z * horizZ.W;
                float rw = yawQ.W * horizZ.W - yawQ.X * horizZ.X - yawQ.Y * horizZ.Y - yawQ.Z * horizZ.Z;
                var q = new Quat(rx, ry, rz, rw).Normalized();

                posKeys[i] = new CurveKeyValuePair<FPVector3>
                {
                    Time = t,
                    Value = new FPVector3
                    {
                        X = JadeStaffRegistry.MakeFp(Math.Sin(sweepAngle) * 0.45),
                        Y = JadeStaffRegistry.MakeFp(0.48),
                        Z = JadeStaffRegistry.MakeFp(1.15 + u * 0.65),
                    },
                };
                rotKeys[i] = new CurveKeyValuePair<FPQuaternion>
                {
                    Time = t,
                    Value = new FPQuaternion
                    {
                        X = JadeStaffRegistry.MakeFp(q.X),
                        Y = JadeStaffRegistry.MakeFp(q.Y),
                        Z = JadeStaffRegistry.MakeFp(q.Z),
                        W = JadeStaffRegistry.MakeFp(q.W),
                    },
                };
            }

            FP start = JadeStaffRegistry.FrameFP(startF);
            FP end = JadeStaffRegistry.FrameFP(endF);
            var strike = new DamageBalanceData
            {
                BaseDamage = FP._0,
                DamagePercentageModifier = FP._0,
                DamageCompoundingPercentageModifier = JadeStaffRegistry.MakeFp(shockHit.DamageCompoundingMod),
                FocusGainOnHitPercentageModifier = FP._0,
                BasePoiseOffset = JadeStaffRegistry.MakeFp(shockHit.BasePoiseOffset),
                PoisePercentageModifier = FP._0,
                BaseStaggerOffset = JadeStaffRegistry.MakeFp(shockHit.BasePoiseOffset * 0.65),
                KickbackMulti = JadeStaffRegistry.MakeFp(shockHit.KickbackMulti),
                DamageSchool = (DamageSchool)JadeStaffPolicy.DamageSchoolPhysical,
                Parryable = (ParryableMode)JadeStaffPolicy.ParryableModeForceParryable,
                KnockDown = true,
                DestroyDestructible = true,
                VisualType = (DamageVisualType)JadeStaffPolicy.DamageVisualCrushHeavy,
                AttackDirection = (AttackDirection)JadeStaffPolicy.AttackDirectionRightToLeft,
            };

            list.Add(new QuantumWeaponCollider
            {
                BoneId = (CharacterBoneId)JadeStaffPolicy.CharacterBoneRightHandWeaponSocket,
                ColliderIdRef = new AssetRefWeaponColliderID { Id = JadeStaffMod.MakeGuid(JadeStaffPolicy.RightBladeColliderIdGuid) },
                StartTime = start,
                EndTime = end,
                WindowsStartTime = start,
                WindowEndTime = end,
                SubDamageId = shockHit.SubDamageId,
                UseAlternateStrikeData = true,
                IsProjectile = false,
                IsOptional = false,
                PositionCurve = new FPVector3Curve { Keys = posKeys },
                RotationCurve = new FPQuaternionCurve { Keys = rotKeys },
                DirectionCurve = new FPVector3Curve(),
                StrikeData = strike,
            });
        }

        /// <summary>
        /// Configures the Jade Bo Staff as a true Golden Unique weapon (ItemRarity.Gold = 3) with
        /// runtime-validated shipped Golden Weapon enchantments (disjoint from TownEconomy B1 demotions).
        /// </summary>
        internal static void ApplyGoldUniqueConfig(Frame f, WeaponStaticData weapon)
        {
            try
            {
                var unique = weapon.UniqueItemConfig;
                if (unique == null)
                {
                    JadeStaffMod.Write("WARN gold unique config skipped: WeaponStaticData.UniqueItemConfig is null");
                    return;
                }
                unique.IsUnique = true;
                unique.UniqueRarity = (ItemRarity)JadeStaffPolicy.ItemRarityGold;

                var chosen = new List<long>(JadeStaffPolicy.MaxUniqueEnchantments);
                var seen = new HashSet<long>();

                foreach (long candGuid in JadeStaffPolicy.PreferredUniqueEnchantmentGuids)
                {
                    if (chosen.Count >= JadeStaffPolicy.MaxUniqueEnchantments) break;
                    if (!seen.Add(candGuid)) continue;
                    var ench = JadeStaffMod.ResolveAsset<EnchantmentData>(f, candGuid);
                    if (ench == null) continue;
                    if (!JadeStaffPolicy.IsValidGoldenWeaponEnchantment(
                            (int)ench.Type,
                            (int)ench.ItemType,
                            ench.ModifierDataRef.Id.Value != 0))
                        continue;
                    chosen.Add(candGuid);
                }

                // Fallback: scan shipped Golden unique weapons in ArmamentSystem for validated Gold/Weapon affixes.
                if (chosen.Count < JadeStaffPolicy.MaxUniqueEnchantments)
                {
                    var armaments = f.ArmamentSystem?.Armaments;
                    if (armaments != null)
                    {
                        for (int i = 0; i < armaments.Length && chosen.Count < JadeStaffPolicy.MaxUniqueEnchantments; ++i)
                        {
                            var arm = armaments[i];
                            if (arm?.Weapons == null) continue;
                            for (int w = 0; w < arm.Weapons.Count && chosen.Count < JadeStaffPolicy.MaxUniqueEnchantments; ++w)
                            {
                                long wid = arm.Weapons[w].Id.Value;
                                if (wid <= 0) continue;
                                var ws = JadeStaffMod.ResolveAsset<WeaponStaticData>(f, wid);
                                var srcUnique = ws?.UniqueItemConfig;
                                if (srcUnique == null || !srcUnique.IsUnique || srcUnique.UniqueEnchantments == null) continue;
                                var srcList = srcUnique.UniqueEnchantments.m_list;
                                if (srcList == null) continue;
                                for (int e = 0; e < srcList.Count && chosen.Count < JadeStaffPolicy.MaxUniqueEnchantments; ++e)
                                {
                                    long eg = srcList[e]?.Enchantment.Id.Value ?? 0L;
                                    if (eg <= 0 || !seen.Add(eg)) continue;
                                    var ench = JadeStaffMod.ResolveAsset<EnchantmentData>(f, eg);
                                    if (ench == null) continue;
                                    if (!JadeStaffPolicy.IsValidGoldenWeaponEnchantment(
                                            (int)ench.Type,
                                            (int)ench.ItemType,
                                            ench.ModifierDataRef.Id.Value != 0))
                                        continue;
                                    chosen.Add(eg);
                                }
                            }
                        }
                    }
                }

                var list = unique.UniqueEnchantments ?? new UniqueEnchantmentsList();
                list.Clear();
                for (int i = 0; i < chosen.Count; ++i)
                {
                    list.Add(new UniqueEnchantment
                    {
                        Enchantment = new AssetRefEnchantmentData { Id = JadeStaffMod.MakeGuid(chosen[i]) },
                    });
                }
                unique.UniqueEnchantments = list;
                weapon.UniqueItemConfig = unique;

                JadeStaffMod.Write("gold unique config applied: rarity=Gold(3) validatedEnchants=" + chosen.Count);
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("gold-unique-config", e);
            }
        }

        private static int _cachedWeaponCompIdx = -1;

        /// <summary>
        /// Initializes all 3 exclusive static rune slots (_RuneSlots_[0..2]: Razor-Rang, Spinning Bo, Staff Slam)
        /// directly on a newly created Jade Bo Staff item entity (in inventory or shop) so hovering it immediately
        /// shows all 3 unextractable runes before equipping. Strict Gate 2c compliance (no EntityRefExtensions).
        /// </summary>
        internal static bool InitStaticRuneSlotsOnWeaponEntity(Frame f, EntityRef weaponEntity, int weaponIdx = -1)
        {
            if (f == null || !weaponEntity.IsValid) return false;
            int idx = weaponIdx > 0 ? weaponIdx : _cachedWeaponCompIdx;
            if (idx <= 0)
            {
                idx = ComponentTypeId.GetComponentIndex("WeaponComponent");
                _cachedWeaponCompIdx = idx;
            }
            if (idx <= 0 || !f.Has(weaponEntity, idx)) return false;

            var wc = (WeaponComponent*)f.GetPointer(weaponEntity, idx);
            if (wc == null) return false;

            var slots = (HeroRuneSlot*)&wc->_RuneSlots_;
            bool changed = false;
            int wantSlots = Math.Min(3, JadeStaffPolicy.StaticRuneSlotCount);
            for (int i = 0; i < wantSlots; ++i)
            {
                if (slots[i].Rune.m_index == 0 &&
                    (slots[i].IsStaticSlot.Value == 0 ||
                     slots[i].Unlocked.Value == 0 ||
                     slots[i].SlotOverwritten.Value != 0))
                {
                    slots[i].IsStaticSlot = new QBoolean { Value = 1 };
                    slots[i].Unlocked = new QBoolean { Value = 1 };
                    slots[i].SlotOverwritten = default;
                    changed = true;
                }
            }
            return changed;
        }

        /// <summary>
        /// Ensures all 3 exclusive static rune slots (_RuneSlots_[0..2]: Razor-Rang, Spinning Bo, Staff Slam)
        /// are marked static, unlocked, and non-overwritten on the equipped Jade Bo Staff.
        /// Uses ComponentTypeId + GetPointer (strict Gate 2c compliance; zero EntityRefExtensions calls).
        /// </summary>
        internal static void SyncStaticRuneSlots(Frame f, EntityRef hero, int weaponIdx)
        {
            if (weaponIdx <= 0) return;
            var mainhand = EquipmentAPI.GetEquippedMainhand(f, hero);
            if (!mainhand.IsValid || !f.Has(mainhand, weaponIdx)) return;

            var arm = ArmamentAPI.TryGetRuntimeArmament(f, mainhand);
            if (arm == null || arm.Id.Value != JadeStaffPolicy.ArmamentGuid) return;

            if (InitStaticRuneSlotsOnWeaponEntity(f, mainhand, weaponIdx))
            {
                f.Events.RuneWeaponModificationEvent(hero, RuneModificationType.ArmamentReload, default, mainhand, 0);
                JadeStaffMod.Write("synced " + Math.Min(3, JadeStaffPolicy.StaticRuneSlotCount) +
                                   " static rune slots on equipped Jade Staff entity=" + mainhand.Raw);
            }
        }
    }
}
