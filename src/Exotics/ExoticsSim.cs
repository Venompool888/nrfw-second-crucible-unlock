using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Nrfw;

namespace NRFWExotics
{
    public sealed partial class ExoticsMod
    {
        private static readonly HashSet<IntPtr> PrefixStorages = new();
        private static readonly HashSet<IntPtr> PostfixStorages = new();
        private static readonly HashSet<IntPtr> ArmamentPostStorages = new();
        private static volatile ExoticsSession _session;

        // Keep the proxy alive: identical GUIDs do not imply identical selection maps.
        private static readonly Dictionary<long, ShippedSelectionPatch> ShippedSelectionPatches = new();
        private static readonly HashSet<long> SelectionBlockedItems = new();

        private sealed class ShippedSelectionPatch
        {
            internal ArmamentActionSelectionSetNew Map;
            internal SelectionMapWriter.SlotSnapshot[] Vanilla;
            internal readonly Dictionary<int, Il2CppReferenceArray<ActionAndOverride>> Written = new();
            internal bool Disabled;
        }

        private sealed class ExoticsSession
        {
            internal IntPtr Storage;
            internal IntPtr Manager;
            internal readonly Dictionary<long, RegisteredPipe> Pipes = new();
            internal readonly ViewOwnership WhipViewRows = new();
            internal bool PlagueWhipArmamentReady;
            internal bool PlagueWhipArmamentViewMapped;
            internal bool StockWritten;
            internal bool ShelvesDone;
            internal bool PipeShelvesDone;
            internal int HeroFrames;
            internal bool ViewContextWaitLogged;
            internal bool CoopSkipLogged;
        }

        private sealed class RegisteredPipe
        {
            internal CustomPipeSpec Spec;
            internal WeaponStaticData Item;
            internal RuntimeArmament Armament;
            internal ArmamentActionSelectionData CustomActionSelection;
            internal volatile bool ViewReady;
            internal bool ArmamentViewMapped;
        }

        private static void ResetSession()
        {
            Nrfw.FrameWriteGate.RetireStock(Write);
            _session = null;
            SelectionBlockedItems.Clear();
            PrefixStorages.Clear();
            PostfixStorages.Clear();
            ArmamentPostStorages.Clear();
        }

        private static ExoticsSession SessionFor(Frame f)
        {
            var s = _session;
            return s != null && f?.InstanceDataStorage?.Pointer == s.Storage ? s : null;
        }

        // ---- Prefix: runs before InitializeContentSystem.OnInit builds RuntimeArmaments & storage tables ----

        private static void BeforeContentInit(Frame __0)
        {
            _worldSimSeen = true;
            if (!_enabled || __0 == null) return;
            try
            {
                var storage = __0.InstanceDataStorage;
                if (storage == null || !PrefixStorages.Add(storage.Pointer)) return;

                EnsureBalanceConfigWeaponTypes(__0);

                if (_config.EnableExoticWeapons)
                {
                    SanitizeHookSpawns(__0, ExoticsPolicy.JawGutterSkill1Guid);
                    SanitizeHookSpawns(__0, ExoticsPolicy.JawGutterSkill2Guid);
                    RepairSpearProjectile(__0);
                    PatchJawGutterPrefix(__0);
                    PatchFrigidSkullPrefix(__0);
                    PatchPlagueWhipPrefix(__0);
                }
                if (_config.EnableOffhandPipes)
                {
                    StripHealAuraPlaceholderRunes(__0, null);
                }
                if (_config.EnableSnapTrap)
                {
                    PatchSnapTrapPrefix(__0);
                }
                if (_config.EnablePrototypeSpells)
                {
                    PatchPrototypeSpellsPrefix(__0);
                }
            }
            catch (Exception e)
            {
                ReportError("content-init-prefix", e);
            }
        }

        // ---- Postfix: runs after InitializeContentSystem.OnInit; registers runtime armaments, pipes & shops ----

        private static void AfterContentInit(Frame __0)
        {
            if (!_enabled || __0 == null) return;
            try
            {
                var storage = __0.InstanceDataStorage ?? throw new InvalidOperationException("InstanceDataStorage missing");
                var manager = __0.Context.ResourceManager ?? throw new InvalidOperationException("ResourceManager missing");
                if (!PostfixStorages.Add(storage.Pointer)) return;

                // T-074: when the game's own InitializeContentSystem.Initialize failed, no armaments or item rows exist.
                // Registering items or stocking vendors on that frame only adds noise and half-built state.
                string upstream = ContentInitProblem(__0, storage);
                if (upstream != null)
                {
                    Write("content init FAILED upstream; skipping postfix (" + upstream + ")");
                    return;
                }

                var session = new ExoticsSession { Storage = storage.Pointer, Manager = manager.Pointer };

                if (_config.EnableExoticWeapons)
                {
                    EnsureOrbFrostRuneCompatibility(__0, storage);
                    EnsureWhipPlagueRuneCompatibility(__0, storage);
                    session.PlagueWhipArmamentReady = TryRegisterPlagueWhipArmament(__0, storage);
                }

                if (_config.EnableOffhandPipes)
                {
                    StripHealAuraPlaceholderRunes(__0, storage);
                    foreach (var spec in ExoticsPolicy.CustomPipes)
                    {
                        try
                        {
                            var reg = RegisterCustomPipe(__0, storage, spec);
                            session.Pipes[spec.ItemGuid] = reg;
                        }
                        catch (Exception e)
                        {
                            Write("pipe " + spec.Key + " SIM NOT READY: " + e.GetType().Name + ": " + e.Message);
                        }
                    }
                }

                _session = session;

                // Static stock is rebuilt on the first verified frame with a confirmed datastore.

                Write("content init done: pipes=" + session.Pipes.Count + "/" + (_config.EnableOffhandPipes ? ExoticsPolicy.CustomPipes.Length : 0) +
                      " plagueWhipArm=" + session.PlagueWhipArmamentReady + " offline=" + IsOfflineFrame(__0));
            }
            catch (Exception e)
            {
                ReportError("content-init-postfix", e);
            }
        }

        // Runs after ArmamentSystem.OnInit finishes populating m_weaponToArmamentRef for shipped and dynamic weapons.
        private static void AfterArmamentSystemInit(ArmamentSystem __instance, Frame __0)
        {
            if (!_enabled || __instance == null || __0 == null) return;
            try
            {
                var storage = __0.InstanceDataStorage;
                if (storage == null || !ArmamentPostStorages.Add(storage.Pointer)) return;

                if (_config.EnableExoticWeapons)
                {
                    VerifyRegisteredArmament(__instance, __0, "jawGutter", ExoticsPolicy.JawGutterItemGuid,
                        ExoticsPolicy.JawGutterArmamentGuid, ExoticsPolicy.ClawColliderDataGuid);
                    VerifyRegisteredArmament(__instance, __0, "frigidSkull", ExoticsPolicy.FrigidSkullItemGuid,
                        ExoticsPolicy.FrigidSkullArmamentGuid);
                    VerifyRegisteredArmament(__instance, __0, "plagueWhip", ExoticsPolicy.PlagueWhipItemGuid,
                        ExoticsPolicy.PlagueWhipRuntimeArmamentGuid);
                }
            }
            catch (Exception e)
            {
                ReportError("armament-init-postfix", e);
            }
        }

