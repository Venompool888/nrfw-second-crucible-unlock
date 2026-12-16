#nullable enable
using System;
using System.Collections.Generic;
using System.Threading;
using Il2Cpp;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppPhoton.Deterministic;
using Il2CppQuantum;
using Nrfw;

namespace NRFWJadeStaff
{
    internal static class JadeStaffRegistry
    {
        internal const string WeaponDisplayNameZh = "捷德翡翠长棍";
        internal const string WeaponDisplayNameEn = "Jade's Bo Staff";
        internal const string WeaponDescriptionZh = "伊甸尼亚近卫捷德的金色唯一伸缩翡翠战棍。连按轻击使出多段棍影跃击，长按举棍蓄力，松手或蓄满时下劈。伸手招架成功后自动出棍反击。还可施展暗影飞踢冲刺、低扫翻滚、疾棍垫步与重砸下落。内置翡翠回旋刃（按住双发）、翡翠棍花与伊甸震地三枚不可拆专属符文。";
        internal const string WeaponDescriptionEn = "Edenian guard Jade's Golden Unique retractable emerald bo staff. Chain light attacks or hold to raise the staff. Release to strike overhead, or keep holding to strike at full charge. A successful parry triggers a counterthrust. Also grants Shadow Kick dash, low sweep roll, quickstep strike and plunging slam. Includes three fixed runes, Razor-Rang (hold for double throw), Emerald Spinning Bo, and Edenian Staff Slam.";

        internal const string RuneDisplayNameZh = "翡翠回旋刃";
        internal const string RuneDisplayNameEn = "Razor-Rang";
        internal const string RuneDescriptionZh = JadeStaffPolicy.RazorRangDescriptionZh;
        internal const string RuneDescriptionEn = JadeStaffPolicy.RazorRangDescriptionEn;

        internal sealed class RegistrySession
        {
            internal IntPtr Storage;
            internal IntPtr Manager;
            internal long WeaponTemplateGuid;
            internal long ArmamentTemplateGuid;
            internal long ActionTemplateGuid;
            internal long ParryTemplateGuid;
            internal long RuneTemplateGuid;
            internal long ProjectileTemplateGuid;
            internal WeaponStaticData? WeaponItem;
            internal RuntimeArmament? Armament;
            internal HeroRuneData? RuneItem;
            internal readonly Dictionary<long, ProjectileData> Projectiles = new();
            internal WeaponColliderData? StaffColliderData;
            internal readonly Dictionary<long, ActionData> Actions = new();
            internal readonly Dictionary<long, JadeActionTimingSpec> Specs = new();
            internal readonly Dictionary<long, HeroRuneData> Runes = new();
            internal readonly Dictionary<long, JadeLiveRuntime.MovementBaseline> BaselineMovements = new();
            internal readonly Dictionary<long, JadeLiveRuntime.ColliderBaseline[]> BaselineColliders = new();
            internal readonly Dictionary<long, double> LastAppliedRootDeltaZ = new();
            internal JadeActionTimingSpec B2Spec = JadeStaffPolicy.DefaultB2Spec;
            internal JadeActionTimingSpec B2124Spec = JadeStaffPolicy.DefaultB2124Spec;
            internal JadeActionTimingSpec? B2124KicksSpec;
            internal JadeActionTimingSpec RazorRang1Spec = JadeStaffPolicy.DefaultRazorRang1Spec;
            internal JadeActionTimingSpec RazorRang2Spec = JadeStaffPolicy.DefaultRazorRang2Spec;
            internal volatile bool ProjectileSimReady;
            internal volatile bool WeaponViewReady;
            internal bool ReadLogged;
            internal bool StockWritten;
            internal bool ShelfChecked;
            internal bool GrantChecked;
            internal bool CoopSkipLogged;
            internal int HeroFrames;
        }

        private static readonly HashSet<IntPtr> InitializedStorages = new();
        private static readonly Dictionary<long, HeroRuneData> EmptyRunes = new();
        private static volatile RegistrySession? _session;
        private static int _readWithoutSessionLogs;

        internal static bool IsRegistered => _session?.WeaponItem != null && _session.Armament != null;
        internal static IntPtr SessionStorage => _session?.Storage ?? IntPtr.Zero;
        internal static IntPtr SessionManager => _session?.Manager ?? IntPtr.Zero;
        internal static long WeaponTemplateGuid => _session?.WeaponTemplateGuid ?? JadeStaffPolicy.FallbackTemplateWeaponGuid;
        internal static long ArmamentTemplateGuid => _session?.ArmamentTemplateGuid ?? JadeStaffPolicy.FallbackTemplateArmamentGuid;
        internal static long ActionTemplateGuid => _session?.ActionTemplateGuid ?? JadeStaffPolicy.TemplateMeleeActionGuid;
        internal static long ParryTemplateGuid => _session?.ParryTemplateGuid ?? JadeStaffPolicy.TemplateParryActionGuid;
        internal static long RuneTemplateGuid => _session?.RuneTemplateGuid ?? JadeStaffPolicy.TemplateRuneItemGuid;
        internal static long ProjectileTemplateGuid => _session?.ProjectileTemplateGuid ?? JadeStaffPolicy.ThrowAxeProjectileTemplateGuid;
        internal static WeaponStaticData? RegisteredWeaponItem => _session?.WeaponItem;
        internal static HeroRuneData? RegisteredRuneItem => _session?.RuneItem;
        internal static IReadOnlyDictionary<long, HeroRuneData> RegisteredRunes => _session?.Runes ?? EmptyRunes;
        internal static IReadOnlyDictionary<long, ProjectileData>? RegisteredProjectiles => _session?.Projectiles;
        internal static int RegisteredActionCount => _session?.Actions.Count ?? 0;
        internal static bool ProjectileSimReady => _session?.ProjectileSimReady == true;
        internal static bool WeaponViewReady
        {
            get => _session?.WeaponViewReady == true;
            set
            {
                var s = _session;
                if (s != null) s.WeaponViewReady = value;
            }
        }

        internal static RegistrySession? SessionFor(Frame f)
        {
            var s = _session;
            return s != null && f?.InstanceDataStorage?.Pointer == s.Storage ? s : null;
        }

        internal static bool TryGetRegisteredAction(long actionGuid, out ActionData action)
        {
            var s = _session;
            if (s != null && s.Actions.TryGetValue(actionGuid, out var found) && found != null)
            {
                action = found;
                return true;
            }
            action = null!;
            return false;
        }


        // Snapshot contact bounds once per execution. Live edits are published between actions.
        internal static JadeStaffReach ReadStaffReach(JadeActionTimingSpec? spec, out JadeStaffBeats beats, out JadeChargeContact contact)
        {
            beats = JadeStaffBeats.From(spec);
            contact = default;
            var reach = JadeStaffReach.From(spec);
            if (reach.Action == 0 || !TryGetRegisteredAction(reach.Action, out var action))
                return reach;
            var colliders = action.TimelineData?.WeaponColliders;
            if (colliders == null) return reach;
            const float framesPerRaw = JadeStaffPolicy.TargetFramerate / (float)JadeStaffPolicy.RawFpOne;
            for (int i = 0; i < colliders.Count; i++)
            {
                var col = colliders[i];
                if (col == null) continue;
                int start = (int)MathF.Round(col.StartTime.RawValue * framesPerRaw);
                int end = (int)MathF.Round(col.EndTime.RawValue * framesPerRaw);
                beats.SetWindow(col.SubDamageId, start, end);
                if (JadeStaffPolicy.IsFootCollider(col.ColliderIdRef.Id.Value)) continue;
                reach = reach.Include(start, end);
                if (JadeChargeGrip.IsRelease(reach.Action)) contact.Include(start, end);
            }
            return reach;
        }

        internal static bool TryGetRegisteredSpec(long actionGuid, out JadeActionTimingSpec spec)
        {
            var s = _session;
            if (s != null && s.Specs.TryGetValue(actionGuid, out var found) && found != null)
            {
                spec = found;
                return true;
            }
            spec = null!;
            return false;
        }

        internal static bool TryGetRegisteredRune(long runeItemGuid, out HeroRuneData rune)
        {
            var s = _session;
            if (s != null && s.Runes.TryGetValue(runeItemGuid, out var found) && found != null)
            {
                rune = found;
                return true;
            }
            rune = null!;
            return false;
        }

        internal static void InstallHooks(HarmonyLib.Harmony harmony)
        {
            JadeStaffMod.PatchPostfix(harmony, typeof(SystemSetup), "CreateSystems",
                new[] { typeof(RuntimeConfig), typeof(SimulationConfig) },
                typeof(Il2CppReferenceArray<SystemBase>),
                typeof(JadeStaffRegistry), nameof(AfterCreateSystems));

            JadeStaffMod.PatchPostfix(harmony, typeof(InitializeContentSystem), "OnInit",
                new[] { typeof(Frame) }, typeof(void),
                typeof(JadeStaffRegistry), nameof(AfterContentInit));

            JadeStaffMod.PatchPrefix(harmony, typeof(PlayerSerialization), "LoadHeroFromPlayerSerializedData",
                new[] { typeof(Frame), typeof(EntityRef), typeof(CharacterContents) }, typeof(bool),
                typeof(JadeStaffRegistry), nameof(BeforeHeroLoad));
        }

        internal static void ResetSession()
        {
            FrameWriteGate.RetireStock(JadeStaffMod.Write);
            JadeLiveRuntime.ResetForWorldChange();
            _session = null;
            InitializedStorages.Clear();
            _readWithoutSessionLogs = 0;
        }

        private static void AfterCreateSystems(ref Il2CppReferenceArray<SystemBase> __result)
        {
            if (!JadeStaffMod.IsEnabled || __result == null) return;
            JadeStaffMod.MarkWorldSimSeen();
            ResetSession();
            JadeRazorRangSim.ResetRuntime();
        }

        private static void AfterContentInit(Frame __0)
        {
            try
            {
                if (!JadeStaffMod.IsEnabled || __0 == null) return;
                var storage = __0.InstanceDataStorage ?? throw new InvalidOperationException("InstanceDataStorage missing");
                var manager = __0.Context.ResourceManager ?? throw new InvalidOperationException("ResourceManager missing");
                if (!InitializedStorages.Add(storage.Pointer)) return;

                string? upstream = ContentInitProblem(__0, storage);
                if (upstream != null)
                {
                    JadeStaffMod.Write("content init FAILED upstream; skipping (" + upstream + ")");
                    return;
                }

                EnsureBoStaffBalanceFallback(__0);
                EnsureBoStaffRiposteFinishers(__0);

                var session = RegisterAll(__0, storage, manager);
                _session = session;
                JadeStaffMod.Write("content init READY weapon=0x" + JadeStaffPolicy.WeaponItemGuid.ToString("X16") +
                                   " arm=0x" + JadeStaffPolicy.ArmamentGuid.ToString("X16") +
                                   " actions=" + session.Actions.Count +
                                   " projReady=" + session.ProjectileSimReady +
                                   " offline=" + JadeStaffMod.IsOfflineFrame(__0));
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("content-init", e);
            }
        }