        // ---- BalanceConfigData WeaponType Fallbacks (Orb=32, Whip=36, Pipe=39) ----------------

        private static void EnsureBalanceConfigWeaponTypes(Frame f)
        {
            try
            {
                var balance = Asset<BalanceConfigData>(f, ExoticsPolicy.BalanceConfigGuid);
                var modifiers = balance?.Weapon?.CoreStatModifiers;
                if (modifiers == null)
                {
                    Write("balance fallback SKIP: CoreStatModifiers unavailable");
                    return;
                }
                int added = 0;
                foreach (var (targetId, fallbackId) in ExoticsPolicy.BalanceTypeFallbacks)
                {
                    var target = (WeaponType)targetId;
                    var fallback = (WeaponType)fallbackId;
                    if (modifiers.ContainsKey(target)) continue;
                    if (!modifiers.ContainsKey(fallback)) continue;
                    modifiers[target] = modifiers[fallback];
                    ++added;
                    Write("balance fallback: WeaponType=" + targetId + " copied from WeaponType=" + fallbackId);
                }
                if (added == 0) Write("balance check: WeaponTypes 32/36/39 already present");
            }
            catch (Exception e)
            {
                ReportError("balance-fallback", e);
            }
        }

        // ---- Module A1: Jaw Gutter (991199166842806880) ---------------------------------------

        private static void SanitizeHookSpawns(Frame f, long actionGuid)
        {
            var timeline = Asset<ActionData>(f, actionGuid)?.TimelineData
                ?? throw new InvalidOperationException("missing jawGutter timeline " + actionGuid);
            var events = timeline.SpawnEntityEvents;
            int before = events.Count;
            var kept = new List<long>(before);
            bool Exists(long id) => Asset<EntityData>(f, id) != null;
            for (int i = before - 1; i >= 0; --i)
            {
                long target = events[i]?.entityToSpawn.Id.Value ?? 0;
                if (ExoticsPolicy.ResolveTarget(target, Exists) == 0) events.RemoveAt(i);
                else kept.Add(target);
            }
            var read = timeline.SpawnEntityEvents;
            if (read.Count != kept.Count) throw new InvalidOperationException("jawGutter spawn count mismatch " + actionGuid);
            for (int i = 0; i < kept.Count; ++i)
                if (read[i].entityToSpawn.Id.Value != kept[kept.Count - 1 - i])
                    throw new InvalidOperationException("jawGutter spawn target mismatch " + actionGuid);
            Write("jawGutter actions sanitized action=" + actionGuid + " removed=" + (before - read.Count) + " kept=" + read.Count);
        }

        private static void RepairSpearProjectile(Frame f)
        {
            var spear = Asset<RangedAttackData>(f, ExoticsPolicy.FrostOrbSkillAirSpearGuid)
                ?? throw new InvalidOperationException("missing frostOrbSkillAirSpear");
            var donor = Asset<ActionData>(f, ExoticsPolicy.IceDartActionGuid)?.TimelineData?.ProjectileEvents;
            const long dart = ExoticsPolicy.IceDartProjectileGuid;
            bool Exists(long id) => Asset<ProjectileData>(f, id) != null;
            if (donor?.Count != 1 || donor[0]?.OverrideProjectile.Id.Value != dart || !Exists(dart))
                throw new InvalidOperationException("iceDart projectile donor mismatch");
            long target = ExoticsPolicy.ResolveTarget(spear.ProjectileData.Id.Value, Exists, dart);
            spear.ProjectileData = new AssetRefProjectileData { Id = MakeGuid(target) };
            // Reuse the shipped timeline event (including bone, spawn and release parameters); never edit the donor.
            spear.TimelineData.ProjectileEvents = donor;
            var read = spear.TimelineData.ProjectileEvents;
            long actual = spear.ProjectileData.Id.Value;
            if (actual != target || read?.Count != 1 || read[0]?.Pointer != donor[0].Pointer || read[0].OverrideProjectile.Id.Value != dart)
                throw new InvalidOperationException("frostOrbSkillAirSpear projectile readback mismatch");
            Write("frigidSkull spear verified default=" + actual + " events=" + read.Count + " override=" + read[0].OverrideProjectile.Id.Value);
        }

        private static void PatchJawGutterPrefix(Frame f)
        {
            var weapon = Asset<WeaponStaticData>(f, ExoticsPolicy.JawGutterItemGuid);
            if (weapon == null) { Write("WARN missing jawGutter WeaponStaticData"); return; }

            // T-074: the shipped selection asset is patched first, with snapshot/verify/rollback. If it cannot be patched
            // the item stays exactly as shipped (not approved, not stocked) and the world still loads.
            if (!ApplyShippedSelectionPatch(f, "jawGutter", ExoticsPolicy.JawGutterActionsGuid, ExoticsPolicy.JawGutterItemGuid, new[]
                {
                    (ArmamentActionType.Specials, new[] { ExoticsPolicy.KatarAttackA1ActionGuid, ExoticsPolicy.KatarAttackD1ActionGuid }),
                    (ArmamentActionType.Parries, new[] { ExoticsPolicy.OneHandSharedParryActionGuid }),
                }))
            {
                Write("module-A jawGutter SKIPPED: shipped action selection left vanilla");
                return;
            }

            weapon.ThomasApproved = true;
            weapon.CanBeDropped = true;
            weapon.CanBeSold = true;
            weapon.AllowOffhandSpecials = true;
            weapon.Block = new AssetRefWeaponBlockData { Id = MakeGuid(ExoticsPolicy.LightShieldBlockDataGuid) };
            weapon.WeaponCollider = new AssetRefWeaponColliderData { Id = MakeGuid(ExoticsPolicy.ClawColliderDataGuid) };
            weapon.DefaultDamageVisualType = (DamageVisualType)ExoticsPolicy.DamageVisualSlashLight;

            Write("module-A jawGutter patched block=lightShield parry=oneHandShared specials=katarAttackA1+katarAttackD1 actions=True");
        }

        // ---- Module A2: Frigid Skull (1861471745139984486) ------------------------------------

        private static void PatchFrigidSkullPrefix(Frame f)
        {
            var weapon = Asset<WeaponStaticData>(f, ExoticsPolicy.FrigidSkullItemGuid);
            if (weapon == null) { Write("WARN missing frigidSkull WeaponStaticData"); return; }

            if (!ApplyShippedSelectionPatch(f, "frigidSkull", ExoticsPolicy.FrigidSkullActionsGuid, ExoticsPolicy.FrigidSkullItemGuid, new[]
                {
                    (ArmamentActionType.Specials, new[] { ExoticsPolicy.FrostOrbSkillAirSpearGuid, ExoticsPolicy.IceDartActionGuid }),
                    (ArmamentActionType.Parries, new[] { ExoticsPolicy.SmallShieldParryActionGuid }),
                }))
            {
                Write("module-A frigidSkull SKIPPED: shipped action selection left vanilla");
                return;
            }

            weapon.ThomasApproved = true;
            weapon.CanBeDropped = true;
            weapon.CanBeSold = true;
            weapon.Class = (WeaponClass)ExoticsPolicy.WeaponClassOrb;
            weapon.DamageSchool = (DamageSchool)ExoticsPolicy.DamageSchoolCold;
            weapon.AllowOffhandSpecials = true;

            bool animOk = RepairEmptyActionAnimations(f, ExoticsPolicy.FrostOrbSkillAirSpearGuid, ExoticsPolicy.IceDartActionGuid,
                ExoticsPolicy.ActionArchetypeBasic, "frostOrbSkillAirSpear");

            // Convert shipped obsolete ResourceType.Energy (0) cost on frostOrbSkillAirSpearData to ResourceType.Focus (3).
            bool costFixed = false;
            var spearAction = Asset<ActionData>(f, ExoticsPolicy.FrostOrbSkillAirSpearGuid);
            if (spearAction?.Cost?.Costs != null && spearAction.Cost.Costs.Length > 0 && spearAction.Cost.Costs[0] != null)
            {
                if ((int)spearAction.Cost.Costs[0].Resource == ExoticsPolicy.ResourceTypeEnergy)
                {
                    spearAction.Cost.Costs[0].Resource = Il2Cpp.ResourceType.Focus;
                    costFixed = true;
                }
            }

            Write("module-A frigidSkull patched anim=" + animOk + " energyToFocus=" + costFixed + " actions=True");
        }

        private static void EnsureOrbFrostRuneCompatibility(Frame f, InstanceDataStorageSystem storage)
        {
            try
            {
                long[] frostRunes = { ExoticsPolicy.IceDartRuneGuid, ExoticsPolicy.IceboltRuneGuid };
                int updated = 0;
                foreach (long runeGuid in frostRunes)
                {
                    var heroRune = Asset<HeroRuneData>(f, runeGuid);
                    var classes = heroRune?.CompatibleClasses;
                    if (classes == null || classes.Length == 0) continue;

                    var ints = new int[classes.Length];
                    for (int i = 0; i < classes.Length; ++i) ints[i] = (int)classes[i];
                    if (!ExoticsPolicy.ShouldAddOrbCompatibility(ints)) continue;

                    var grown = new Il2CppStructArray<WeaponClass>(classes.Length + 1);
                    for (int i = 0; i < classes.Length; ++i) grown[i] = classes[i];
                    grown[classes.Length] = (WeaponClass)ExoticsPolicy.WeaponClassOrb;
                    heroRune.CompatibleClasses = grown;

                    if (storage.m_storageRuneData?.m_lookup?.ContainsKey(runeGuid) == true)
                    {
                        var runtimeRune = storage.Resolve(new RuneDataId { InternalId = runeGuid }).Get(f);
                        if (runtimeRune != null) runtimeRune.CompatibleClasses = grown;
                    }
                    ++updated;
                }
                Write("module-A frigidSkull orb frost-rune compat updated=" + updated);
            }
            catch (Exception e)
            {
                ReportError("orb-frost-runes", e);
            }
        }

        private static void VerifyRegisteredArmament(ArmamentSystem armSys, Frame f, string label, long itemGuid, long expectedArmGuid, long fallbackColliderGuid = 0)
        {
            if (SelectionBlockedItems.Contains(itemGuid))
            {
                Write("module-A " + label + " NOT PATCHED this process (selection guard); armament left vanilla");
                return;
            }
            armSys ??= f.ArmamentSystem;
            if (armSys == null) return;
            if (!armSys.TryGetArmamentRef(new AssetRefWeaponStaticData { Id = MakeGuid(itemGuid) }, out var armRef) || armRef.IsDefault)
            {
                Write("WARN " + label + " TryGetArmamentRef missing for " + itemGuid);
                return;
            }
            var arm = armRef.Get(f);
            if (arm != null && arm.WeaponCollider.Id.Value == 0 && fallbackColliderGuid != 0)
                arm.WeaponCollider = new AssetRefWeaponColliderData { Id = MakeGuid(fallbackColliderGuid) };
            var ctx = f.Cast<IAssetResolutionContext>();
            int normal = arm?.GetCombo(ctx, ArmamentActionType.NormalCombos)?.Length ?? 0;
            int specials = arm?.GetCombo(ctx, ArmamentActionType.Specials)?.Length ?? 0;
            int parries = arm?.GetCombo(ctx, ArmamentActionType.Parries)?.Length ?? 0;
            long colliderId = arm?.WeaponCollider.Id.Value ?? 0;
            Write("module-A " + label + " VERIFIED arm=" + (arm?.Id.Value ?? 0) +
                  " (expected=" + expectedArmGuid + ") normal=" + normal + " specials=" + specials +
                  " parries=" + parries + " collider=" + HexId(colliderId));
        }

        // ---- Module A3: Plague Whip (2232192930848503959) -------------------------------------

        private static void PatchPlagueWhipPrefix(Frame f)
        {
            var weapon = Asset<WeaponStaticData>(f, ExoticsPolicy.PlagueWhipItemGuid);
            if (weapon == null) { Write("WARN missing plagueWhip WeaponStaticData"); return; }

            weapon.ThomasApproved = true;
            weapon.CanBeDropped = true;
            weapon.CanBeSold = true;
            weapon.Class = (WeaponClass)ExoticsPolicy.WeaponClassWhip;
            weapon.BackstabClass = (WeaponClass)ExoticsPolicy.WeaponClassWhip;
            var itemType = weapon.ItemType;
            itemType.WeaponType = (WeaponType)ExoticsPolicy.WeaponTypeWhip;
            weapon.ItemType = itemType;
            weapon.HandType = (HandType)ExoticsPolicy.HandTypeOneHandedMelee;
            weapon.DamageSchool = (DamageSchool)ExoticsPolicy.DamageSchoolPlague;
            weapon.DefaultDamageVisualType = (DamageVisualType)ExoticsPolicy.DamageVisualSlashLight;
            weapon.BaseAttributes = (AttributeMask)ExoticsPolicy.AttrDexterity;
            if (weapon.DropLevel < ExoticsPolicy.PlagueWhipMinDropLevel)
                weapon.DropLevel = ExoticsPolicy.PlagueWhipMinDropLevel;
            weapon.AllowOffhandSpecials = true;

            var sweep = Asset<ActionData>(f, ExoticsPolicy.PlagueSweepActionGuid);
            PatchActionFocusCost(sweep, 25, "plagueSweep");
            EnsureWhipRiposteFinishers(f);

            Write("module-A plagueWhip prefix patched class=33 wtype=36 hand=1 dropLvl=" + weapon.DropLevel +
                  " school=Plague visual=SlashLight");
        }