        private static string? ContentInitProblem(Frame f, InstanceDataStorageSystem storage)
        {
            try
            {
                var armaments = f.ArmamentSystem?.Armaments;
                if (armaments == null || armaments.Length == 0) return "ArmamentSystem.Armaments empty";
                var attachments = storage.m_storageItemAttachments?.m_lookup;
                if (attachments == null || !attachments.ContainsKey(JadeStaffPolicy.FallbackTemplateWeaponGuid))
                    return "ItemAttachments table missing fallback template";
                return null;
            }
            catch (Exception e)
            {
                return e.GetType().Name + ": " + e.Message;
            }
        }

        private static RegistrySession RegisterAll(Frame f, InstanceDataStorageSystem storage, IResourceManager manager)
        {
            var armamentSystem = f.ArmamentSystem ?? throw new InvalidOperationException("ArmamentSystem missing");
            var existingArmaments = armamentSystem.Armaments ?? throw new InvalidOperationException("Armaments array missing");

            ResolveWeaponTemplate(f, storage, existingArmaments,
                out long templateWeaponGuid, out long templateArmamentGuid,
                out WeaponStaticData templateWeapon, out RuntimeArmament templateArmament);

            int focusCost = JadeStaffMod.ConfiguredFocusCost;
            int secondFocusCost = JadeStaffPolicy.ComputeSecondThrowFocusCost(focusCost);
            float speedScale = JadeStaffMod.ConfiguredAttackSpeedScale;

            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipJadeB2, out var b2Clip);
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipJadeB2124, out var b2124Clip);
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipRazorRang1, out var r1Clip);
            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipRazorRang2, out var r2Clip);

            var b2Spec = JadeStaffPolicy.ResolveTimingFromClip(b2Clip, JadeStaffPolicy.DefaultB2Spec);
            var b2124Spec = JadeStaffPolicy.ResolveTimingFromClip(b2124Clip, JadeStaffPolicy.DefaultB2124Spec);
            var r1Spec = JadeStaffPolicy.ResolveTimingFromClip(r1Clip, JadeStaffPolicy.DefaultRazorRang1Spec) with { FocusCost = focusCost };
            var r2Spec = JadeStaffPolicy.ResolveTimingFromClip(r2Clip, JadeStaffPolicy.DefaultRazorRang2Spec) with { FocusCost = secondFocusCost };

            var parryTemplate = ResolveParryTemplate(f, templateArmament, existingArmaments, out long parryTemplateGuid);

            var session = new RegistrySession
            {
                Storage = storage.Pointer,
                Manager = manager.Pointer,
                WeaponTemplateGuid = templateWeaponGuid,
                ArmamentTemplateGuid = templateArmamentGuid,
                ActionTemplateGuid = JadeStaffPolicy.TemplateMeleeActionGuid,
                ParryTemplateGuid = parryTemplateGuid,
                RuneTemplateGuid = JadeStaffPolicy.TemplateRuneItemGuid,
                ProjectileTemplateGuid = JadeStaffPolicy.ThrowAxeProjectileTemplateGuid,
                B2Spec = b2Spec,
                B2124Spec = b2124Spec,
                RazorRang1Spec = r1Spec,
                RazorRang2Spec = r2Spec,
            };

            // RR2 can begin during RR1's orbit. Each spawn owns its own data and
            // rollback scope, so a failed follow-up cannot take down the staff.
            // Dispose in reverse storage order if a later part of registration fails.
            using var first = new ArmamentPublication(JadeStaffMod.Write);
            using var second = new ArmamentPublication(JadeStaffMod.Write);
            using var publication = new ArmamentPublication(JadeStaffMod.Write);
            session.ProjectileSimReady = TryRegisterRazorRangProjectile(f, storage, first, session, JadeStaffPolicy.RazorRangProjectileGuid);
            bool secondReady = session.ProjectileSimReady &&
                TryRegisterRazorRangProjectile(f, storage, second, session, JadeStaffPolicy.RazorRangSecondProjectileGuid);

            // 2. Register normal attacks and both Razor-Rang throws.
            var actionTemplate = JadeStaffMod.ResolveAsset<ActionData>(f, JadeStaffPolicy.TemplateMeleeActionGuid)
                ?? throw new InvalidOperationException("template ActionData missing: " + JadeStaffPolicy.TemplateMeleeActionGuid);

            JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipJadeB1, out var b1Clip);
            bool hasB1 = JadeStaffPolicy.TryResolveB1(b1Clip, b2Clip, out var b1Spec);
            bool includeB1InCombo = hasB1 && JadeStaffMod.IncludeB1Opener;
            if (hasB1)
            {
                var b1 = BuildCustomAction(f, actionTemplate, b1Spec, b1Clip, isSpecial: false, attachProjectile: false, publication);
                JadeHeavyAndParryMoves.ApplyPacingAndFeel(b1, b1Spec.ActionGuid, b1Spec, speedScale);
                session.Actions[b1Spec.ActionGuid] = b1;
                session.Specs[b1Spec.ActionGuid] = b1Spec;
            }
            var b2Action = BuildCustomAction(f, actionTemplate, b2Spec, b2Clip, isSpecial: false, attachProjectile: false, publication);
            var b2124Action = BuildCustomAction(f, actionTemplate, b2124Spec, b2124Clip, isSpecial: false, attachProjectile: false, publication);
            JadeMotionClip? kicksClip = null;
            bool hasKicks = JadeStaffAssets.TryGetMotionClip(JadeStaffPolicy.ClipJadeB2124Kicks, out kicksClip) &&
                kicksClip?.StudioTiming?.ActionGuid == JadeStaffPolicy.ActionJadeB2124KicksGuid;
            if (hasKicks)
            {
                var kicksSpec = JadeStaffPolicy.ResolveTimingFromClip(kicksClip, JadeStaffPolicy.DefaultB2124KicksSpec);
                var kicksAction = BuildCustomAction(f, actionTemplate, kicksSpec, kicksClip, isSpecial: false, attachProjectile: false, publication);
                JadeHeavyAndParryMoves.ApplyPacingAndFeel(kicksAction, JadeStaffPolicy.ActionJadeB2124KicksGuid, kicksSpec, speedScale);
                session.Actions[JadeStaffPolicy.ActionJadeB2124KicksGuid] = kicksAction;
                session.Specs[JadeStaffPolicy.ActionJadeB2124KicksGuid] = kicksSpec;
                session.B2124KicksSpec = kicksSpec;
            }
            var r1Action = BuildCustomAction(f, actionTemplate, r1Spec, r1Clip, isSpecial: true, attachProjectile: session.ProjectileSimReady, publication);
            var r2Action = BuildCustomAction(f, actionTemplate, r2Spec, r2Clip, isSpecial: true, attachProjectile: secondReady, publication);

            JadeHeavyAndParryMoves.ApplyPacingAndFeel(b2Action, JadeStaffPolicy.ActionJadeB2Guid, b2Spec, speedScale);
            JadeHeavyAndParryMoves.ApplyPacingAndFeel(b2124Action, JadeStaffPolicy.ActionJadeB2124Guid, b2124Spec, speedScale);
            JadeHeavyAndParryMoves.ApplyPacingAndFeel(r1Action, JadeStaffPolicy.ActionRazorRang1Guid, r1Spec, speedScale);
            JadeHeavyAndParryMoves.ApplyPacingAndFeel(r2Action, JadeStaffPolicy.ActionRazorRang2Guid, r2Spec, speedScale);

            session.Actions[JadeStaffPolicy.ActionJadeB2Guid] = b2Action;
            session.Actions[JadeStaffPolicy.ActionJadeB2124Guid] = b2124Action;
            session.Actions[JadeStaffPolicy.ActionRazorRang1Guid] = r1Action;
            session.Actions[JadeStaffPolicy.ActionRazorRang2Guid] = r2Action;
            session.Specs[JadeStaffPolicy.ActionJadeB2Guid] = b2Spec;
            session.Specs[JadeStaffPolicy.ActionJadeB2124Guid] = b2124Spec;
            session.Specs[JadeStaffPolicy.ActionRazorRang1Guid] = r1Spec;
            session.Specs[JadeStaffPolicy.ActionRazorRang2Guid] = r2Spec;

            // 2b. Register all modular Phase B moves (mobility+plunge, charge D2+parry, bonus runes 2&3).
            JadeMobilityMoves.RegisterAll(f, actionTemplate, publication, speedScale, session.Actions, session.Specs);
            JadeHeavyAndParryMoves.RegisterAll(f, actionTemplate, parryTemplate, publication, speedScale, session.Actions, session.Specs);
            JadeBonusRunes.RegisterAll(f, storage, actionTemplate, publication, speedScale, session.Actions, session.Specs, session.Runes);

            // 3. Register custom Bo Staff WeaponColliderData (always allocates all 3 slots: RightBlade, Foot, ThrustTip).
            bool includeFeet = hasKicks || b2124Spec.Studio != null || session.Actions.ContainsKey(JadeStaffPolicy.ActionRunFlowerGuid);
            var colliderRef = EnsureStaffColliderData(f, templateArmament.WeaponCollider, publication, includeFeet, out var staffColliderData);
            session.StaffColliderData = staffColliderData;

            // 4. Clone ArmamentActionSelectionData and populate all 7 active combat slots.
            var selectionGuid = JadeStaffMod.MakeGuid(JadeStaffPolicy.ActionSelectionGuid);
            if (f.DynamicAssetDB.FindAsset(selectionGuid) != null)
                throw new InvalidOperationException("JadeStaff ActionSelection GUID collision");

            long baseSelectionGuid = templateArmament.ActionSelection.Id.Value != 0
                ? templateArmament.ActionSelection.Id.Value
                : JadeStaffPolicy.FallbackTemplateActionSelectionGuid;
            var baseSelection = JadeStaffMod.ResolveAsset<ArmamentActionSelectionData>(f, baseSelectionGuid)
                ?? JadeStaffMod.ResolveAsset<ArmamentActionSelectionData>(f, JadeStaffPolicy.FallbackTemplateActionSelectionGuid)
                ?? throw new InvalidOperationException("base ArmamentActionSelectionData missing");

            var customSelection = CloneAsset(f, baseSelection, "NRFW/JadeStaff/Actions");
            var map = customSelection.SelectionData ?? throw new InvalidOperationException("SelectionData missing");
            var normalActions = JadeStaffPolicy.NormalComboActions(includeB1InCombo, hasKicks);
            WriteSelectionSlot(map, ArmamentActionType.NormalCombos, normalActions, "jadeStaff.NormalCombos");
            WriteSelectionSlot(map, ArmamentActionType.Specials,
                new[]
                {
                    JadeStaffPolicy.ActionRazorRang1Guid,
                    JadeStaffPolicy.ActionRuneSpinningBoGuid,
                    JadeStaffPolicy.ActionRuneStaffSlamGuid,
                }, "jadeStaff.Specials");
            WriteSelectionSlot(map, ArmamentActionType.RunCombos,
                new[] { JadeStaffPolicy.ActionRunShadowKickGuid }, "jadeStaff.RunCombos");
            WriteSelectionSlot(map, ArmamentActionType.RollCombos,
                new[] { JadeStaffPolicy.ActionRollTripGuid }, "jadeStaff.RollCombos");
            WriteSelectionSlot(map, ArmamentActionType.QuickstepCombos,
                new[] { JadeStaffPolicy.ActionQuickstepStrikeGuid }, "jadeStaff.QuickstepCombos");
            WriteSelectionSlot(map, ArmamentActionType.PlungeAttacks,
                new[] { JadeStaffPolicy.ActionPlungeSlamGuid }, "jadeStaff.PlungeAttacks");
            if (session.Actions.ContainsKey(JadeStaffPolicy.ActionParryGuid))
            {
                WriteSelectionSlot(map, ArmamentActionType.Parries,
                    new[] { JadeStaffPolicy.ActionParryGuid }, "jadeStaff.Parries");
            }
            SelectionMapWriter.Validate(map, "jadeStaff.actions");
            publication.Publish(f, customSelection, selectionGuid);

            // 5. Clone & publish WeaponStaticData.
            var itemGuid = JadeStaffMod.MakeGuid(JadeStaffPolicy.WeaponItemGuid);
            var itemDataGuid = JadeStaffMod.MakeGuid(JadeStaffPolicy.WeaponItemDataGuid);
            var armGuid = JadeStaffMod.MakeGuid(JadeStaffPolicy.ArmamentGuid);

            if (f.DynamicAssetDB.FindAsset(itemGuid) != null ||
                storage.m_storageWeaponData.m_lookup.ContainsKey(itemGuid.Value) ||
                storage.m_storageItemAttachments.m_lookup.ContainsKey(itemGuid.Value) ||
                storage.m_storageRuntimeArmament.m_lookup.ContainsKey(armGuid.Value))
                throw new InvalidOperationException("JadeStaff GUID collision in storage");

            var origAttachments = storage.Resolve(new ItemAttachmentsId { InternalId = templateWeaponGuid }).Get(f)
                ?? throw new InvalidOperationException("template ItemAttachments missing");
            var origEquip = origAttachments.EquipmentData.Get(f)
                ?? throw new InvalidOperationException("template EquipmentData missing");
            var origCommodity = origAttachments.CommodityData.Get(f)
                ?? throw new InvalidOperationException("template CommodityData missing");

            var clonedWeapon = CloneAsset(f, templateWeapon, "NRFW/JadeStaff/WeaponItem");
            clonedWeapon.Class = (WeaponClass)JadeStaffPolicy.WeaponClassBoStaff;
            clonedWeapon.BackstabClass = (WeaponClass)JadeStaffPolicy.WeaponClassBoStaff;
            clonedWeapon.DefaultDamageVisualType = (DamageVisualType)JadeStaffPolicy.DamageVisualCrushLight;
            clonedWeapon.DamageSchool = (DamageSchool)JadeStaffPolicy.DamageSchoolPhysical;
            clonedWeapon.WeaponCollider = colliderRef;
            var itemType = clonedWeapon.ItemType;
            itemType.WeaponType = (WeaponType)JadeStaffPolicy.WeaponTypeBoStaff;
            clonedWeapon.ItemType = itemType;
            clonedWeapon.HandType = (HandType)JadeStaffPolicy.HandTypeTwoHandedMelee;
            clonedWeapon.BaseAttributes = (AttributeMask)JadeStaffPolicy.AttrStrengthDexterity;
            clonedWeapon.DropLevel = JadeStaffPolicy.MinDropLevel;
            clonedWeapon.BaseItemValue = JadeStaffPolicy.BaseItemValue;
            clonedWeapon.ThomasApproved = true;
            clonedWeapon.CanBeDropped = false;
            clonedWeapon.CanBeSold = true;
            clonedWeapon.CanBeDestroyed = true;
            clonedWeapon.CraftingIngredients = new Il2CppReferenceArray<ItemReagentData>(0);
            clonedWeapon.RequiredLearnedRecipe = default;
            clonedWeapon.ExtractedCompatibleSpecials = new Il2CppStructArray<AssetRefActionData>(0);
            EnsureWeaponBlockAndStats(f, clonedWeapon, templateWeapon, existingArmaments);
            JadeBonusRunes.ApplyGoldUniqueConfig(f, clonedWeapon);
            publication.Publish(f, clonedWeapon, itemGuid);

            // 6. Construct and verify RuntimeArmament BEFORE writing storage rows.
            var weaponsList = new Il2CppSystem.Collections.Generic.List<AssetRefWeaponStaticData>();
            weaponsList.Add(new AssetRefWeaponStaticData { Id = itemGuid });
            var serializedPtr = IL2CPP.il2cpp_object_new(Il2CppClassPointerStore<SerializedArmament>.NativeClassPtr);
            if (serializedPtr == IntPtr.Zero)
                throw new InvalidOperationException("SerializedArmament allocation failed");
            var serialized = new SerializedArmament(serializedPtr)
            {
                Data = new AssetRefArmamentData { Id = armGuid },
                Filter = default,
                ActionSelection = new AssetRefArmamentActionSelectionData { Id = selectionGuid },
                WeaponCollider = colliderRef,
                Weapons = weaponsList,
                ViewAssets = new Il2CppSystem.Collections.Generic.List<SerializedArmament.ViewAssetData>(),
            };

            long seedId = JadeStaffPolicy.SelectionSeedId;
            var armament = new RuntimeArmament(f, serialized, templateArmament.Parent, ref seedId);
            var ctx = f.Cast<IAssetResolutionContext>();
            int normalCount = armament.GetCombo(ctx, ArmamentActionType.NormalCombos)?.Length ?? 0;
            int specialCount = armament.GetCombo(ctx, ArmamentActionType.Specials)?.Length ?? 0;
            if (normalCount != normalActions.Length || specialCount != JadeStaffPolicy.StaticRuneSlotCount)
                throw new InvalidOperationException("RuntimeArmament combo verify failed normal=" + normalCount + " specials=" + specialCount);

            JadeStaffMod.Write(includeB1InCombo && hasKicks
                ? "normal combo=B1>B2>B2124_Spin>B2124_Kicks (stages=4)"
                : includeB1InCombo ? "normal combo=B1>B2>B2124 (stages=3)"
                : hasKicks ? "normal combo=B2>B2124_Spin>B2124_Kicks (stages=3, includeB1=false)"
                : "normal combo=B2>B2124 (stages=2, B1 omitted)");

            // 7. Register the 5 item storage records for the weapon.
            var oldItem = new AssetRefHeroItemData { Id = itemGuid };
            var weaponData = new WeaponData { Guid = itemGuid, Class = (WeaponClass)JadeStaffPolicy.WeaponClassBoStaff };
            var equipData = new EquipmentData { Guid = itemGuid, EquipType = origEquip.EquipType };
            var itemData = new ItemData { Guid = itemDataGuid, OldItemData = oldItem };
            var commodity = new CommodityData
            {
                Guid = itemGuid,
                MaxItemsInStack = origCommodity.MaxItemsInStack,
                SalePrice = origCommodity.SalePrice,
                ItemValue = JadeStaffPolicy.BaseItemValue,
                CanBeSold = true,
                CanBeDestroyed = true,
                FilterType = origCommodity.FilterType,
            };
            var attachments = new ItemAttachments { Guid = itemGuid, OldItemId = oldItem };

            publication.BeforeRow(storage.m_storageWeaponData, itemGuid.Value, weaponData);
            attachments.WeaponData = storage.Add(weaponData);
            publication.BeforeRow(storage.m_storageEquipmentData, itemGuid.Value, equipData);
            attachments.EquipmentData = storage.Add(equipData);
            publication.BeforeRow(storage.m_storageItemData, itemDataGuid.Value, itemData);
            attachments.ItemData = storage.Add(itemData);
            publication.BeforeRow(storage.m_storageCommodityData, itemGuid.Value, commodity);
            attachments.CommodityData = storage.Add(commodity);
            if (!origAttachments.UpgradesData.IsDefault)
                attachments.UpgradesData = origAttachments.UpgradesData;

            publication.BeforeRow(storage.m_storageItemAttachments, itemGuid.Value, attachments);
            if (storage.Add(attachments).Get(f)?.Pointer != attachments.Pointer)
                throw new InvalidOperationException("ItemAttachments readback failed");

            // 8. Register RuntimeArmament and append to ArmamentSystem.
            publication.BeforeRow(storage.m_storageRuntimeArmament, armGuid.Value, armament);
            if (storage.Add(armament).Get(f)?.Pointer != armament.Pointer)
                throw new InvalidOperationException("RuntimeArmament readback failed");

            var grown = new Il2CppReferenceArray<RuntimeArmament>(existingArmaments.Length + 1);
            for (int i = 0; i < existingArmaments.Length; ++i) grown[i] = existingArmaments[i];
            grown[existingArmaments.Length] = armament;
            bool rebuild = armamentSystem.m_weaponToArmamentRef?.Count > 0;
            publication.Undo(() =>
            {
                if (armamentSystem.Armaments?.Pointer != grown.Pointer) return;
                armamentSystem.Armaments = existingArmaments;
                if (rebuild) armamentSystem.RebuildWeaponToArmamentLookup(f);
            });
            armamentSystem.Armaments = grown;
            if (rebuild)
                armamentSystem.RebuildWeaponToArmamentLookup(f);

            // 9. Register companion HeroRuneData for Rune 1 (Slot 0 Razor-Rang; Slots 1-2 registered by JadeBonusRunes).
            var slot0Rune = TryRegisterCustomRune(f, storage, JadeStaffPolicy.AllRuneDescriptors[0], publication);
            session.RuneItem = slot0Rune;
            if (slot0Rune != null)
                session.Runes[JadeStaffPolicy.RazorRangRuneItemGuid] = slot0Rune;

            publication.Commit();
            second.Commit();
            first.Commit();
            session.WeaponItem = clonedWeapon;
            session.Armament = armament;
            JadeLiveRuntime.CaptureSessionBaselines(session);
            return session;
        }

        private static void ResolveWeaponTemplate(
            Frame f,
            InstanceDataStorageSystem storage,
            Il2CppReferenceArray<RuntimeArmament> armaments,
            out long weaponGuid,
            out long armamentGuid,
            out WeaponStaticData weaponData,
            out RuntimeArmament armament)
        {
            var attLookup = storage.m_storageItemAttachments?.m_lookup;
            // 3-pass curated template selection (mirroring WeaponsRegistry):
            // Pass 0: ThomasApproved && valid Block && 2H Halberd/Spear/BoStaff
            // Pass 1: ThomasApproved && 2H Halberd/Spear/BoStaff
            // Pass 2: Any 2H Halberd/Spear/BoStaff
            for (int pass = 0; pass < 3; ++pass)
            {
                for (int i = 0; i < armaments.Length; ++i)
                {
                    var cand = armaments[i];
                    if (cand == null || cand.Parent == null || cand.Weapons == null || cand.Weapons.Count == 0) continue;
                    for (int w = 0; w < cand.Weapons.Count; ++w)
                    {
                        long wid = cand.Weapons[w].Id.Value;
                        if (wid <= 0 || attLookup == null || !attLookup.ContainsKey(wid)) continue;
                        var ws = JadeStaffMod.ResolveAsset<WeaponStaticData>(f, wid);
                        if (ws == null || (int)ws.HandType != JadeStaffPolicy.HandTypeTwoHandedMelee) continue;
                        int cls = (int)ws.Class;
                        if (cls != JadeStaffPolicy.WeaponClassHalberd &&
                            cls != JadeStaffPolicy.WeaponClassSpear &&
                            cls != JadeStaffPolicy.WeaponClassBoStaff)
                            continue;
                        if (pass <= 1 && !ws.ThomasApproved) continue;
                        if (pass == 0 && ws.Block.Id.Value == 0) continue;

                        weaponGuid = wid;
                        armamentGuid = cand.Id.Value;
                        weaponData = ws;
                        armament = cand;
                        JadeStaffMod.Write("selected 2H template pass=" + pass + " weapon=" + wid +
                                           " path=" + (ws.Path ?? "(null)") + " class=" + cls +
                                           " approved=" + ws.ThomasApproved + " dropLv=" + ws.DropLevel +
                                           " block=" + ws.Block.Id.Value + " arm=" + armamentGuid);
                        return;
                    }
                }
            }

            // Fallback to verified shipped weapon template.
            weaponGuid = JadeStaffPolicy.FallbackTemplateWeaponGuid;
            armamentGuid = JadeStaffPolicy.FallbackTemplateArmamentGuid;
            weaponData = JadeStaffMod.ResolveAsset<WeaponStaticData>(f, weaponGuid)
                ?? throw new InvalidOperationException("fallback WeaponStaticData missing");
            armament = FindArmament(armaments, armamentGuid)
                ?? throw new InvalidOperationException("fallback RuntimeArmament missing");
            JadeStaffMod.Write("selected fallback template weapon=" + weaponGuid + " arm=" + armamentGuid);
        }

        private static void EnsureWeaponBlockAndStats(
            Frame f,
            WeaponStaticData weapon,
            WeaponStaticData templateWeapon,
            Il2CppReferenceArray<RuntimeArmament> armaments)
        {
            try
            {
                if (weapon.Block.Id.Value == 0 && armaments != null)
                {
                    for (int i = 0; i < armaments.Length; ++i)
                    {
                        var arm = armaments[i];
                        if (arm?.Weapons == null) continue;
                        for (int w = 0; w < arm.Weapons.Count; ++w)
                        {
                            long wid = arm.Weapons[w].Id.Value;
                            if (wid <= 0) continue;
                            var ws = JadeStaffMod.ResolveAsset<WeaponStaticData>(f, wid);
                            if (ws == null || !ws.ThomasApproved || (int)ws.HandType != JadeStaffPolicy.HandTypeTwoHandedMelee)
                                continue;
                            if (ws.Block.Id.Value != 0)
                            {
                                weapon.Block = ws.Block;
                                JadeStaffMod.Write("weapon Block backfilled from 2H template " + wid + " block=" + ws.Block.Id.Value);
                                break;
                            }
                        }
                        if (weapon.Block.Id.Value != 0) break;
                    }
                }

                // Clear template WeaponStaticData.Specials.SpecialCombos WITHOUT nulling weapon.Specials:
                // WeaponStaticData.GetActions() dereferences weapon.Specials directly (setting null causes equip NRE).
                try
                {
                    var sp = weapon.Specials;
                    if (sp == null)
                    {
                        sp = new HeroSpecialsData { SpecialCombos = new HeroWeaponSpecialMap() };
                        weapon.Specials = sp;
                    }
                    else if (sp.SpecialCombos != null)
                    {
                        sp.SpecialCombos.Clear();
                    }
                    else
                    {
                        sp.SpecialCombos = new HeroWeaponSpecialMap();
                    }
                }
                catch (Exception spEx)
                {
                    JadeStaffMod.ReportError("weapon-specials-clear", spEx);
                }

                // Apply Golden Unique damage tuning from the unmodified template snapshot (never compounds on reloads).
                var mods = weapon.ItemCoreStatsModifiers;
                var tplMods = templateWeapon?.ItemCoreStatsModifiers;
                if (mods != null && mods.ContainsKey(ItemStatType.Damage))
                {
                    long baseRaw = (tplMods != null && tplMods.ContainsKey(ItemStatType.Damage))
                        ? tplMods[ItemStatType.Damage].ValueMultiplier.RawValue
                        : mods[ItemStatType.Damage].ValueMultiplier.RawValue;
                    if (baseRaw <= 0) baseRaw = JadeStaffPolicy.RawFpOne;
                    double scaled = (baseRaw / (double)JadeStaffPolicy.RawFpOne) * JadeStaffPolicy.GoldUniqueDamageBonusMultiplier;
                    var entry = mods[ItemStatType.Damage];
                    entry.ValueMultiplier = MakeFp(scaled);
                    mods[ItemStatType.Damage] = entry;
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("weapon-block-stats", e);
            }
        }

        private static RuntimeArmament? FindArmament(Il2CppReferenceArray<RuntimeArmament> armaments, long id)
        {
            for (int i = 0; i < armaments.Length; ++i)
            {
                var c = armaments[i];
                if (c != null && c.Id.Value == id && c.Parent != null)
                    return c;
            }
            return null;
        }

        private static bool TryRegisterRazorRangProjectile(
            Frame f, InstanceDataStorageSystem storage, ArmamentPublication publication,
            RegistrySession session, long projectileGuid)
        {
            try
            {
                var data = RegisterRazorRangProjectile(f, storage, publication, projectileGuid);
                session.Projectiles.Add(projectileGuid, data);
                return true;
            }
            catch (Exception e)
            {
                publication.Dispose();
                JadeStaffMod.Write("WARN razorRang projectile SIM NOT READY guid=0x" + projectileGuid.ToString("X16") + " " + e.Message);
                return false;
            }
        }

        private static ProjectileData RegisterRazorRangProjectile(
            Frame f,
            InstanceDataStorageSystem storage,
            ArmamentPublication publication,
            long projectileGuid)
        {
            var projGuid = JadeStaffMod.MakeGuid(projectileGuid);
            if (f.DynamicAssetDB.FindAsset(projGuid) != null)
                throw new InvalidOperationException("RazorRang projectile GUID collision in DynamicAssetDB");

            var entitySlot = storage.m_storageEntityData;
            var lookup = entitySlot?.m_lookup;
            if (lookup == null || !lookup.ContainsKey(JadeStaffPolicy.ThrowAxeProjectileTemplateGuid))
                throw new InvalidOperationException("throwAxe template not exported in m_storageEntityData");
            if (lookup.ContainsKey(projGuid.Value))
                throw new InvalidOperationException("RazorRang projectile GUID collision in m_storageEntityData");

            var template = JadeStaffMod.ResolveAsset<ProjectileData>(f, JadeStaffPolicy.ThrowAxeProjectileTemplateGuid)
                ?? throw new InvalidOperationException("throwAxe ProjectileData template missing");

            var copy = CloneAsset(f, template, projectileGuid == JadeStaffPolicy.RazorRangSecondProjectileGuid
                ? "NRFW/JadeStaff/RazorRangSecondProjectile" : "NRFW/JadeStaff/RazorRangProjectile");
            copy.CanAiDodge = true;
            copy.Mode = (ProjectileMode)JadeStaffPolicy.ProjectileModeLinear;
            copy.Speed = MakeFp(JadeStaffPolicy.RazorRangStraightSpeedMetersPerSec);
            copy.Lifetime = MakeFp(JadeStaffPolicy.RazorRangMaxLifetimeSeconds);
            copy.Gravity = FP._0;
            copy.Allow3DRotation = false;
            copy.AlignToVelocity = false;
            copy.ExplodeOnExpiration = false;
            copy.ExplodeOnHit = default;
            copy.Payloads = new PayloadData();
            copy.BreaksBlock = true;
            copy.HitResponse = new ProjectileCollisionResponse
            {
                ResponseType = (ProjectileCollisionResponseType)JadeStaffPolicy.ProjectileCollisionPierce,
            };
            copy.BlockResponse = new ProjectileCollisionResponse
            {
                ResponseType = (ProjectileCollisionResponseType)JadeStaffPolicy.ProjectileCollisionStop,
            };

            var strikes = copy.StrikeDamageData;
            if (strikes != null && strikes.Length > 0)
            {
                var d0 = strikes[0];
                d0.BaseDamage = FP._0;
                d0.DamagePercentageModifier = FP._0;
                d0.DamageCompoundingPercentageModifier = MakeFp(JadeStaffPolicy.RazorRangDamageCompoundingMod);
                d0.BasePoiseOffset = MakeFp(JadeStaffPolicy.RazorRangBasePoiseOffset);
                d0.KickbackMulti = MakeFp(1.1);
                d0.DamageSchool = (DamageSchool)JadeStaffPolicy.DamageSchoolPhysical;
                d0.VisualType = (DamageVisualType)JadeStaffPolicy.DamageVisualSlashHeavy;
                strikes[0] = d0;
            }

            publication.Publish(f, copy, projGuid);

            EntityData asEntity = copy;
            publication.BeforeRow(entitySlot, projGuid.Value, asEntity);
            var added = storage.Add(asEntity);
            if (!lookup.TryGetValue(projGuid.Value, out int idx) || idx != added.m_index)
                throw new InvalidOperationException("RazorRang EntityData storage readback mismatch");

            var resolved = storage.Resolve(new EntityDataId { InternalId = projGuid.Value }).Get(f);
            if (resolved == null || resolved.Pointer != copy.Pointer)
                throw new InvalidOperationException("RazorRang native Resolve readback mismatch");

            JadeStaffMod.Write("razorRang projectile SIM READY guid=0x" + projGuid.Value.ToString("X16") + " idx=" + idx);
            return copy;
        }

        private static ParryActionData? ResolveParryTemplate(
            Frame f,
            RuntimeArmament templateArmament,
            Il2CppReferenceArray<RuntimeArmament> allArmaments,
            out long parryGuid)
        {
            parryGuid = JadeStaffPolicy.TemplateParryActionGuid;
            var direct = JadeStaffMod.ResolveAsset<ParryActionData>(f, parryGuid);
            if (direct != null) return direct;

            try
            {
                var ctx = f.Cast<IAssetResolutionContext>();
                var parries = templateArmament?.GetCombo(ctx, ArmamentActionType.Parries);
                if (parries != null && parries.Length > 0)
                {
                    long candidate = parries[0].Action.Id.Value;
                    var resolved = JadeStaffMod.ResolveAsset<ParryActionData>(f, candidate);
                    if (resolved != null)
                    {
                        parryGuid = candidate;
                        return resolved;
                    }
                }

                // Full armament fallback scan keeps session.ParryTemplateGuid synced with JadeStaffViews.
                if (allArmaments != null)
                {
                    for (int i = 0; i < allArmaments.Length; ++i)
                    {
                        var candArm = allArmaments[i];
                        if (candArm == null) continue;
                        var candParries = candArm.GetCombo(ctx, ArmamentActionType.Parries);
                        if (candParries == null || candParries.Length == 0) continue;
                        long candidate = candParries[0].Action.Id.Value;
                        if (candidate <= 0) continue;
                        var resolved = JadeStaffMod.ResolveAsset<ParryActionData>(f, candidate);
                        if (resolved != null)
                        {
                            parryGuid = candidate;
                            return resolved;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.Write("WARN parry template fallback scan failed: " + e.Message);
            }
            return null;
        }

        internal static ActionData BuildCustomAction(
            Frame f,
            ActionData template,
            JadeActionTimingSpec spec,
            JadeMotionClip? clip,
            bool isSpecial,
            bool attachProjectile,
            ArmamentPublication publication)
        {
            var actionGuid = JadeStaffMod.MakeGuid(spec.ActionGuid);
            if (f.DynamicAssetDB.FindAsset(actionGuid) != null)
                throw new InvalidOperationException("ActionData GUID collision for " + spec.ClipId);

            var copy = CloneAsset(f, template, JadeStaffPolicy.GetUniqueActionAssetPath(spec.ActionGuid, spec.ClipId));
            copy.Conditions = new Il2CppReferenceArray<ActionExecutionCondition>(0);
            copy.ActionType = isSpecial
                ? (ActionType)(JadeStaffPolicy.ActionTypeMelee | JadeStaffPolicy.ActionTypeSpecial)
                : (ActionType)JadeStaffPolicy.ActionTypeMelee;
            copy.ActionArchetype = (ActionArchetype)(isSpecial
                ? JadeStaffPolicy.ActionArchetypeRanged
                : JadeStaffPolicy.ActionArchetypeCombo);
            copy.CostType = (ActionCostType)JadeStaffPolicy.ResolveActionCostType(isSpecial, spec.StaminaCost, spec.FocusCost);
            copy.UseProceduralInterrupts = false;
            copy.UseProceduralRTTMForPlayer = false;
            copy.UseProceduralAttackSections = false;

            // Segments: NEVER assign DurationTime (native setter truncates FrameCount by 1).
            var segs = copy.Segments;
            if (segs != null && segs.Count >= 3)
            {
                segs[0].FrameCount = spec.StartupFrames; segs[0].RetimingFrames = 0;
                segs[1].FrameCount = spec.ActiveFrames; segs[1].RetimingFrames = 0;
                segs[2].FrameCount = spec.RecoveryFrames; segs[2].RetimingFrames = 0;
                for (int k = 3; k < segs.Count; ++k)
                {
                    if (segs[k] == null) continue;
                    segs[k].FrameCount = 0;
                    segs[k].RetimingFrames = 0;
                }
            }

            if (!JadeStudioCombo.IsStaffChain(spec) && copy.Animations != null && copy.Animations.Count > 0 && copy.Animations[0] != null)
                copy.Animations[0].FrameCount = spec.TotalFrames;

            var meleeBase = copy.TryCast<MeleeAttackDataBase>();
            if (meleeBase != null)
            {
                meleeBase.AutoFollowupAction = default;
                // Override inherited rune_doubleSlash Movement defaults on deep-cloned normal combo actions
                // BEFORE CaptureSessionBaselines so live-tuning restores these crisp defaults automatically.
                if (!isSpecial && JadeStaffPolicy.TryGetDefaultMovementSpec(spec.ActionGuid, out var defaultMv))
                {
                    var mv = meleeBase.Movement;
                    if (mv != null)
                    {
                        mv.RootMotionScale = MakeFp(defaultMv.RootMotionScale);
                        mv.RootMotionCrossfadeDuration = MakeFp(defaultMv.RootMotionCrossfadeDuration);
                        mv.DisableOptimalDistance = defaultMv.DisableOptimalDistance;
                        mv.OptimalDistanceToTarget = MakeFp(defaultMv.OptimalDistanceToTarget);
                        mv.UseLinearRootMotionStretch = defaultMv.UseLinearRootMotionStretch;
                        mv.RotateToTargetAngularVelocity = MakeFp(defaultMv.RotateToTargetAngularVelocity);
                        mv.DirectionControlAngularVelocity = MakeFp(defaultMv.DirectionControlAngularVelocity);
                    }
                    if (JadeStaffPolicy.IsNormalComboActionGuid(spec.ActionGuid))
                        meleeBase.StaminaRecoveryFreezeTime = MakeFp(JadeStaffPolicy.NormalComboStaminaRecoveryFreezeSeconds);
                }
            }

            var td = copy.TimelineData;
            if (td != null)
            {
                FP totalDuration = FrameFP(spec.TotalFrames);
                td.Duration = totalDuration;
                td.StartingStateIndex = 0;
                td.Transitions = new Il2CppReferenceArray<ActionStateTransitionInfo>(0);
                if (td.StateInfos != null && td.StateInfos.Length > 0 && td.StateInfos[0] != null)
                {
                    var s0 = td.StateInfos[0];
                    s0.End = totalDuration;
                    s0.Transitions = new Il2CppReferenceArray<ActionStateTransitionInfo>(0);
                    if (td.StateInfos.Length > 1)
                    {
                        var single = new Il2CppReferenceArray<ActionStateInfo>(1);
                        single[0] = s0;
                        td.StateInfos = single;
                    }
                }

                td.AttackSections = new AttackSections
                {
                    ActiveStartTime = FrameFP(spec.StartupFrames),
                    RecoveryStartTime = FrameFP(spec.StartupFrames + spec.ActiveFrames),
                };

                td.SpawnEntityEvents?.Clear();
                td.SpawnMinionEvents?.Clear();
                td.SpecialEffectEvents?.Clear();
                td.TimeScaleRegions?.Clear();
                td.ProjectileEvents?.Clear();
                td.WeaponColliders?.Clear();
                td.Hitcolliders?.Clear();
                td.PhaseTransitions?.Clear();
                td.TeleportRegions?.Clear();
                if (td.Events != null)
                    td.Events.EventsStorage = new Il2CppReferenceArray<TimedEvents.Event>(0);
                try { td.ImmunitySections?.ImmunitySections?.Clear(); } catch { }

                RebuildSections(td, spec, totalDuration);
                RebuildSteeringCurve(td, spec, totalDuration);
                RebuildRootMotionCurve(td, spec, clip, totalDuration);
                if (!attachProjectile && spec.HitWindows.Length > 0)
                    RebuildStaffColliders(copy, spec, clip, totalDuration);
                if (isSpecial && attachProjectile && spec.ProjectileSpawnFrame > 0)
                    AttachRazorRangProjectileEvent(td, spec.ProjectileSpawnFrame, JadeStaffPolicy.ProjectileForThrow(spec.ActionGuid));
            }

            ApplyActionCost(copy, isSpecial ? Il2Cpp.ResourceType.Focus : Il2Cpp.ResourceType.Stamina,
                isSpecial ? spec.FocusCost : spec.StaminaCost);

            var dmgCfg = copy.DamageConfig;
            if (dmgCfg != null)
            {
                var d = dmgCfg.Damage;
                d.DamageSchool = (DamageSchool)JadeStaffPolicy.DamageSchoolPhysical;
                d.VisualType = (DamageVisualType)(isSpecial
                    ? JadeStaffPolicy.DamageVisualSlashHeavy
                    : JadeStaffPolicy.DamageVisualCrushLight);
                d.Parryable = (ParryableMode)JadeStaffPolicy.ParryableModeForceParryable;
                d.BaseDamage = FP._0;
                d.DamagePercentageModifier = FP._0;
                d.DamageCompoundingPercentageModifier = FP._0;
                d.BasePoiseOffset = MakeFp(14.0);
                d.KickbackMulti = FP._1;
                dmgCfg.Damage = d;
            }

            publication.Publish(f, copy, actionGuid);
            return copy;
        }

        internal static void RebuildSections(TimelineActionData td, JadeActionTimingSpec spec, FP totalDuration)
        {
            var sections = td.Sections;
            if (sections == null) return;
            sections.Clear();
            sections.Add(MakeSection((QuantumActionSectionId)JadeStaffPolicy.SectionAllowActionQueueing,
                FrameFP(spec.QueueStartFrame), totalDuration));
            // Scimitar-style two-tier cancel: allow early Dodge/QuickDodge (mask=48, disjoint from Melee=2)
            // before full InterruptibleByAction(Everything) so players are never locked during multi-hit swings.
            if (spec.EarlyDodgeCancelFrame > 0 && spec.EarlyDodgeCancelFrame < spec.TotalFrames)
            {
                sections.Add(MakeSection(
                    (QuantumActionSectionId)JadeStaffPolicy.SectionInterruptibleByAction,
                    FrameFP(spec.EarlyDodgeCancelFrame),
                    totalDuration,
                    (ActionType)JadeStaffPolicy.ActionTypeDodgeCancelMask));
            }
            sections.Add(MakeSection((QuantumActionSectionId)JadeStaffPolicy.SectionInterruptibleByNextAttack,
                FrameFP(spec.NextAttackStartFrame), totalDuration));
            sections.Add(MakeSection((QuantumActionSectionId)JadeStaffPolicy.SectionInterruptibleByAction,
                FrameFP(spec.InterruptActionFrame), totalDuration, ActionType.Everything));
            // A window starting at the end is disabled. Never publish zero-length sections.
            if (spec.InterruptMoveFrame < spec.TotalFrames)
                sections.Add(MakeSection((QuantumActionSectionId)JadeStaffPolicy.SectionInterruptibleByMovement,
                    FrameFP(spec.InterruptMoveFrame), totalDuration));
            if (spec.InterruptAllFrame < spec.TotalFrames)
                sections.Add(MakeSection((QuantumActionSectionId)JadeStaffPolicy.SectionInterruptibleByAll,
                    FrameFP(spec.InterruptAllFrame), totalDuration));
        }

        internal static ActionSection2 MakeSection(
            QuantumActionSectionId id,
            FP start,
            FP end,
            ActionType mask = ActionType.Everything) => new()
        {
            Id = id,
            Start = start,
            End = end,
            WindowsStartTime = start,
            WindowEndTime = end,
            Mask = mask,
        };

        internal static void RebuildSteeringCurve(TimelineActionData td, JadeActionTimingSpec spec, FP totalDuration)
        {
            var curves = td.Curves;
            if (curves == null) return;
            curves.Clear();

            var feel = JadeStaffPolicy.GetMoveFeelSpec(spec.ActionGuid);
            var points = JadeStaffPolicy.BuildMultiPeakSteeringKeys(spec.Studio?.Steering ?? feel.SteeringWindows, spec.TotalFrames, spec.StartupFrames);
            var keys = new Il2CppReferenceArray<CurveKeyValuePair<FP>>(points.Length);
            for (int i = 0; i < points.Length; ++i)
            {
                int frame = points[i].Frame;
                keys[i] = new CurveKeyValuePair<FP>
                {
                    Time = frame >= spec.TotalFrames ? totalDuration : FrameFP(frame),
                    Value = MakeFp(points[i].Value),
                };
            }

            var curve = new FPCurve { Keys = keys };
            curves.Add(new FPCurveSection
            {
                Id = (QuantumFPCurveId)JadeStaffPolicy.CurveIdRotateToTargetMultiplier,
                Start = FP._0,
                End = totalDuration,
                WindowsStartTime = FP._0,
                WindowEndTime = totalDuration,
                Curve = curve,
            });
        }

        internal static void RebuildRootMotionCurve(TimelineActionData td, JadeActionTimingSpec spec, JadeMotionClip? clip, FP totalDuration)
        {
            RebuildRootMotionCurveWithLive(td, spec, clip, totalDuration, 1.0,
                JadeStaffPolicy.DefaultClampBackwardRm(spec.ActionGuid),
                JadeStaffPolicy.DefaultExtraForwardMeters(spec.ActionGuid));
        }

        internal static double RebuildRootMotionCurveWithLive(
            TimelineActionData td,
            JadeActionTimingSpec spec,
            JadeMotionClip? clip,
            FP totalDuration,
            double rmForwardScale,
            bool clampBackwardRm,
            double extraForwardMeters)
        {
            if (td.RmCurve == null) return 0.0;
            int frames = Math.Max(1, spec.TotalFrames);
            ReadOnlySpan<Vec3> rawPos = clip != null && clip.HasRootMotion && clip.FrameCount > 0
                ? clip.RootPosition.AsSpan()
                : ReadOnlySpan<Vec3>.Empty;

            var adjusted = JadeLiveTuning.BuildAdjustedRootMotion(
                rawPos,
                frames,
                spec.StartupFrames,
                spec.ActiveFrames,
                spec.FallbackRootDeltaZ,
                spec.FallbackRootPeakY,
                rmForwardScale,
                clampBackwardRm,
                extraForwardMeters,
                out double totalDeltaZ);

            var arr = new Il2CppReferenceArray<CurveKeyValuePair<RootMotionCurveValue>>(frames + 1);
            for (int i = 0; i <= frames; ++i)
            {
                FP time = i == frames ? totalDuration : FrameFP(i);
                Vec3 p = adjusted[i];

                // Keep RmCurve.Rotation fixed at 0: skeletal pose already carries all body yaw turns,
                // avoiding double-rotation and +-180 deg wrap discontinuities in Quantum root motion.
                arr[i] = new CurveKeyValuePair<RootMotionCurveValue>
                {
                    Time = time,
                    Value = new RootMotionCurveValue
                    {
                        Position = new FPVector3 { X = MakeFp(p.X), Y = MakeFp(p.Y), Z = MakeFp(p.Z) },
                        Rotation = FP._0,
                    },
                };
            }

            td.RmCurve.Keys = arr;
            return totalDeltaZ;
        }

        internal static void RebuildComboActionForStudioReload(
            ActionData action,
            JadeActionTimingSpec spec,
            JadeMotionClip clip)
        {
            if (action == null || spec == null || clip == null) return;

            action.Segments?.Clear();
            if (!JadeStudioCombo.IsStaffChain(spec) && action.Animations != null && action.Animations.Count > 0 && action.Animations[0] != null)
                action.Animations[0].FrameCount = spec.TotalFrames;

            var td = action.TimelineData;
            if (td != null)
            {
                FP totalDuration = FrameFP(spec.TotalFrames);
                td.Duration = totalDuration;
                if (td.StateInfos != null && td.StateInfos.Length > 0 && td.StateInfos[0] != null)
                {
                    td.StateInfos[0].End = totalDuration;
                    td.StateInfos[0].SegmentIndex = 0;
                }

                td.AttackSections = new AttackSections
                {
                    ActiveStartTime = FrameFP(spec.StartupFrames),
                    RecoveryStartTime = FrameFP(spec.StartupFrames + spec.ActiveFrames),
                };

                RebuildSections(td, spec, totalDuration);
                RebuildSteeringCurve(td, spec, totalDuration);
                RebuildRootMotionCurve(td, spec, clip, totalDuration);
                if (spec.HitWindows.Length > 0)
                    RebuildStaffColliders(action, spec, clip, totalDuration);
            }

            ApplyActionCost(action, Il2Cpp.ResourceType.Stamina, spec.StaminaCost);
            JadeHeavyAndParryMoves.ApplyPacingAndFeel(action, spec.ActionGuid, spec, JadeStaffMod.ConfiguredAttackSpeedScale);
        }

        private static void RebuildStaffColliders(ActionData action, JadeActionTimingSpec spec, JadeMotionClip? clip, FP totalDuration)
        {
            bool curves = JadeStudioCombo.UseColliderCurves(spec, clip);
            var list = action.TimelineData.WeaponColliders;
            if (curves && list == null) throw new InvalidOperationException("Missing Studio collider list");
            if (list == null) return;
            list.Clear();

            AddColliderTrack(list, spec, totalDuration, JadeHitPart.Staff, clip?.HasWeaponTrack == true ? clip.WeaponTrack : null);
            if (spec.Studio is { RightFoot.Length: > 0 } studio)
            {
                AddColliderTrack(list, spec, totalDuration, JadeHitPart.RightFoot, studio.RightFoot);
                AddColliderTrack(list, spec, totalDuration, JadeHitPart.LeftFoot, studio.LeftFoot);
            }
            if (!curves) return;

            // Both the initial clone and Studio reload must enter Quantum's curve path.
            // A valid donor animation wins even for a missing bone. Bind a private empty
            // list (never edit the donor). The motion and view already use our own tracks.
            action.Animations = new();
            if (action.Animations.Count != 0 || list.Count != spec.HitWindows.Length)
                throw new InvalidOperationException("Incomplete Studio collision binding for " + spec.ClipId);
            JadeStaffMod.Write($"Studio contact clip={spec.ClipId} source=curves animations=0 windows={list.Count}");
        }

        private static void AddColliderTrack(Il2CppSystem.Collections.Generic.List<QuantumWeaponCollider> list,
            JadeActionTimingSpec spec, FP totalDuration, JadeHitPart part, WeaponPose6DoF[]? track)
        {
            int frames = spec.TotalFrames;

            var posKeys = new Il2CppReferenceArray<CurveKeyValuePair<FPVector3>>(frames + 1);
            var rotKeys = new Il2CppReferenceArray<CurveKeyValuePair<FPQuaternion>>(frames + 1);
            for (int i = 0; i <= frames; ++i)
            {
                FP t = i == frames ? totalDuration : FrameFP(i);
                if (track is { Length: > 0 })
                {
                    var wp = track[Math.Min(i, track.Length - 1)];
                    posKeys[i] = new CurveKeyValuePair<FPVector3>
                    {
                        Time = t,
                        Value = new FPVector3
                        {
                            X = MakeFp(wp.LocalPosition.X),
                            Y = MakeFp(wp.LocalPosition.Y),
                            Z = MakeFp(wp.LocalPosition.Z),
                        },
                    };
                    // Staff and heel-to-toe tracks use local +Z. Native boxes use +Y.
                    var q = JadeStaffPolicy.AlignStaffColliderRotation(wp.LocalRotation);
                    rotKeys[i] = new CurveKeyValuePair<FPQuaternion>
                    {
                        Time = t,
                        Value = new FPQuaternion
                        {
                            X = MakeFp(q.X),
                            Y = MakeFp(q.Y),
                            Z = MakeFp(q.Z),
                            W = MakeFp(q.W),
                        },
                    };
                }
                else
                {
                    // Fallback forward sweeping arc at chest height.
                    double angle = (i / (double)Math.Max(1, frames)) * Math.PI * 2.0;
                    posKeys[i] = new CurveKeyValuePair<FPVector3>
                    {
                        Time = t,
                        Value = new FPVector3
                        {
                            X = MakeFp(Math.Sin(angle) * 0.45),
                            Y = MakeFp(1.10),
                            Z = MakeFp(1.15),
                        },
                    };
                    rotKeys[i] = new CurveKeyValuePair<FPQuaternion>
                    {
                        Time = t,
                        Value = new FPQuaternion { X = MakeFp(0.7071), Y = FP._0, Z = FP._0, W = MakeFp(0.7071) },
                    };
                }
            }

            var posCurve = new FPVector3Curve { Keys = posKeys };
            var rotCurve = new FPQuaternionCurve { Keys = rotKeys };

            foreach (var hit in spec.HitWindows)
            {
                if (hit.Part != part) continue;
                FP start = FrameFP(hit.StartFrame);
                // Studio's end is inclusive. Stop just before the next frame, including at handoff.
                FP end = spec.Studio == null ? FrameFP(hit.EndFrame)
                    : FP.FromRaw(JadeStaffPolicy.FrameToRawFP(hit.EndFrame + 1) - 1);
                var strike = new DamageBalanceData
                {
                    BaseDamage = FP._0,
                    DamagePercentageModifier = FP._0,
                    DamageCompoundingPercentageModifier = MakeFp(hit.DamageCompoundingMod),
                    FocusGainOnHitPercentageModifier = FP._0,
                    BasePoiseOffset = MakeFp(hit.BasePoiseOffset),
                    PoisePercentageModifier = FP._0,
                    BaseStaggerOffset = MakeFp(hit.BasePoiseOffset * 0.5),
                    KickbackMulti = MakeFp(hit.KickbackMulti),
                    DamageSchool = (DamageSchool)JadeStaffPolicy.DamageSchoolPhysical,
                    Parryable = (ParryableMode)JadeStaffPolicy.ParryableModeForceParryable,
                    KnockDown = hit.KnockDown,
                    DestroyDestructible = hit.KnockDown,
                    VisualType = (DamageVisualType)hit.DamageVisualType,
                    AttackDirection = (AttackDirection)JadeStaffPolicy.AttackDirectionRightToLeft,
                };

                list.Add(new QuantumWeaponCollider
                {
                    BoneId = JadeStudioCombo.IsStaffChain(spec) ? CharacterBoneId.None :
                        (CharacterBoneId)JadeStaffPolicy.CharacterBoneRightHandWeaponSocket,
                    ColliderIdRef = new AssetRefWeaponColliderID { Id = JadeStaffMod.MakeGuid(JadeStudioCombo.ColliderId(spec, part)) },
                    StartTime = start,
                    EndTime = end,
                    WindowsStartTime = start,
                    WindowEndTime = end,
                    SubDamageId = hit.SubDamageId,
                    UseAlternateStrikeData = true,
                    IsProjectile = false,
                    IsOptional = false,
                    PositionCurve = posCurve,
                    RotationCurve = rotCurve,
                    DirectionCurve = new FPVector3Curve(),
                    StrikeData = strike,
                });
            }
        }

        private static void AttachRazorRangProjectileEvent(TimelineActionData td, int spawnFrame, long projectileGuid)
        {
            var list = td.ProjectileEvents;
            if (list == null) return;
            list.Clear();
            FP t = FrameFP(spawnFrame);
            list.Add(new ActionProjectileEvent
            {
                SpawnTime = t,
                ReleaseTime = t,
                WindowsStartTime = t,
                WindowEndTime = t,
                OverrideProjectile = new AssetRefProjectileData
                {
                    Id = JadeStaffMod.MakeGuid(projectileGuid),
                },
                SpawnParams = new SpawnTransformParams
                {
                    BoneId = (CharacterBoneId)JadeStaffPolicy.CharacterBoneRightHandWeaponSocket,
                    PosType = SpawnPositioningType.PlayerPosition,
                    OrientationType = SpawnOrientationType.PlayerOrientation,
                    // Safe chest-front spawn (mirroring ArsenalBuckler) prevents spawning inside adjacent walls;
                    // orbit smoothly expands from 0.35m -> 1.15m over the first 0.08s.
                    LocalPos = new FPVector3
                    {
                        X = FP._0,
                        Y = MakeFp(JadeStaffPolicy.RazorRangChestHeightOffsetMeters),
                        Z = MakeFp(JadeStaffPolicy.RazorRangSpawnForwardOffsetMeters),
                    },
                    LocalRot = new FPQuaternion { W = FP._1 },
                    UseSpawnDirection = true,
                    UseSpawnDirectionAsFallback = true,
                    SpawnDirection = new FPVector3 { Z = FP._1 },
                },
                FollowSpawnTransform = false,
                TargetGroup = (DamageTargetGroup)JadeStaffPolicy.DamageTargetGroupEnemies,
                TargetMode = (ActionProjectileTargetMode)JadeStaffPolicy.ProjectileTargetModeActionTarget,
                DirectionSettings = new ActionProjectileDirectionSettings
                {
                    Enabled = true,
                    IncludeMovement = true,
                    TargetSnapConeAngle = MakeFp(45.0),
                    HorizontalAngleMax = MakeFp(30.0),
                },
                BehaviorOverride = new BehaviorOverrideSettings
                {
                    PierceThroughEnemies = true,
                    SpeedMultiplier = FP._1,
                },
                Charge = MakeFp(-1.0),
            });
        }

        internal static void ApplyActionCost(ActionData action, Il2Cpp.ResourceType resource, int flatAmount)
        {
            // Hold, parry and the running opener already paid. A zero-valued
            // stamina entry still performs a resource check during exhaustion.
            action.AdditionalCost = new MultiHeroActionCostHelper { Costs = new Il2CppReferenceArray<HeroActionCostHelper>(0) };
            if (resource == Il2Cpp.ResourceType.Stamina && flatAmount == 0)
            {
                action.Cost = new MultiHeroActionCostHelper { Costs = new Il2CppReferenceArray<HeroActionCostHelper>(0) };
                action.CostType = (ActionCostType)JadeStaffPolicy.ActionCostTypeUnspecified;
                return;
            }
            var entries = new Il2CppSystem.Collections.Generic.List<CostEntry>();
            entries.Add(new CostEntry
            {
                Mode = (CostMode)JadeStaffPolicy.CostModeFlat,
                Amount = MakeFp(Math.Max(0, flatAmount)),
            });
            var helper = new HeroActionCostHelper
            {
                Resource = resource,
                Entries = entries,
            };
            var arr = new Il2CppReferenceArray<HeroActionCostHelper>(1);
            arr[0] = helper;
            action.Cost = new MultiHeroActionCostHelper { Costs = arr };
        }

        private static AssetRefWeaponColliderData EnsureStaffColliderData(
            Frame f,
            AssetRefWeaponColliderData fallbackCollider,
            ArmamentPublication publication,
            bool includeFeet,
            out WeaponColliderData? createdCollider)
        {
            createdCollider = null;
            var colliderGuid = JadeStaffMod.MakeGuid(JadeStaffPolicy.WeaponColliderGuid);
            var existing = f.DynamicAssetDB.FindAsset(colliderGuid)?.TryCast<WeaponColliderData>();
            if (existing != null)
            {
                createdCollider = existing;
                return new AssetRefWeaponColliderData { Id = colliderGuid };
            }

            var template = JadeStaffMod.ResolveAsset<WeaponColliderData>(f, JadeStaffPolicy.FallbackTemplateColliderGuid)
                ?? (fallbackCollider.Id.Value != 0
                    ? JadeStaffMod.ResolveAsset<WeaponColliderData>(f, fallbackCollider.Id.Value)
                    : null);
            if (template == null && !includeFeet) return fallbackCollider;
            if (template == null) throw new InvalidOperationException("Missing Studio collider template");

            var cloned = CloneAsset(f, template, "NRFW/JadeStaff/ColliderData");
            var cols = cloned.Colliders;
            var extents = new FPVector3
            {
                X = MakeFp(JadeStaffPolicy.StaffColliderExtentX),
                Y = MakeFp(JadeStaffPolicy.StaffColliderExtentY),
                Z = MakeFp(JadeStaffPolicy.StaffColliderExtentZ),
            };
            var offset = new FPVector3
            {
                X = FP._0,
                Y = MakeFp(JadeStaffPolicy.StaffColliderOffsetY),
                Z = FP._0,
            };

            WeaponColliderData.WeaponCollider? primarySlot = null;
            if (cols != null)
            {
                for (int i = 0; i < cols.Length; ++i)
                {
                    if (cols[i] == null) continue;
                    cols[i].Extents = extents;
                    cols[i].Offset = offset;
                    if (cols[i].ColliderID.Id.Value == JadeStaffPolicy.RightBladeColliderIdGuid && primarySlot == null)
                        primarySlot = cols[i];
                }
                if (primarySlot == null && cols.Length > 0 && cols[0] != null)
                {
                    cols[0].ColliderID = new AssetRefWeaponColliderID
                    {
                        Id = JadeStaffMod.MakeGuid(JadeStaffPolicy.RightBladeColliderIdGuid),
                    };
                    primarySlot = cols[0];
                    JadeStaffMod.Write("staff collider template lacked RightBladeColliderId; assigned cols[0].ColliderID");
                }
            }

            FP extendRadiusMult = MakeFp(JadeStaffPolicy.ColliderExtendToOwnerRadiusMultiplier);
            if (primarySlot == null)
            {
                if (includeFeet) throw new InvalidOperationException("Missing primary Studio collider");
                primarySlot = new WeaponColliderData.WeaponCollider
                {
                    ColliderID = new AssetRefWeaponColliderID { Id = JadeStaffMod.MakeGuid(JadeStaffPolicy.RightBladeColliderIdGuid) },
                    ColliderType = WeaponColliderData.WeaponColliderType.Box,
                    Origin = WeaponColliderData.WeaponColliderOrigin.Root,
                    IsPrimaryCollider = true,
                    ProjectColliderToGround = true,
                    ExtendToOwner = true,
                    ExtendToOwnerRadiusMultiplier = extendRadiusMult,
                    Offset = offset,
                    RotOffset = new FPQuaternion { W = MakeFp(1) },
                    Extents = extents,
                };
            }
            else
            {
                primarySlot.IsPrimaryCollider = true;
                primarySlot.ProjectColliderToGround = true;
                primarySlot.ExtendToOwner = true;
                primarySlot.ExtendToOwnerRadiusMultiplier = extendRadiusMult;
            }

            // Keep the existing three slot indices across reloads. The two vault kicks share
            // the native weaponColliderFoot sphere. Our heel-to-toe tracks are already centred.
            var slots = new Il2CppReferenceArray<WeaponColliderData.WeaponCollider>(4);
            slots[0] = primarySlot;
            slots[1] = FootSlot(JadeStaffPolicy.FootColliderIdGuid, JadeStaffPolicy.FootColliderRadius);
            slots[3] = FootSlot(JadeStaffPolicy.VaultFootColliderIdGuid, JadeStaffPolicy.VaultFootColliderRadius);
            WeaponColliderData.WeaponCollider FootSlot(long id, double radius) => new()
            {
                ColliderID = new AssetRefWeaponColliderID { Id = JadeStaffMod.MakeGuid(id) },
                ColliderType = WeaponColliderData.WeaponColliderType.Sphere,
                Origin = WeaponColliderData.WeaponColliderOrigin.Root,
                IsPrimaryCollider = false,
                ProjectColliderToGround = true,
                ExtendToOwner = true,
                ExtendToOwnerRadiusMultiplier = extendRadiusMult,
                Offset = new FPVector3(),
                RotOffset = new FPQuaternion { W = MakeFp(1) },
                Extents = new FPVector3
                {
                    X = MakeFp(radius),
                    Y = MakeFp(radius),
                    Z = MakeFp(radius),
                },
            };
            slots[2] = new WeaponColliderData.WeaponCollider
            {
                ColliderID = new AssetRefWeaponColliderID { Id = JadeStaffMod.MakeGuid(JadeStaffPolicy.ThrustTipColliderIdGuid) },
                ColliderType = WeaponColliderData.WeaponColliderType.Box,
                Origin = WeaponColliderData.WeaponColliderOrigin.Root,
                IsPrimaryCollider = false,
                ProjectColliderToGround = true,
                ExtendToOwner = true,
                ExtendToOwnerRadiusMultiplier = extendRadiusMult,
                Offset = new FPVector3 { X = FP._0, Y = MakeFp(JadeLiveTuning.DefaultThrustTipOffsetY), Z = FP._0 },
                RotOffset = new FPQuaternion { W = MakeFp(1) },
                Extents = new FPVector3
                {
                    X = MakeFp(JadeLiveTuning.DefaultThrustTipExtentX),
                    Y = MakeFp(JadeLiveTuning.DefaultThrustTipExtentY),
                    Z = MakeFp(JadeLiveTuning.DefaultThrustTipExtentZ),
                },
            };
            cloned.Colliders = slots;

            publication.Publish(f, cloned, colliderGuid);
            createdCollider = cloned;
            return new AssetRefWeaponColliderData { Id = colliderGuid };
        }

        internal static HeroRuneData? TryRegisterCustomRune(
            Frame f, InstanceDataStorageSystem storage, JadeRuneDescriptor desc, ArmamentPublication publication)
        {
            try
            {
                var runeGuid = JadeStaffMod.MakeGuid(desc.RuneItemGuid);
                if (f.DynamicAssetDB.FindAsset(runeGuid) != null ||
                    storage.m_storageRuneData?.m_lookup?.ContainsKey(runeGuid.Value) == true)
                    return null;

                var template = JadeStaffMod.ResolveAsset<HeroRuneData>(f, JadeStaffPolicy.TemplateRuneItemGuid);
                if (template == null) return null;

                var copy = CloneAsset(f, template, "NRFW/JadeStaff/Rune_" + desc.ClipId);
                copy.IsUtility = false;
                copy.IsUnextractable = true;
                var classes = new Il2CppStructArray<WeaponClass>(1);
                classes[0] = (WeaponClass)JadeStaffPolicy.WeaponClassBoStaff;
                copy.CompatibleClasses = classes;

                var acts = new Il2CppStructArray<AssetRefActionData>(1);
                acts[0] = new AssetRefActionData { Id = JadeStaffMod.MakeGuid(desc.ActionGuid) };
                copy.Actions = acts;
                publication.Publish(f, copy, runeGuid);

                var runeData = new RuneData
                {
                    Guid = runeGuid,
                    IsUtility = false,
                    OldData = new AssetRefHeroRuneData { Id = runeGuid },
                    CompatibleClasses = classes,
                    Actions = acts,
                };
                if (storage.m_storageRuneData != null)
                {
                    publication.BeforeRow(storage.m_storageRuneData, runeGuid.Value, runeData);
                    storage.Add(runeData);
                }

                return copy;
            }
            catch (Exception e)
            {
                JadeStaffMod.Write("WARN optional HeroRuneData registration skipped for " + desc.ClipId + ": " + e.Message);
                return null;
            }
        }

        private static void WriteSelectionSlot(ArmamentActionSelectionSetNew map, ArmamentActionType slot, long[] actionGuids, string label)
        {
            var refs = new Il2CppStructArray<AssetRefActionData>(actionGuids.Length);
            for (int i = 0; i < actionGuids.Length; ++i)
                refs[i] = new AssetRefActionData { Id = JadeStaffMod.MakeGuid(actionGuids[i]) };
            var actions = SelectionMapWriter.NewActions(map, refs, actionGuids.Length, label);
            SelectionMapWriter.Set(map, slot, actions, label, actionGuids.Length);
        }

        private static void EnsureBoStaffBalanceFallback(Frame f)
        {
            try
            {
                var balance = JadeStaffMod.ResolveAsset<BalanceConfigData>(f, JadeStaffPolicy.BalanceConfigGuid);
                var modifiers = balance?.Weapon?.CoreStatModifiers;
                if (modifiers == null) return;

                var target = (WeaponType)JadeStaffPolicy.WeaponTypeBoStaff;
                var halberd = (WeaponType)JadeStaffPolicy.WeaponTypeHalberd;
                var spear = (WeaponType)JadeStaffPolicy.WeaponTypeSpear;
                var donor = modifiers.ContainsKey(halberd) ? halberd : (modifiers.ContainsKey(spear) ? spear : (WeaponType)(-1));
                if ((int)donor < 0) return;

                if (!modifiers.ContainsKey(target))
                {
                    modifiers[target] = modifiers[donor];
                    JadeStaffMod.Write("balance fallback added for WeaponType.BoStaff(35) from " + donor);
                    return;
                }

                // Vanilla QDB contains an unused BoStaff(35) row; verify its Damage multiplier is not stubbed or severely below Halberd.
                var boRow = modifiers[target];
                var donorRow = modifiers[donor];
                bool boHasDmg = boRow != null && boRow.ContainsKey(WeaponCoreStatType.Damage);
                bool donorHasDmg = donorRow != null && donorRow.ContainsKey(WeaponCoreStatType.Damage);
                long boDmgRaw = 0L;
                bool boIgnore = false;
                if (boHasDmg && boRow != null)
                {
                    var boMod = boRow[WeaponCoreStatType.Damage];
                    boIgnore = boMod.IgnoreValue;
                    boDmgRaw = boMod.ValueMultiplier.RawValue;
                }
                long donorDmgRaw = JadeStaffPolicy.RawFpOne;
                if (donorHasDmg && donorRow != null)
                {
                    donorDmgRaw = donorRow[WeaponCoreStatType.Damage].ValueMultiplier.RawValue;
                }

                if (boRow == null || boIgnore || boDmgRaw <= 0L ||
                    (donorDmgRaw > 0L && boDmgRaw < (long)(donorDmgRaw * JadeStaffPolicy.BoStaffBalanceRepairRatioThreshold)))
                {
                    modifiers[target] = donorRow;
                    JadeStaffMod.Write("balance repaired for stub WeaponType.BoStaff(35): dmgMult " +
                                       (boDmgRaw / (double)JadeStaffPolicy.RawFpOne).ToString("0.00") + " -> " +
                                       (donorDmgRaw / (double)JadeStaffPolicy.RawFpOne).ToString("0.00") + " (donor=" + donor + ")");
                }
                else
                {
                    JadeStaffMod.Write("balance verified WeaponType.BoStaff(35) dmgMult=" +
                                       (boDmgRaw / (double)JadeStaffPolicy.RawFpOne).ToString("0.00") +
                                       " donorDmgMult=" + (donorDmgRaw / (double)JadeStaffPolicy.RawFpOne).ToString("0.00"));
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("bostaff-balance", e);
            }
        }

        private static void EnsureBoStaffRiposteFinishers(Frame f)
        {
            try
            {
                int added = 0;
                foreach (long cfgGuid in JadeStaffPolicy.RiposteFinisherConfigGuids)
                {
                    var cfg = JadeStaffMod.ResolveAsset<FinisherWeaponConfig>(f, cfgGuid);
                    if (cfg == null) continue;
                    var pairs = cfg.FinisherPairs;
                    if (pairs == null || pairs.Length == 0) continue;

                    var classes = new int[pairs.Length];
                    AssetRefFinisherPairedActionData donor = default;
                    for (int i = 0; i < pairs.Length; ++i)
                    {
                        var pair = pairs[i];
                        if (pair == null) continue;
                        int cls = (int)pair.Class;
                        classes[i] = cls;
                        if (cls == JadeStaffPolicy.WeaponClassHalberd ||
                            (donor.Id.Value == 0 && (cls == JadeStaffPolicy.WeaponClassSpear || cls == JadeStaffPolicy.WeaponClassStraightSword)))
                            donor = pair.PairedAction;
                    }

                    if (!JadeStaffPolicy.ShouldAddBoStaffRiposteFinisher(classes) || donor.Id.Value == 0)
                        continue;

                    var grown = new Il2CppReferenceArray<FinisherWeaponConfig.WeaponFinisherPair>(pairs.Length + 1);
                    for (int i = 0; i < pairs.Length; ++i) grown[i] = pairs[i];
                    grown[pairs.Length] = new FinisherWeaponConfig.WeaponFinisherPair
                    {
                        Class = (WeaponClass)JadeStaffPolicy.WeaponClassBoStaff,
                        PairedAction = donor,
                    };
                    cfg.FinisherPairs = grown;
                    ++added;
                }
                if (added > 0) JadeStaffMod.Write("boStaff riposte finishers added=" + added);
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("bostaff-riposte", e);
            }
        }

        private static void BeforeHeroLoad(Frame __0)
        {
            try
            {
                if (!JadeStaffMod.IsEnabled || __0 == null) return;
                var session = SessionFor(__0);
                if (session?.ReadLogged == true) return;
                if (session != null) session.ReadLogged = true;
                else if (Interlocked.Increment(ref _readWithoutSessionLogs) > 1) return;

                string status = session?.WeaponItem != null && session.Armament != null
                    ? (session.WeaponViewReady ? "sim+view-ready" : "sim-ready")
                    : "not-ready";
                JadeStaffMod.Write("hero-load READ storage=" + __0.InstanceDataStorage?.Pointer +
                                   " status=" + status + " proj=" + (session?.ProjectileSimReady == true));
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("hero-load", e);
            }
        }

        internal static T CloneAsset<T>(Frame f, T original, string path) where T : AssetObject
        {
            if (original == null) throw new InvalidOperationException("template missing: " + typeof(T).Name);
            var serializer = f.Context.AssetSerializer;
            var copies = IAssetSerializerExtensions.AssetsFromByteArray(serializer,
                IAssetSerializerExtensions.AssetToByteArray(serializer, original));
            var copy = copies?.Length == 1 ? copies[0]?.TryCast<T>() : null;
            if (copy == null || copy.Pointer == original.Pointer)
                throw new InvalidOperationException("deep clone failed: " + typeof(T).Name);
            copy.Path = path;
            copy.Guid = default;
            return copy;
        }

        internal static FP FrameFP(int frame) => FP.FromRaw(JadeStaffPolicy.FrameToRawFP(frame));
        internal static FP MakeFp(double value) => FP.FromRaw(JadeStaffPolicy.ValueToRawFP(value));
    }
}