        private static void EnsureWhipRiposteFinishers(Frame f)
        {
            try
            {
                int added = 0;
                int already = 0;
                foreach (long cfgGuid in ExoticsPolicy.RiposteFinisherConfigGuids)
                {
                    var cfg = Asset<FinisherWeaponConfig>(f, cfgGuid);
                    var pairs = cfg?.FinisherPairs;
                    if (pairs == null || pairs.Length == 0) continue;

                    var classes = new int[pairs.Length];
                    AssetRefFinisherPairedActionData swordAction = default;
                    bool hasWhip = false;
                    for (int i = 0; i < pairs.Length; ++i)
                    {
                        var pair = pairs[i];
                        if (pair == null) continue;
                        classes[i] = (int)pair.Class;
                        if ((int)pair.Class == ExoticsPolicy.WeaponClassWhip)
                            hasWhip = true;
                        if ((int)pair.Class == ExoticsPolicy.WeaponClassStraightSword)
                            swordAction = pair.PairedAction;
                    }

                    if (!ExoticsPolicy.ShouldAddWhipRiposteFinisher(classes) || swordAction.Id.Value == 0)
                    {
                        if (hasWhip) ++already;
                        continue;
                    }

                    var grown = new Il2CppReferenceArray<FinisherWeaponConfig.WeaponFinisherPair>(pairs.Length + 1);
                    for (int i = 0; i < pairs.Length; ++i)
                        grown[i] = pairs[i];
                    grown[pairs.Length] = new FinisherWeaponConfig.WeaponFinisherPair
                    {
                        Class = (WeaponClass)ExoticsPolicy.WeaponClassWhip,
                        PairedAction = swordAction,
                    };
                    cfg.FinisherPairs = grown;
                    ++added;
                }
                Write("module-A plagueWhip riposte finishers ensured: added=" + added +
                      " already=" + already + "/" + ExoticsPolicy.RiposteFinisherConfigGuids.Length);
            }
            catch (Exception e)
            {
                ReportError("whip-riposte-finishers", e);
            }
        }

        private static void EnsureWhipPlagueRuneCompatibility(Frame f, InstanceDataStorageSystem storage)
        {
            try
            {
                int updated = 0;
                foreach (long runeGuid in ExoticsPolicy.WhipExtraPlagueRuneGuids)
                {
                    var heroRune = Asset<HeroRuneData>(f, runeGuid);
                    var classes = heroRune?.CompatibleClasses;
                    if (classes == null || classes.Length == 0) continue;

                    var ints = new int[classes.Length];
                    for (int i = 0; i < classes.Length; ++i) ints[i] = (int)classes[i];
                    if (!ExoticsPolicy.ShouldAddWhipRuneCompatibility(ints)) continue;

                    var grown = new Il2CppStructArray<WeaponClass>(classes.Length + 1);
                    for (int i = 0; i < classes.Length; ++i) grown[i] = classes[i];
                    grown[classes.Length] = (WeaponClass)ExoticsPolicy.WeaponClassWhip;
                    heroRune.CompatibleClasses = grown;

                    if (storage.m_storageRuneData?.m_lookup?.ContainsKey(runeGuid) == true)
                    {
                        var runtimeRune = storage.Resolve(new RuneDataId { InternalId = runeGuid }).Get(f);
                        if (runtimeRune != null) runtimeRune.CompatibleClasses = grown;
                    }
                    ++updated;
                }
                Write("module-A plagueWhip plague-rune compat updated=" + updated + "/" + ExoticsPolicy.WhipExtraPlagueRuneGuids.Length);
            }
            catch (Exception e)
            {
                ReportError("whip-plague-runes", e);
            }
        }

        private static FP MakeFp(double value) =>
            new FP { RawValue = (long)Math.Round(value * 65536.0) };

        private static AssetRefWeaponColliderData EnsurePlagueWhipColliderData(
            Frame f, AssetRefWeaponColliderData fallbackCollider, ArmamentPublication publication)
        {
            var colliderGuid = MakeGuid(ExoticsPolicy.PlagueWhipRuntimeColliderGuid);
            if (f.DynamicAssetDB.FindAsset(colliderGuid)?.TryCast<WeaponColliderData>() != null)
                return new AssetRefWeaponColliderData { Id = colliderGuid };

            var template = Asset<WeaponColliderData>(f, ExoticsPolicy.CoiledDawnColliderDataGuid)
                ?? (fallbackCollider.Id.Value != 0 ? Asset<WeaponColliderData>(f, fallbackCollider.Id.Value) : null);
            if (template == null)
            {
                Write("module-A plagueWhip collider fallback: template WeaponColliderData missing");
                return fallbackCollider;
            }

            var cloned = CloneAsset(f, template, "NRFW/Exotics/plagueWhip/ColliderData");
            var cols = cloned.Colliders;
            int scaled = 0;
            if (cols != null)
            {
                var bladeExtents = new FPVector3
                {
                    X = MakeFp(ExoticsPolicy.PlagueWhipBladeExtentX),
                    Y = MakeFp(ExoticsPolicy.PlagueWhipBladeExtentY),
                    Z = MakeFp(ExoticsPolicy.PlagueWhipBladeExtentZ),
                };
                var bladeOffset = new FPVector3
                {
                    X = default,
                    Y = MakeFp(ExoticsPolicy.PlagueWhipBladeOffsetY),
                    Z = default,
                };
                for (int i = 0; i < cols.Length; ++i)
                {
                    var col = cols[i];
                    if (col == null || !ExoticsPolicy.ShouldScaleWhipBladeCollider(col.ColliderID.Id.Value))
                        continue;
                    col.Extents = bladeExtents;
                    col.Offset = bladeOffset;
                    ++scaled;
                }
            }

            publication.Publish(f, cloned, colliderGuid);
            Write("module-A plagueWhip collider READY guid=" + HexId(ExoticsPolicy.PlagueWhipRuntimeColliderGuid) +
                  " scaledBlade=" + scaled + "/" + (cols?.Length ?? 0));
            return new AssetRefWeaponColliderData { Id = colliderGuid };
        }

        private static bool TryRegisterPlagueWhipArmament(Frame f, InstanceDataStorageSystem storage)
        {
            try
            {
                var armamentSystem = f.ArmamentSystem ?? throw new InvalidOperationException("ArmamentSystem missing");
                var existingArmaments = armamentSystem.Armaments ?? throw new InvalidOperationException("ArmamentSystem.Armaments missing");

                var whipGuid = MakeGuid(ExoticsPolicy.PlagueWhipItemGuid);
                if (armamentSystem.TryGetArmamentRef(new AssetRefWeaponStaticData { Id = whipGuid }, out var existingRef) &&
                    !existingRef.IsDefault)
                {
                    Write("module-A plagueWhip already has RuntimeArmament; keeping existing");
                    return true;
                }

                var armGuid = MakeGuid(ExoticsPolicy.PlagueWhipRuntimeArmamentGuid);
                var selectionGuid = MakeGuid(ExoticsPolicy.PlagueWhipRuntimeActionSelectionGuid);
                if (f.DynamicAssetDB.FindAsset(selectionGuid) != null ||
                    storage.m_storageRuntimeArmament.m_lookup.ContainsKey(armGuid.Value))
                    throw new InvalidOperationException("plagueWhip runtime armament GUID collision");

                RuntimeArmament templateArm = FindRuntimeArmament(existingArmaments, ExoticsPolicy.CoiledDawnArmamentGuid)
                    ?? FindRuntimeArmament(existingArmaments, ExoticsPolicy.BloodRustedSwordArmamentGuid)
                    ?? throw new InvalidOperationException("coiledDawn/bloodRustedSword RuntimeArmament missing");

                // Use Wakizashis (wide sweeping 1H combos) instead of CurvedSwords so it feels distinct from Sailor Cutlass.
                var baseSelection = Asset<ArmamentActionSelectionData>(f, ExoticsPolicy.WakizashisActionsGuid)
                    ?? throw new InvalidOperationException("wakizashis.actions missing");
                var customSelection = CloneAsset(f, baseSelection, "NRFW/Exotics/plagueWhip/Actions");
                SetSelectionEntry(f, customSelection.SelectionData, ArmamentActionType.Specials,
                    new[] { ExoticsPolicy.PlagueSweepActionGuid, ExoticsPolicy.PlagueWhirlActionGuid, ExoticsPolicy.PlagueStrikeActionGuid },
                    "plagueWhip.Specials");
                // T-074: a clone with a bad slot must never enter DynamicAssetDB.
                SelectionMapWriter.Validate(customSelection.SelectionData, "plagueWhip.actions");
                using var publication = new ArmamentPublication(Write);
                publication.Publish(f, customSelection, selectionGuid);

                var whipColliderRef = EnsurePlagueWhipColliderData(f, templateArm.WeaponCollider, publication);

                var weaponsList = new Il2CppSystem.Collections.Generic.List<AssetRefWeaponStaticData>();
                weaponsList.Add(new AssetRefWeaponStaticData { Id = whipGuid });

                var serialized = AllocateSerializedArmament(armGuid, selectionGuid, whipColliderRef, weaponsList);
                long seedId = ExoticsPolicy.PlagueWhipRuntimeSelectionSeedId;
                var whipArmament = new RuntimeArmament(f, serialized, templateArm.Parent, ref seedId);

                var ctx = f.Cast<IAssetResolutionContext>();
                int normalCount = whipArmament.GetCombo(ctx, ArmamentActionType.NormalCombos)?.Length ?? 0;
                int specialCount = whipArmament.GetCombo(ctx, ArmamentActionType.Specials)?.Length ?? 0;
                if (normalCount == 0 || specialCount == 0)
                    throw new InvalidOperationException("plagueWhip combos empty normal=" + normalCount + " specials=" + specialCount);

                publication.BeforeRow(storage.m_storageRuntimeArmament, armGuid.Value, whipArmament);
                if (storage.Add(whipArmament).Get(f)?.Pointer != whipArmament.Pointer)
                    throw new InvalidOperationException("whip armament readback failed");
                AppendRuntimeArmament(f, armamentSystem, whipArmament, whipGuid, publication);
                publication.Commit();

                var whipStatic = Asset<WeaponStaticData>(f, ExoticsPolicy.PlagueWhipItemGuid);
                if (whipStatic != null && whipColliderRef.Id.Value != 0)
                    whipStatic.WeaponCollider = whipColliderRef;

                Write("module-A plagueWhip ARMAMENT READY item=" + ExoticsPolicy.PlagueWhipItemGuid +
                      " arm=" + HexId(armGuid.Value) + " collider=" + HexId(whipColliderRef.Id.Value) +
                      " normal=" + normalCount + " specials=" + specialCount);
                return true;
            }
            catch (Exception e)
            {
                ReportError("plagueWhip-armament", e);
                return false;
            }
        }

        // ---- Module B: 4 Dynamic Offhand Pipes cloned from TomeOfHealing ----------------------

        // Prevent Weapon.InitializeStaticRunes from binding unreleased placeholder runes (e.g. eagleEye) to pipe_calabash_vitality.
        private static void StripHealAuraPlaceholderRunes(Frame f, InstanceDataStorageSystem storage)
        {
            static bool HasCollidingAction(long runeGuid, Il2CppStructArray<AssetRefActionData> actions)
            {
                if (actions == null || actions.Length == 0) return false;
                var ids = new long[actions.Length];
                for (int i = 0; i < ids.Length; ++i) ids[i] = actions[i].Id.Value;
                return ExoticsPolicy.ShouldStripPlaceholderHealAuraAction(runeGuid, ids);
            }

            int cleared = 0;
            var empty = new Il2CppStructArray<AssetRefActionData>(0);
            foreach (long runeGuid in ExoticsPolicy.HealAuraPlaceholderRuneGuids)
            {
                var heroRune = Asset<HeroRuneData>(f, runeGuid);
                if (heroRune != null && HasCollidingAction(runeGuid, heroRune.Actions))
                {
                    heroRune.Actions = empty;
                    ++cleared;
                }
                if (storage != null && storage.m_storageRuneData?.m_lookup?.ContainsKey(runeGuid) == true)
                {
                    var runtimeRune = storage.Resolve(new RuneDataId { InternalId = runeGuid }).Get(f);
                    if (runtimeRune != null && HasCollidingAction(runeGuid, runtimeRune.Actions))
                    {
                        runtimeRune.Actions = empty;
                        ++cleared;
                    }
                }
            }
            if (cleared > 0)
                Write("module-B healAura placeholder rune collision guard cleared=" + cleared +
                      " (stage=" + (storage == null ? "prefix" : "storage") + ")");
        }

        private static RegisteredPipe RegisterCustomPipe(Frame f, InstanceDataStorageSystem storage, CustomPipeSpec spec)
        {
            var itemGuid = MakeGuid(spec.ItemGuid);
            var itemDataGuid = MakeGuid(spec.ItemDataGuid);
            var armGuid = MakeGuid(spec.ArmamentGuid);
            var selectionGuid = MakeGuid(spec.CustomActionSelectionGuid);

            if (f.DynamicAssetDB.FindAsset(itemGuid) != null || f.DynamicAssetDB.FindAsset(selectionGuid) != null)
                throw new InvalidOperationException("pipe dynamic asset GUID collision " + HexId(spec.ItemGuid));
            if (storage.m_storageWeaponData.m_lookup.ContainsKey(itemGuid.Value) ||
                storage.m_storageEquipmentData.m_lookup.ContainsKey(itemGuid.Value) ||
                storage.m_storageItemData.m_lookup.ContainsKey(itemDataGuid.Value) ||
                storage.m_storageCommodityData.m_lookup.ContainsKey(itemGuid.Value) ||
                storage.m_storageItemAttachments.m_lookup.ContainsKey(itemGuid.Value) ||
                storage.m_storageRuntimeArmament.m_lookup.ContainsKey(armGuid.Value))
                throw new InvalidOperationException("pipe storage GUID collision " + spec.Key);

            var templateGuid = MakeGuid(ExoticsPolicy.TomeOfHealingItemGuid);
            var origAttachments = storage.Resolve(new ItemAttachmentsId { InternalId = templateGuid.Value }).Get(f);
            if (origAttachments == null || origAttachments.Guid.Value != templateGuid.Value ||
                origAttachments.WeaponData.IsDefault || origAttachments.EquipmentData.IsDefault ||
                origAttachments.ItemData.IsDefault || origAttachments.CommodityData.IsDefault)
                throw new InvalidOperationException("template tomeOfHealing attachments mismatch");

            var origEquip = origAttachments.EquipmentData.Get(f);
            var origCommodity = origAttachments.CommodityData.Get(f);
            if (origEquip == null || origCommodity == null)
                throw new InvalidOperationException("template tomeOfHealing storage data missing");

            var armamentSystem = f.ArmamentSystem ?? throw new InvalidOperationException("ArmamentSystem missing");
            var existingArmaments = armamentSystem.Armaments ?? throw new InvalidOperationException("ArmamentSystem.Armaments missing");
            var origArmament = FindRuntimeArmament(existingArmaments, ExoticsPolicy.TomeOfHealingArmamentGuid)
                ?? throw new InvalidOperationException("template tomeOfHealing RuntimeArmament missing");

            var templateWeapon = Asset<WeaponStaticData>(f, ExoticsPolicy.TomeOfHealingItemGuid)
                ?? throw new InvalidOperationException("template tomeOfHealing WeaponStaticData missing");
            var cloned = CloneAsset(f, templateWeapon, "NRFW/Exotics/Pipes/" + spec.Key + "/Item");

            cloned.Class = (WeaponClass)ExoticsPolicy.WeaponClassPipe;
            var itemType = cloned.ItemType;
            itemType.WeaponType = (WeaponType)ExoticsPolicy.WeaponTypePipe;
            cloned.ItemType = itemType;
            cloned.HandType = (HandType)ExoticsPolicy.HandTypeOffHandWeapon;
            cloned.BaseAttributes = (AttributeMask)spec.BaseAttributes;
            cloned.DropLevel = spec.DropLevel;
            cloned.BaseItemValue = spec.BaseItemValue;
            cloned.ThomasApproved = true;
            cloned.CanBeDropped = false;
            cloned.CanBeSold = true;
            cloned.CanBeDestroyed = true;
            cloned.AllowOffhandSpecials = true;
            cloned.CraftingIngredients = new Il2CppReferenceArray<ItemReagentData>(0);
            cloned.RequiredLearnedRecipe = default;

            // T-074: build and validate the cloned selection before anything is added to DynamicAssetDB, so a selection that
            // cannot be written leaves no half-registered pipe behind.
            var baseSelection = Asset<ArmamentActionSelectionData>(f, ExoticsPolicy.TomeOfHealingActionsGuid)
                ?? throw new InvalidOperationException("tomeOfHealing.actions missing");
            var customSelection = CloneAsset(f, baseSelection, "NRFW/Exotics/Pipes/" + spec.Key + "/Actions");
            SetSelectionEntry(f, customSelection.SelectionData, ArmamentActionType.Specials, spec.SpecialActionGuids, spec.Key + ".Specials");
            SetSelectionEntry(f, customSelection.SelectionData, ArmamentActionType.Parries, new[] { spec.ParryActionGuid }, spec.Key + ".Parries");
            SelectionMapWriter.Validate(customSelection.SelectionData, spec.Key + ".actions");

            using var publication = new ArmamentPublication(Write);
            publication.Publish(f, cloned, itemGuid);
            publication.Publish(f, customSelection, selectionGuid);

            var weaponsList = new Il2CppSystem.Collections.Generic.List<AssetRefWeaponStaticData>();
            weaponsList.Add(new AssetRefWeaponStaticData { Id = itemGuid });
            var serialized = AllocateSerializedArmament(armGuid, selectionGuid, origArmament.WeaponCollider, weaponsList);
            long seedId = spec.SelectionSeedId;
            var pipeArmament = new RuntimeArmament(f, serialized, origArmament.Parent, ref seedId);
            int specialsCount = pipeArmament.GetCombo(f.Cast<IAssetResolutionContext>(), ArmamentActionType.Specials)?.Length ?? 0;
            if (specialsCount == 0) throw new InvalidOperationException("pipe RuntimeArmament Specials resolved empty");

            var oldItem = new AssetRefHeroItemData { Id = itemGuid };
            var weaponData = new WeaponData { Guid = itemGuid, Class = (WeaponClass)ExoticsPolicy.WeaponClassPipe };
            var equipData = new EquipmentData { Guid = itemGuid, EquipType = origEquip.EquipType };
            var itemData = new ItemData { Guid = itemDataGuid, OldItemData = oldItem };
            var commodity = CloneCommodityData(itemGuid, origCommodity, spec.BaseItemValue);
            var attachments = new ItemAttachments { Guid = itemGuid, OldItemId = oldItem };

            publication.BeforeRow(storage.m_storageWeaponData, itemGuid.Value, weaponData);
            attachments.WeaponData = storage.Add(weaponData);
            publication.BeforeRow(storage.m_storageEquipmentData, itemGuid.Value, equipData);
            attachments.EquipmentData = storage.Add(equipData);
            publication.BeforeRow(storage.m_storageItemData, itemDataGuid.Value, itemData);
            attachments.ItemData = storage.Add(itemData);
            publication.BeforeRow(storage.m_storageCommodityData, itemGuid.Value, commodity);
            attachments.CommodityData = storage.Add(commodity);
            publication.BeforeRow(storage.m_storageItemAttachments, itemGuid.Value, attachments);
            var attached = storage.Add(attachments).Get(f);
            if (attached?.Pointer != attachments.Pointer ||
                storage.Resolve(new ItemAttachmentsId { InternalId = itemGuid.Value }).Get(f)?.Pointer != attachments.Pointer)
                throw new InvalidOperationException("pipe ItemAttachments Add readback failed");

            publication.BeforeRow(storage.m_storageRuntimeArmament, armGuid.Value, pipeArmament);
            if (storage.Add(pipeArmament).Get(f)?.Pointer != pipeArmament.Pointer)
                throw new InvalidOperationException("pipe RuntimeArmament storage readback failed");
            AppendRuntimeArmament(f, armamentSystem, pipeArmament, itemGuid, publication);
            publication.Commit();

            Write("module-B pipe " + spec.Key + " SIM READY I=" + HexId(spec.ItemGuid) +
                  " arm=" + HexId(spec.ArmamentGuid) + " specials=" + specialsCount + " prefab=" + spec.PrefabKey);
            return new RegisteredPipe
            {
                Spec = spec,
                Item = cloned,
                Armament = pipeArmament,
                CustomActionSelection = customSelection,
            };
        }

        // ---- Module C1: Snap Trap (3807259670742831701) ---------------------------------------

        private static void PatchSnapTrapPrefix(Frame f)
        {
            var trap = Asset<HeroItemData>(f, ExoticsPolicy.SnapTrapItemGuid);
            if (trap == null) { Write("WARN missing snapTrap HeroItemData"); return; }

            trap.ThomasApproved = true;
            trap.CanBeDropped = true;
            trap.CanBeSold = true;

            var blueprint = Asset<HeroItemData>(f, ExoticsPolicy.SnapTrapBlueprintGuid);
            if (blueprint != null)
            {
                blueprint.ThomasApproved = true;
                blueprint.CanBeDropped = true;
                blueprint.CanBeSold = true;
            }

            bool animCopied = RepairEmptyActionAnimations(f, ExoticsPolicy.TrapSnapActionGuid,
                ExoticsPolicy.PlaceTrapDonorActionGuid, ExoticsPolicy.ActionArchetypeNone, "trapSnapActionData");
            Write("module-C1 snapTrap patched CanBeDropped=true animCopied=" + animCopied + " blueprint=" + (blueprint != null));
        }

        // ---- Module C2: 3 PlaceHolder Prototype Spells ----------------------------------------

        private static void PatchPrototypeSpellsPrefix(Frame f)
        {
            int ok = 0, costFixed = 0, chargeFixed = 0;
            foreach (var spec in ExoticsPolicy.PrototypeSpells)
            {
                var rune = Asset<HeroRuneData>(f, spec.RuneItemGuid);
                if (rune == null) { Write("WARN missing prototype spell HeroRuneData: " + spec.Key); continue; }

                rune.ThomasApproved = true;
                rune.CanBeDropped = true;
                rune.CanBeSold = true;

                var action = Asset<ActionData>(f, spec.ActionGuid);
                if (action == null) { Write("WARN missing prototype spell ActionData: " + spec.Key); continue; }

                action.ActionType = (ActionType)spec.TargetActionType;
                action.ActionArchetype = (ActionArchetype)spec.TargetActionArchetype;

                if (spec.IsChargedNovaStyle)
                {
                    var charged = action.TryCast<ChargedMagicActionData>();
                    if (charged != null)
                    {
                        charged.ChargeTime = new FP { RawValue = ExoticsPolicy.SecondsToFpRaw(spec.TargetChargeTimeSeconds) };
                        charged.ChargeLevels = spec.TargetChargeLevels;
                        ++chargeFixed;
                    }
                    else
                    {
                        Write("WARN prototype spell " + spec.Key + " ActionData is not ChargedMagicActionData");
                    }
                }

                if (PatchActionFocusCost(action, spec.TargetFocusCost, spec.Key))
                    ++costFixed;

                ++ok;
            }
            Write("module-C2 prototype spells patched=" + ok + "/" + ExoticsPolicy.PrototypeSpells.Length +
                  " chargeFixed=" + chargeFixed + " focusCostFixed=" + costFixed);
        }

        // Moves shipped AdditionalCost entry into Cost with Resource=Focus and clears AdditionalCost to avoid double-charging.
        private static bool PatchActionFocusCost(ActionData action, int focusAmount, string label)
        {
            if (action == null) return false;
            var currentCost = action.Cost;
            if (currentCost?.Costs != null && currentCost.Costs.Length > 0)
            {
                Write("focus-cost " + label + " already has Cost.Costs=" + currentCost.Costs.Length + " (kept)");
                return false;
            }

            var source = action.AdditionalCost;
            var helpers = source?.Costs;
            if (helpers == null || helpers.Length == 0 || helpers[0]?.Entries == null || helpers[0].Entries.Count == 0)
            {
                Write("WARN focus-cost " + label + " AdditionalCost empty; cannot migrate");
                return false;
            }

            var helper = helpers[0];
            helper.Resource = Il2Cpp.ResourceType.Focus;
            var entry = helper.Entries[0];
            entry.Mode = CostMode.Flat;
            entry.Amount = new FP { RawValue = ExoticsPolicy.FocusAmountToFpRaw(focusAmount) };
            helper.Entries[0] = entry;
            action.Cost = source;
            action.AdditionalCost = new MultiHeroActionCostHelper { Costs = new Il2CppReferenceArray<HeroActionCostHelper>(0) };
            Write("focus-cost " + label + " migrated AdditionalCost -> Cost Focus=" + focusAmount);
            return true;
        }

        // ---- Shared Simulation Helpers --------------------------------------------------------

        private static bool RepairEmptyActionAnimations(Frame f, long targetActionGuid, long donorActionGuid, int targetArchetype, string label)
        {
            var target = Asset<ActionData>(f, targetActionGuid);
            if (target == null) { Write("WARN missing target ActionData: " + label + " " + targetActionGuid); return false; }

            if (targetArchetype != ExoticsPolicy.ActionArchetypeNone && (int)target.ActionArchetype == ExoticsPolicy.ActionArchetypeNone)
                target.ActionArchetype = (ActionArchetype)targetArchetype;

            if (target.Animations != null && target.Animations.Count > 0)
            {
                Write("anim-repair " + label + " already has Animations=" + target.Animations.Count);
                return true;
            }

            var donor = Asset<ActionData>(f, donorActionGuid);
            if (donor == null || donor.Animations == null || donor.Animations.Count == 0)
            {
                Write("WARN anim-repair " + label + " donor missing/empty: " + donorActionGuid);
                return false;
            }

            bool copiedSegments = false;
            int targetSegs = target.Segments?.Count ?? 0;
            int donorSegs = donor.Segments?.Count ?? 0;
            if (ExoticsPolicy.ShouldCopyDonorList(targetSegs, donorSegs))
            {
                target.Segments = donor.Segments;
                copiedSegments = true;
            }

            bool copiedActors = false;
            int targetActors = target.Actors?.Count ?? 0;
            int donorActors = donor.Actors?.Count ?? 0;
            if (ExoticsPolicy.ShouldCopyDonorList(targetActors, donorActors))
            {
                target.Actors = donor.Actors;
                copiedActors = true;
            }

            target.Animations = donor.Animations;
            Write("anim-repair " + label + " copied Animations(" + donor.Animations.Count + ") from donor=" + donorActionGuid +
                  " segments=" + (copiedSegments ? "copied(" + donorSegs + ")" : "preserved(" + targetSegs + ")") +
                  " actors=" + (copiedActors ? "copied(" + donorActors + ")" : "preserved(" + targetActors + ")"));
            return true;
        }

        // T-074: every selection slot write goes through SelectionMapWriter (manual native set_Item + read-back). The generated
        // EnumMap indexer setter must never be used for this map: it stores the boxed object's class pointer in the slot.
        private static void SetSelectionEntry(Frame f, ArmamentActionSelectionSetNew map, ArmamentActionType actionType, long[] actionGuids, string label)
        {
            if (map == null || actionGuids == null || actionGuids.Length == 0) return;
            var actions = BuildSelectionActions(f, map, actionGuids, label);
            SelectionMapWriter.Set(map, actionType, actions, label, actionGuids.Length);
        }

        private static Il2CppReferenceArray<ActionAndOverride> BuildSelectionActions(Frame f, ArmamentActionSelectionSetNew map, long[] actionGuids, string label)
        {
            var refs = new Il2CppStructArray<AssetRefActionData>(actionGuids.Length);
            for (int i = 0; i < actionGuids.Length; ++i)
            {
                if (Asset<ActionData>(f, actionGuids[i]) == null)
                    throw new InvalidOperationException("missing ActionData " + actionGuids[i] + " for " + label);
                refs[i] = new AssetRefActionData { Id = MakeGuid(actionGuids[i]) };
            }
            return SelectionMapWriter.NewActions(map, refs, actionGuids.Length, label);
        }

        // Patches a SHIPPED ArmamentActionSelectionData in place. The game's own BuildArmaments reads this asset, so a bad
        // slot here kills world load for every item (#118). Snapshot per native map; restore only attempted keys.
        private static bool ApplyShippedSelectionPatch(Frame f, string label, long assetGuid, long itemGuid,
            (ArmamentActionType Key, long[] Actions)[] plan)
        {
            var map = Asset<ArmamentActionSelectionData>(f, assetGuid)?.SelectionData;
            if (map == null)
            {
                SelectionBlockedItems.Add(itemGuid);
                Write("ERROR[selection-guard] " + label + " asset=" + assetGuid + " SelectionData missing; item left unpatched");
                return false;
            }

            if (!ShippedSelectionPatches.TryGetValue(assetGuid, out var state) || !SelectionSlotPolicy.SameMap(state.Map.Pointer, map.Pointer))
                ShippedSelectionPatches[assetGuid] = state = new ShippedSelectionPatch { Map = map };
            if (state.Disabled) { SelectionBlockedItems.Add(itemGuid); return false; }
            var attempted = new List<int>();
            string failingKey = "-";
            try
            {
                state.Vanilla ??= SelectionMapWriter.Snapshot(map, label);
                int wrote = 0;
                foreach (var (key, guids) in plan)
                {
                    failingKey = key.ToString();
                    if (!state.Written.TryGetValue((int)key, out var actions))
                        actions = BuildSelectionActions(f, map, guids, label + "." + key);
                    // Idempotent across sessions: the slot may already hold the array written earlier in this process.
                    if (map.ContainsKey(key) && SelectionMapWriter.ReadActionsPointer(map, key) == actions.Pointer)
                    {
                        state.Written[(int)key] = actions;
                        continue;
                    }
                    attempted.Add((int)key);
                    SelectionMapWriter.Set(map, key, actions, label + "." + key, guids.Length);
                    state.Written[(int)key] = actions;
                    ++wrote;
                }
                failingKey = "validate";
                int present = SelectionMapWriter.Validate(map, label + ".actions");
                SelectionBlockedItems.Remove(itemGuid);
                Write("selection-guard " + label + " OK asset=" + assetGuid + " keys=" + present + " wrote=" + wrote +
                      (wrote == 0 ? " (already patched in this process)" : "") + " " + SelectionMapWriter.Describe());
                return true;
            }
            catch (Exception e)
            {
                state.Disabled = true;
                SelectionBlockedItems.Add(itemGuid);
                bool restored = state.Vanilla == null || SelectionMapWriter.Restore(map, state.Vanilla, attempted, label, Write);
                Write("ERROR[selection-guard] " + label + " asset=" + assetGuid + " key=" + failingKey + " " +
                      e.GetType().Name + ": " + e.Message + " -> " +
                      (state.Vanilla == null ? "nothing written" : restored ? "vanilla slots restored" : "RESTORE INCOMPLETE") +
                      "; " + label + " disabled for this map");
                return false;
            }
        }

        // Null when the game's own content init produced what the postfix builds on.
        private static string ContentInitProblem(Frame f, InstanceDataStorageSystem storage)
        {
            try
            {
                var armaments = f.ArmamentSystem?.Armaments;
                if (armaments == null || armaments.Length == 0) return "ArmamentSystem.Armaments empty";
                var attachments = storage.m_storageItemAttachments?.m_lookup;
                if (attachments == null || !attachments.ContainsKey(ExoticsPolicy.TomeOfHealingItemGuid))
                    return "ItemAttachments table has no template row";
                return null;
            }
            catch (Exception e)
            {
                return e.GetType().Name + ": " + e.Message;
            }
        }

        private static RuntimeArmament FindRuntimeArmament(Il2CppReferenceArray<RuntimeArmament> armaments, long armamentGuid)
        {
            for (int i = 0; i < armaments.Length; ++i)
            {
                var c = armaments[i];
                if (c != null && c.Id.Value == armamentGuid && c.Parent != null)
                    return c;
            }
            return null;
        }

        private static SerializedArmament AllocateSerializedArmament(
            AssetGuid armGuid,
            AssetGuid selectionGuid,
            AssetRefWeaponColliderData weaponCollider,
            Il2CppSystem.Collections.Generic.List<AssetRefWeaponStaticData> weapons)
        {
            var ptr = IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<SerializedArmament>.NativeClassPtr);
            if (ptr == IntPtr.Zero)
                throw new InvalidOperationException("SerializedArmament allocation failed");
            return new SerializedArmament(ptr)
            {
                Data = new AssetRefArmamentData { Id = armGuid },
                Filter = default,
                ActionSelection = new AssetRefArmamentActionSelectionData { Id = selectionGuid },
                WeaponCollider = weaponCollider,
                Weapons = weapons,
                ViewAssets = new Il2CppSystem.Collections.Generic.List<SerializedArmament.ViewAssetData>(),
            };
        }

        private static void AppendRuntimeArmament(Frame f, ArmamentSystem armamentSystem, RuntimeArmament armament, AssetGuid weaponGuid, ArmamentPublication publication)
        {
            var existing = armamentSystem.Armaments;
            var grown = new Il2CppReferenceArray<RuntimeArmament>(existing.Length + 1);
            for (int i = 0; i < existing.Length; ++i) grown[i] = existing[i];
            grown[existing.Length] = armament;
            bool rebuild = armamentSystem.m_weaponToArmamentRef?.Count > 0;
            publication.Undo(() =>
            {
                if (armamentSystem.Armaments?.Pointer != grown.Pointer) return;
                armamentSystem.Armaments = existing;
                if (rebuild) armamentSystem.RebuildWeaponToArmamentLookup(f);
            });
            armamentSystem.Armaments = grown;

            if (armamentSystem.m_weaponToArmamentRef?.Count > 0)
            {
                armamentSystem.RebuildWeaponToArmamentLookup(f);
                if (!armamentSystem.TryGetArmamentRef(new AssetRefWeaponStaticData { Id = weaponGuid }, out var mappedRef) ||
                    mappedRef.IsDefault || mappedRef.Get(f)?.Pointer != armament.Pointer)
                    throw new InvalidOperationException("TryGetArmamentRef readback failed for " + HexId(weaponGuid.Value));
            }
        }

        private static T CloneAsset<T>(Frame f, T original, string path) where T : AssetObject
        {
            if (original == null) throw new InvalidOperationException("template missing: " + typeof(T).Name);
            var serializer = f.Context.AssetSerializer;
            var copies = IAssetSerializerExtensions.AssetsFromByteArray(serializer, IAssetSerializerExtensions.AssetToByteArray(serializer, original));
            var copy = copies?.Length == 1 ? copies[0]?.TryCast<T>() : null;
            if (copy == null || copy.Pointer == original.Pointer)
                throw new InvalidOperationException("deep clone failed: " + typeof(T).Name);
            copy.Path = path;
            copy.Guid = default;
            return copy;
        }

        private static int _itemCompIdx = -1;
        private static int _transform3DCompIdx = -1;

        private static unsafe T* TryGetCompPtr<T>(Frame f, EntityRef entity, ref int cachedIdx, string name) where T : unmanaged
        {
            if (f == null || !entity.IsValid) return null;
            int idx = cachedIdx;
            if (idx <= 0)
            {
                idx = ComponentTypeId.GetComponentIndex(name);
                if (idx <= 0) return null;
                cachedIdx = idx;
            }
            if (!f.Has(entity, idx)) return null;
            return (T*)f.GetPointer(entity, idx);
        }

        private static CommodityData CloneCommodityData(AssetGuid guid, CommodityData source, int baseItemValue) => new()
        {
            Guid = guid,
            MaxItemsInStack = source.MaxItemsInStack,
            SalePrice = source.SalePrice,
            ItemValue = baseItemValue > 0 ? baseItemValue : source.ItemValue,
            CanBeSold = true,
            CanBeDestroyed = true,
            FilterType = source.FilterType,
        };
    }
}
