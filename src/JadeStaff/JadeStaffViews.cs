#nullable enable
using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using Nrfw;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace NRFWJadeStaff
{
    // Main-thread asset wrapper & UI registration for NRFW Jade Staff (Gold Unique + up to 13 Actions + 3 Runes):
    // - WeaponStaticDataAsset (Jade Bo Staff, Gold Unique)
    // - ArmamentViews mapping (RuntimeArmamentView)
    // - Melee action wrappers plus one native ParryActionDataAsset wrapper
    // - 3 custom HeroRuneDataAsset wrappers (Razor-Rang, Emerald Spinning Bo, Edenian Staff Slam)
    // - ProjectileDataAsset (Razor-Rang Projectile)
    // - LocalizedMessage & deferred HeroItemDataAsset.GetName/GetDescription hooks
    // - InventoryHelper.s_hierarchicalItemTypeMap sort order backfill (prevents shop/bag KeyNotFoundException)
    internal static class JadeStaffViews
    {
        private static readonly ResolverViews Releases = new(e => JadeStaffMod.ReportError("resolver-release", e));

        private static bool _providerBound;
        private static bool _textHooksInstalled;

        private static RuntimeAssetResolutionContext? _viewContext;
        private static IntPtr _viewStorage;
        private static IntPtr _viewManager;

        private static WeaponStaticDataAsset? _weaponWrapper;
        private static LocalizedMessage? _weaponNameMsg;
        private static ViewOwnership? _weaponRows;
        private static bool _weaponViewFailed;
        private static bool _weaponArmamentMapped;

        private static readonly Dictionary<long, (ProjectileDataAsset Wrapper, ViewOwnership Rows)> ProjectileWrappers = new();
        private static readonly HashSet<long> ProjectileViewFailures = new();

        private static readonly Dictionary<long, RuneWrapperRecord> RuneWrappers = new();
        private static readonly HashSet<long> RuneWrapperFailures = new();

        private static readonly Dictionary<long, ActionWrapperRecord> ActionWrappers = new();
        private static readonly HashSet<long> ActionWrapperFailures = new();

        private static bool _resolverWaitLogged;
        private static bool _weaponTemplateWaitLogged;
        private static bool _actionTemplateWaitLogged;
        private static bool _parryTemplateWaitLogged;
        private static bool _runeTemplateWaitLogged;
        private static bool _projectileTemplateWaitLogged;

        private static IntPtr _orderMapPtr;
        private static int _orderRegisteredCount;
        private static bool _orderFailed;

        private sealed class RuneWrapperRecord
        {
            internal JadeRuneDescriptor Descriptor = null!;
            internal HeroRuneDataAsset? Wrapper;
            internal LocalizedMessage? NameMsg;
            internal readonly ViewOwnership Rows = new();
        }

        private sealed class ActionWrapperRecord
        {
            internal long ActionGuid;
            internal bool UsesRuneIcon;
            internal string IconVfxKey = "";
            internal MeleeAttackDataAsset? MeleeWrapper;
            internal ParryActionDataAsset? ParryWrapper;
            internal LocalizedMessage? NameMsg;
            internal readonly ViewOwnership Rows = new();

            internal AssetBase? AnyWrapper => (AssetBase?)MeleeWrapper ?? ParryWrapper;

            internal void ApplyIcon(Sprite? sprite)
            {
                if (sprite == null) return;
                if (MeleeWrapper != null) MeleeWrapper.Icon = sprite;
                if (ParryWrapper != null) ParryWrapper.Icon = sprite;
            }
        }

        private readonly record struct ActionViewDescriptor(
            long ActionGuid,
            string Key,
            string NameZh,
            string NameEn,
            bool UsesRuneIcon,
            string IconVfxKey,
            bool IsParry);

        private static readonly ActionViewDescriptor[] ActionDescriptors = BuildActionDescriptors();

        private static ActionViewDescriptor[] BuildActionDescriptors()
        {
            var r0 = JadeStaffPolicy.AllRuneDescriptors[0];
            var r1 = JadeStaffPolicy.AllRuneDescriptors[1];
            var r2 = JadeStaffPolicy.AllRuneDescriptors[2];

            return new[]
            {
                new ActionViewDescriptor(JadeStaffPolicy.ActionJadeB1Guid, JadeStaffPolicy.ClipJadeB1, "翡翠长棍 · 后1", "Jade Staff: B1", false, "", false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionJadeB2Guid, "jade_b2", "翡翠长棍 · 后2", "Jade Staff: B2", false, "", false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionJadeB2124Guid, "jade_b2124", "翡翠长棍 · 旋棍横扫", "Jade Staff: B2124 Spin", false, "", false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionJadeB2124KicksGuid, JadeStaffPolicy.ClipJadeB2124Kicks, "翡翠长棍 · 撑棍飞踢", "Jade Staff: Vault Kicks", false, "", false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionRunShadowKickGuid, "jade_run_shadow_kick", "暗影飞踢", "Shadow Kick", false, "", false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionRunFlowerGuid, JadeStaffPolicy.ClipRunFlower, "突刺续招", "Running Flurry", false, "", false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionRollTripGuid, "jade_roll_trip", "长棍低扫", "Edenian Trip", false, "", false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionQuickstepStrikeGuid, "jade_quickstep_strike", "反手疾棍", "Quickstep Strike", false, "", false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionChargeHoldGuid, "jade_charge_hold", "举棍蓄力", "Raise Staff", false, "", false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionChargeEarlyGuid, "jade_charge_early", "落棍", "Staff Drop", false, "", false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionChargeD2Guid, "jade_charge_d2", "蓄满重劈", "Charged Staff Drop", false, "", false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionPlungeSlamGuid, "jade_plunge_slam", "重棍坠击", "Plunge Slam", false, "", false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionParryGuid, "jade_db4", "引手招架", "Beckoning Parry", false, "", true),
                new ActionViewDescriptor(JadeStaffPolicy.ActionRiposteGuid, "jade_db4_counter", "招架反击", "Staff Riposte", false, "", false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionRazorRang1Guid, "jade_razorrang_1", r0.NameZh, r0.NameEn, true, r0.IconVfxKey, false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionRazorRang2Guid, "jade_razorrang_2", "翡翠回旋刃 · 连掷", "Razor-Rang: Chain Throw", true, r0.IconVfxKey, false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionRuneSpinningBoGuid, "jade_spinning_bo", r1.NameZh, r1.NameEn, true, r1.IconVfxKey, false),
                new ActionViewDescriptor(JadeStaffPolicy.ActionRuneStaffSlamGuid, "jade_staff_slam", r2.NameZh, r2.NameEn, true, r2.IconVfxKey, false),
            };
        }

        internal static void InstallDeferredTextHooks(HarmonyLib.Harmony harmony)
        {
            if (_textHooksInstalled || harmony == null) return;

            JadeStaffMod.PatchPostfix(
                harmony,
                typeof(HeroItemDataAsset),
                "GetName",
                Type.EmptyTypes,
                typeof(string),
                typeof(JadeStaffViews),
                nameof(AfterItemGetName));

            JadeStaffMod.PatchPostfix(
                harmony,
                typeof(HeroItemDataAsset),
                "GetDescription",
                Type.EmptyTypes,
                typeof(string),
                typeof(JadeStaffViews),
                nameof(AfterItemGetDescription));

            _textHooksInstalled = true;
            JadeStaffMod.Write("deferred text hooks installed (2/2)");
        }

        internal static void PumpViews(Frame? f)
        {
            try
            {
                EnsureProviderBound();

                var live = Releases.LiveStorage();
                Releases.Drain();
                if (!live.HasValue) return;

                bool registered = JadeStaffRegistry.IsRegistered;
                IntPtr regStorage = registered ? JadeStaffRegistry.SessionStorage : IntPtr.Zero;
                IntPtr regManager = registered ? JadeStaffRegistry.SessionManager : IntPtr.Zero;

                if (regStorage != live.Value)
                {
                    registered = false;
                    regStorage = IntPtr.Zero;
                }

                var resolver = Il2CppMoon.Forsaken.Core.AssetCtx;
                var manager = Il2CppMoon.Forsaken.Core.ResourceManager;

                if (_viewStorage != IntPtr.Zero &&
                    (!registered ||
                     regStorage != _viewStorage ||
                     resolver?.Pointer != _viewContext?.Pointer ||
                     manager?.Pointer != _viewManager))
                {
                    RetireAllViews();
                    Releases.Drain();
                }

                if (!registered || regStorage == IntPtr.Zero) return;

                var ctx = manager?.Pointer == regManager
                    ? _viewContext ?? resolver?.TryCast<RuntimeAssetResolutionContext>()
                    : null;
                if (ctx == null || ctx.m_assetByGuid == null || ctx.m_loadedWrappers == null || ctx.m_allAssets == null)
                {
                    if (!_resolverWaitLogged)
                    {
                        _resolverWaitLogged = true;
                        JadeStaffMod.Write("views waiting for RuntimeAssetResolutionContext");
                    }
                    return;
                }

                if (!JadeStaffRegistry.IsRegistered || JadeStaffRegistry.SessionStorage != regStorage)
                    return;

                _viewStorage = regStorage;
                _viewManager = regManager;
                _viewContext = ctx;

                // Ensure Unity GPU assets (icons, meshes) are materialized on the main thread when available.
                JadeStaffAssets.EnsureUnitySkinLoaded();

                if (_weaponWrapper == null && !_weaponViewFailed)
                    TryRegisterWeaponView(ctx, regStorage);

                if (_weaponWrapper != null && !_weaponArmamentMapped)
                    TryMapArmamentView();

                TryRegisterActionViews(ctx, regStorage);
                TryRegisterRuneViews(ctx, regStorage);

                if (JadeStaffRegistry.RegisteredProjectiles is { } projectiles &&
                    ProjectileWrappers.Count + ProjectileViewFailures.Count < projectiles.Count)
                    foreach (var item in projectiles)
                        if (!ProjectileWrappers.ContainsKey(item.Key) && !ProjectileViewFailures.Contains(item.Key))
                            TryRegisterProjectileView(ctx, regStorage, item.Key, item.Value);

                EnsureItemSortOrder();

                bool readyNow = _weaponWrapper != null && _weaponArmamentMapped;
                if (readyNow && !JadeStaffRegistry.WeaponViewReady)
                {
                    JadeStaffRegistry.WeaponViewReady = true;
                    JadeStaffMod.Write("JadeStaff views READY (weapon=true armament=true actions=" + ActionWrappers.Count +
                        "/" + JadeStaffRegistry.RegisteredActionCount + " runes=" + RuneWrappers.Count + "/3 projectiles=" + ProjectileWrappers.Count + "/2)");
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("views-pump", e);
            }
        }

        internal static void OnSkinChanged()
        {
            try
            {
                JadeStaffAssets.EnsureUnitySkinLoaded();
                var weaponIcon = JadeStaffAssets.WeaponIconSprite;

                if (_weaponWrapper != null && weaponIcon != null)
                {
                    _weaponWrapper.ItemIcon = weaponIcon;
                    _weaponWrapper.ItemTexture = weaponIcon;
                }

                foreach (var runeRec in RuneWrappers.Values)
                {
                    if (runeRec.Wrapper == null) continue;
                    var sprite = JadeStaffAssets.GetRuneIconSprite(runeRec.Descriptor.IconVfxKey);
                    if (sprite != null)
                    {
                        runeRec.Wrapper.ItemIcon = sprite;
                        runeRec.Wrapper.ItemTexture = sprite;
                    }
                }

                foreach (var rec in ActionWrappers.Values)
                {
                    var sprite = rec.UsesRuneIcon
                        ? JadeStaffAssets.GetRuneIconSprite(rec.IconVfxKey)
                        : weaponIcon;
                    rec.ApplyIcon(sprite);
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("views-skin-changed", e);
            }
        }

        internal static void Shutdown()
        {
            try
            {
                RetireAllViews();
                Releases.Finish();
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("views-shutdown", e);
            }
        }

        private static void EnsureProviderBound()
        {
            if (_providerBound) return;
            _providerBound = true;
            Releases.Bind(
                "JadeStaff",
                () => PumpViews(null),
                () => _viewStorage,
                () => _viewContext!,
                visit =>
                {
                    if (_weaponWrapper != null && _weaponRows != null)
                        visit(_weaponWrapper, _weaponRows.Insert);
                    foreach (var rec in RuneWrappers.Values)
                    {
                        if (rec.Wrapper != null)
                            visit(rec.Wrapper, rec.Rows.Insert);
                    }
                });
        }

        private static void RetireAllViews()
        {
            JadeStaffRegistry.WeaponViewReady = false;
            // Retire equipped instances before releasing animator poses. A rest-pose
            // update must never request particles for an old weapon in the new pool.
            JadeStaffWeaponVisual.ResetForWorldChange();
            JadeStaffAnimator.ResetForWorldChange();

            if (_weaponRows != null || _weaponWrapper != null || _weaponNameMsg != null)
            {
                var rows = _weaponRows ?? new ViewOwnership();
                var wrapper = _weaponWrapper;
                var nameMsg = _weaponNameMsg;
                Releases.Retire(rows, () =>
                {
                    if (wrapper != null) UnityObject.Destroy(wrapper);
                    if (nameMsg != null) UnityObject.Destroy(nameMsg);
                });
            }

            foreach (var rec in RuneWrappers.Values)
            {
                var wrapper = rec.Wrapper;
                var nameMsg = rec.NameMsg;
                Releases.Retire(rec.Rows, () =>
                {
                    if (wrapper != null) UnityObject.Destroy(wrapper);
                    if (nameMsg != null) UnityObject.Destroy(nameMsg);
                });
            }

            foreach (var rec in ProjectileWrappers.Values)
            {
                var wrapper = rec.Wrapper;
                Releases.Retire(rec.Rows, () =>
                {
                    if (wrapper != null) UnityObject.Destroy(wrapper);
                });
            }

            foreach (var rec in ActionWrappers.Values)
            {
                var wrapper = rec.AnyWrapper;
                var nameMsg = rec.NameMsg;
                Releases.Retire(rec.Rows, () =>
                {
                    if (wrapper != null) UnityObject.Destroy(wrapper);
                    if (nameMsg != null) UnityObject.Destroy(nameMsg);
                });
            }

            _weaponWrapper = null;
            _weaponNameMsg = null;
            _weaponRows = null;
            _weaponViewFailed = false;
            _weaponArmamentMapped = false;

            RuneWrappers.Clear();
            RuneWrapperFailures.Clear();

            ProjectileWrappers.Clear();
            ProjectileViewFailures.Clear();

            ActionWrappers.Clear();
            ActionWrapperFailures.Clear();

            _resolverWaitLogged = false;
            _weaponTemplateWaitLogged = false;
            _actionTemplateWaitLogged = false;
            _parryTemplateWaitLogged = false;
            _runeTemplateWaitLogged = false;
            _projectileTemplateWaitLogged = false;

            _orderRegisteredCount = 0;
            _orderFailed = false;

            _viewContext = null;
            _viewStorage = IntPtr.Zero;
            _viewManager = IntPtr.Zero;
        }

        private static void TryRegisterWeaponView(RuntimeAssetResolutionContext ctx, IntPtr expectedStorage)
        {
            var weaponData = JadeStaffRegistry.RegisteredWeaponItem;
            if (weaponData == null) return;

            long templateGuidRaw = JadeStaffRegistry.WeaponTemplateGuid != 0
                ? JadeStaffRegistry.WeaponTemplateGuid
                : JadeStaffPolicy.FallbackTemplateWeaponGuid;
            var templateGuid = MakeGuid(templateGuidRaw);
            if (!ctx.TryFindWrapperImpl(templateGuid, out var templateBase, true))
            {
                if (!_weaponTemplateWaitLogged)
                {
                    _weaponTemplateWaitLogged = true;
                    JadeStaffMod.Write("weapon VIEW waiting for template wrapper " + templateGuidRaw);
                }
                return;
            }

            WeaponStaticDataAsset? cloned = null;
            LocalizedMessage? nameMsg = null;
            var rows = new ViewOwnership();
            try
            {
                var templateWrapper = templateBase?.TryCast<WeaponStaticDataAsset>();
                if (templateWrapper == null || templateWrapper.AssetGuid.Value != templateGuidRaw)
                    throw new InvalidOperationException("weapon template wrapper type/GUID mismatch");

                var itemGuid = MakeGuid(JadeStaffPolicy.WeaponItemGuid);
                if (!Releases.CanInsert(ctx, itemGuid)) return;

                cloned = UnityObject.Instantiate(templateWrapper);
                if (cloned == null) throw new InvalidOperationException("WeaponStaticDataAsset Instantiate failed");
                cloned.AssetGuid = itemGuid;
                cloned.hideFlags = HideFlags.DontSave;
                cloned.Moveset = (WeaponStaticDataAsset.MovesetLabel)JadeStaffPolicy.MovesetLabelPolearm;
                cloned.name = JadeStaffMod.UseEnglishText
                    ? JadeStaffRegistry.WeaponDisplayNameEn
                    : JadeStaffRegistry.WeaponDisplayNameZh;

                nameMsg = CloneLocalizedMessage(
                    templateWrapper.ItemNameMsg,
                    "nrfw.jadestaff.weapon.Name",
                    JadeStaffRegistry.WeaponDisplayNameZh,
                    JadeStaffRegistry.WeaponDisplayNameEn);
                if (nameMsg != null) cloned.ItemNameMsg = nameMsg;

                var icon = JadeStaffAssets.WeaponIconSprite;
                if (icon != null)
                {
                    cloned.ItemIcon = icon;
                    cloned.ItemTexture = icon;
                }

                if (JadeStaffRegistry.SessionStorage != expectedStorage ||
                    Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                {
                    UnityObject.Destroy(cloned);
                    if (nameMsg != null) UnityObject.Destroy(nameMsg);
                    return;
                }

                ResolverViews.Insert(rows, ctx, itemGuid, weaponData, cloned);
                VerifyWrapperReadback(ctx, itemGuid, cloned, weaponData, "weapon");

                _weaponWrapper = cloned;
                _weaponNameMsg = nameMsg;
                _weaponRows = rows;
                JadeStaffMod.Write("weapon VIEW READY icon=" + (icon != null));
            }
            catch (Exception e)
            {
                _weaponViewFailed = true;
                JadeStaffMod.Write("WARN weapon VIEW failed: " + e.GetType().Name + ": " + e.Message);
                Releases.Retire(rows, () =>
                {
                    if (cloned != null) UnityObject.Destroy(cloned);
                    if (nameMsg != null) UnityObject.Destroy(nameMsg);
                });
            }
        }

        private static void TryMapArmamentView()
        {
            var viewFrame = ViewFrame.Active;
            if (viewFrame == null || viewFrame.IsDisposed) return;
            var viewsLookup = viewFrame.ArmamentViews.Item1?.ViewsLookup;
            if (viewsLookup == null) return;

            long templateArmGuid = JadeStaffRegistry.ArmamentTemplateGuid != 0
                ? JadeStaffRegistry.ArmamentTemplateGuid
                : JadeStaffPolicy.FallbackTemplateArmamentGuid;
            var templateArmRef = new AssetRefArmamentData { Id = MakeGuid(templateArmGuid) };
            if (!viewsLookup.TryGetValue(templateArmRef, out var templateArmView) || templateArmView == null)
                return;

            var customArmRef = new AssetRefArmamentData { Id = MakeGuid(JadeStaffPolicy.ArmamentGuid) };
            if (!viewsLookup.ContainsKey(customArmRef))
            {
                _weaponRows ??= new ViewOwnership();
                _weaponRows.Insert(
                    () => viewsLookup.Add(customArmRef, templateArmView),
                    () => viewsLookup.TryGetValue(customArmRef, out var cur) && cur?.Pointer == templateArmView.Pointer,
                    () => viewsLookup.Remove(customArmRef));
            }

            _weaponArmamentMapped = true;
            JadeStaffMod.Write("weapon ARMAMENT-VIEW mapped from template=" + templateArmGuid);
        }

        private static void TryRegisterActionViews(RuntimeAssetResolutionContext ctx, IntPtr expectedStorage)
        {
            var descriptors = ActionDescriptors;
            if (ActionWrappers.Count + ActionWrapperFailures.Count >= JadeStaffRegistry.RegisteredActionCount)
                return;

            LocalizedMessage? msgTemplate = ResolveLocalizedMsgTemplate(ctx);

            // Resolve MeleeAttackDataAsset template lazily if any melee action is still pending.
            MeleeAttackDataAsset? meleeTpl = null;
            bool needMelee = false;
            bool needParry = false;
            for (int i = 0; i < descriptors.Length; ++i)
            {
                var d = descriptors[i];
                if (!JadeStaffRegistry.TryGetRegisteredAction(d.ActionGuid, out _)) continue;
                if (ActionWrappers.ContainsKey(d.ActionGuid) || ActionWrapperFailures.Contains(d.ActionGuid))
                    continue;
                if (d.IsParry) needParry = true;
                else needMelee = true;
            }

            if (needMelee)
            {
                long actionTplGuidRaw = JadeStaffRegistry.ActionTemplateGuid != 0
                    ? JadeStaffRegistry.ActionTemplateGuid
                    : JadeStaffPolicy.TemplateMeleeActionGuid;
                if (ctx.TryFindWrapperImpl(MakeGuid(actionTplGuidRaw), out var tplBase, true))
                {
                    meleeTpl = tplBase?.TryCast<MeleeAttackDataAsset>();
                    if (meleeTpl == null)
                    {
                        for (int i = 0; i < descriptors.Length; ++i)
                            if (!descriptors[i].IsParry && JadeStaffRegistry.TryGetRegisteredAction(descriptors[i].ActionGuid, out _))
                                ActionWrapperFailures.Add(descriptors[i].ActionGuid);
                        JadeStaffMod.Write("WARN action template wrapper is not MeleeAttackDataAsset");
                    }
                }
                else if (!_actionTemplateWaitLogged)
                {
                    _actionTemplateWaitLogged = true;
                    JadeStaffMod.Write("action VIEW waiting for melee template wrapper " + actionTplGuidRaw);
                }
            }

            ParryActionDataAsset? parryTpl = null;
            if (needParry)
            {
                long parryTplGuidRaw = JadeStaffRegistry.ParryTemplateGuid != 0
                    ? JadeStaffRegistry.ParryTemplateGuid
                    : JadeStaffPolicy.TemplateParryActionGuid;
                if (ctx.TryFindWrapperImpl(MakeGuid(parryTplGuidRaw), out var parryBase, true))
                {
                    parryTpl = parryBase?.TryCast<ParryActionDataAsset>();
                    if (parryTpl == null)
                    {
                        ActionWrapperFailures.Add(JadeStaffPolicy.ActionParryGuid);
                        JadeStaffMod.Write("WARN parry template wrapper is not ParryActionDataAsset");
                    }
                }
                else if (!_parryTemplateWaitLogged)
                {
                    _parryTemplateWaitLogged = true;
                    JadeStaffMod.Write("parry VIEW waiting for ParryActionDataAsset template wrapper " + parryTplGuidRaw);
                }
            }

            foreach (var desc in descriptors)
            {
                if (ActionWrappers.ContainsKey(desc.ActionGuid) || ActionWrapperFailures.Contains(desc.ActionGuid))
                    continue;

                if (desc.IsParry && parryTpl == null) continue;
                if (!desc.IsParry && meleeTpl == null) continue;

                if (!JadeStaffRegistry.TryGetRegisteredAction(desc.ActionGuid, out var simAction) || simAction == null)
                    continue;

                var guid = MakeGuid(desc.ActionGuid);
                if (!Releases.CanInsert(ctx, guid)) continue;

                var rec = new ActionWrapperRecord
                {
                    ActionGuid = desc.ActionGuid,
                    UsesRuneIcon = desc.UsesRuneIcon,
                    IconVfxKey = desc.IconVfxKey,
                };

                try
                {
                    string title = JadeStaffMod.UseEnglishText ? desc.NameEn : desc.NameZh;
                    var sprite = desc.UsesRuneIcon
                        ? JadeStaffAssets.GetRuneIconSprite(desc.IconVfxKey)
                        : JadeStaffAssets.WeaponIconSprite;

                    LocalizedMessage? msg = msgTemplate != null
                        ? CloneLocalizedMessage(msgTemplate, "nrfw.jadestaff.action." + desc.Key, desc.NameZh, desc.NameEn)
                        : null;
                    rec.NameMsg = msg;

                    AssetBase clonedBase;
                    if (desc.IsParry)
                    {
                        var cloned = UnityObject.Instantiate(parryTpl!);
                        if (cloned == null) throw new InvalidOperationException("ParryActionDataAsset Instantiate failed");
                        rec.ParryWrapper = cloned;
                        cloned.AssetGuid = guid;
                        cloned.hideFlags = HideFlags.DontSave;
                        // Preserve ParryActionDataAsset.View so native parry sparks, deflect SFX, and hit-stop work while JadeStaffAnimator overrides bones.
                        cloned.name = title;
                        if (sprite != null) cloned.Icon = sprite;
                        if (msg != null)
                        {
                            var info = cloned.Info;
                            info.LocalizedLegacyName = msg;
                            info.NameString = title;
                            cloned.Info = info;
                        }
                        clonedBase = cloned;
                    }
                    else
                    {
                        var cloned = UnityObject.Instantiate(meleeTpl!);
                        if (cloned == null) throw new InvalidOperationException("MeleeAttackDataAsset Instantiate failed");
                        rec.MeleeWrapper = cloned;
                        cloned.AssetGuid = guid;
                        cloned.hideFlags = HideFlags.DontSave;
                        // The pool resolves ViewRef independently of View. Retaining the
                        // template reference spawns several copies with one doubleSlash key.
                        cloned.View = null;
                        cloned.ViewRef = default;
                        if (!cloned.ViewRef.IsEmpty || cloned.View != null)
                            throw new InvalidOperationException("melee template view still bound: " + desc.Key);
                        cloned.name = title;
                        if (sprite != null) cloned.Icon = sprite;
                        if (msg != null)
                        {
                            var info = cloned.Info;
                            info.LocalizedLegacyName = msg;
                            info.NameString = title;
                            cloned.Info = info;
                        }
                        clonedBase = cloned;
                    }

                    if (JadeStaffRegistry.SessionStorage != expectedStorage ||
                        Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                    {
                        UnityObject.Destroy(clonedBase);
                        if (msg != null) UnityObject.Destroy(msg);
                        return;
                    }

                    ResolverViews.Insert(rec.Rows, ctx, guid, simAction, clonedBase);
                    VerifyWrapperReadback(ctx, guid, clonedBase, simAction, "action-" + desc.Key);
                    ActionWrappers[desc.ActionGuid] = rec;
                }
                catch (Exception e)
                {
                    ActionWrapperFailures.Add(desc.ActionGuid);
                    JadeStaffMod.Write("WARN action VIEW failed (" + desc.Key + "): " + e.GetType().Name + ": " + e.Message);
                    Releases.Retire(rec.Rows, () =>
                    {
                        if (rec.AnyWrapper != null) UnityObject.Destroy(rec.AnyWrapper);
                        if (rec.NameMsg != null) UnityObject.Destroy(rec.NameMsg);
                    });
                }
            }
        }

        private static void TryRegisterRuneViews(RuntimeAssetResolutionContext ctx, IntPtr expectedStorage)
        {
            var descriptors = JadeStaffPolicy.AllRuneDescriptors;
            if (RuneWrappers.Count + RuneWrapperFailures.Count >= descriptors.Length)
                return;

            long templateGuidRaw = JadeStaffRegistry.RuneTemplateGuid != 0
                ? JadeStaffRegistry.RuneTemplateGuid
                : JadeStaffPolicy.TemplateRuneItemGuid;
            if (!ctx.TryFindWrapperImpl(MakeGuid(templateGuidRaw), out var templateBase, true))
            {
                if (!_runeTemplateWaitLogged)
                {
                    _runeTemplateWaitLogged = true;
                    JadeStaffMod.Write("rune VIEW waiting for template wrapper " + templateGuidRaw);
                }
                return;
            }

            var templateWrapper = templateBase?.TryCast<HeroRuneDataAsset>();
            if (templateWrapper == null || templateWrapper.AssetGuid.Value != templateGuidRaw)
            {
                foreach (var d in descriptors) RuneWrapperFailures.Add(d.RuneItemGuid);
                JadeStaffMod.Write("WARN rune template wrapper type/GUID mismatch");
                return;
            }

            LocalizedMessage? msgTpl = templateWrapper.ItemNameMsg ?? ResolveLocalizedMsgTemplate(ctx);

            for (int i = 0; i < descriptors.Length; ++i)
            {
                var desc = descriptors[i];
                if (RuneWrappers.ContainsKey(desc.RuneItemGuid) || RuneWrapperFailures.Contains(desc.RuneItemGuid))
                    continue;

                if (!JadeStaffRegistry.TryGetRegisteredRune(desc.RuneItemGuid, out var runeData) || runeData == null)
                    continue;

                var runeGuid = MakeGuid(desc.RuneItemGuid);
                if (!Releases.CanInsert(ctx, runeGuid)) continue;

                var rec = new RuneWrapperRecord { Descriptor = desc };
                try
                {
                    var cloned = UnityObject.Instantiate(templateWrapper);
                    if (cloned == null) throw new InvalidOperationException("HeroRuneDataAsset Instantiate failed");
                    rec.Wrapper = cloned;
                    cloned.AssetGuid = runeGuid;
                    cloned.hideFlags = HideFlags.DontSave;
                    cloned.name = JadeStaffMod.UseEnglishText ? desc.NameEn : desc.NameZh;

                    if (msgTpl != null)
                    {
                        var nameMsg = CloneLocalizedMessage(
                            msgTpl,
                            "nrfw.jadestaff.rune." + desc.SlotIndex + ".Name",
                            desc.NameZh,
                            desc.NameEn);
                        rec.NameMsg = nameMsg;
                        if (nameMsg != null) cloned.ItemNameMsg = nameMsg;
                    }

                    var icon = JadeStaffAssets.GetRuneIconSprite(desc.IconVfxKey);
                    if (icon != null)
                    {
                        cloned.ItemIcon = icon;
                        cloned.ItemTexture = icon;
                    }

                    if (JadeStaffRegistry.SessionStorage != expectedStorage ||
                        Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                    {
                        UnityObject.Destroy(cloned);
                        if (rec.NameMsg != null) UnityObject.Destroy(rec.NameMsg);
                        return;
                    }

                    ResolverViews.Insert(rec.Rows, ctx, runeGuid, runeData, cloned);
                    VerifyWrapperReadback(ctx, runeGuid, cloned, runeData, "rune-" + desc.SlotIndex);

                    RuneWrappers[desc.RuneItemGuid] = rec;
                    JadeStaffMod.Write("rune VIEW READY slot=" + desc.SlotIndex + " name=" + desc.NameEn + " icon=" + (icon != null));
                }
                catch (Exception e)
                {
                    RuneWrapperFailures.Add(desc.RuneItemGuid);
                    JadeStaffMod.Write("WARN rune VIEW failed (slot=" + desc.SlotIndex + "): " + e.GetType().Name + ": " + e.Message);
                    Releases.Retire(rec.Rows, () =>
                    {
                        if (rec.Wrapper != null) UnityObject.Destroy(rec.Wrapper);
                        if (rec.NameMsg != null) UnityObject.Destroy(rec.NameMsg);
                    });
                }
            }
        }

        private static void TryRegisterProjectileView(RuntimeAssetResolutionContext ctx, IntPtr expectedStorage,
            long projectileGuid, ProjectileData projData)
        {
            long templateGuidRaw = JadeStaffRegistry.ProjectileTemplateGuid != 0
                ? JadeStaffRegistry.ProjectileTemplateGuid
                : JadeStaffPolicy.ThrowAxeProjectileTemplateGuid;
            if (!ctx.TryFindWrapperImpl(MakeGuid(templateGuidRaw), out var templateBase, true))
            {
                if (!_projectileTemplateWaitLogged)
                {
                    _projectileTemplateWaitLogged = true;
                    JadeStaffMod.Write("projectile VIEW waiting for template wrapper " + templateGuidRaw);
                }
                return;
            }

            ProjectileDataAsset? cloned = null;
            var rows = new ViewOwnership();
            try
            {
                var templateWrapper = templateBase?.TryCast<ProjectileDataAsset>();
                if (templateWrapper == null || templateWrapper.AssetGuid.Value != templateGuidRaw)
                    throw new InvalidOperationException("projectile template wrapper type/GUID mismatch");

                var projGuid = MakeGuid(projectileGuid);
                if (!Releases.CanInsert(ctx, projGuid)) return;

                cloned = UnityObject.Instantiate(templateWrapper);
                if (cloned == null) throw new InvalidOperationException("ProjectileDataAsset Instantiate failed");
                cloned.AssetGuid = projGuid;
                cloned.hideFlags = HideFlags.DontSave;
                cloned.name = projectileGuid == JadeStaffPolicy.RazorRangSecondProjectileGuid
                    ? "NRFW_JadeRazorRangSecondProjectile" : "NRFW_JadeRazorRangProjectile";

                if (JadeStaffRegistry.SessionStorage != expectedStorage ||
                    Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                {
                    UnityObject.Destroy(cloned);
                    return;
                }

                ResolverViews.Insert(rows, ctx, projGuid, projData, cloned);
                VerifyWrapperReadback(ctx, projGuid, cloned, projData, "projectile");

                ProjectileWrappers.Add(projectileGuid, (cloned, rows));
                JadeStaffMod.Write("projectile VIEW READY guid=0x" + projectileGuid.ToString("X16"));
            }
            catch (Exception e)
            {
                ProjectileViewFailures.Add(projectileGuid);
                JadeStaffMod.Write("WARN projectile VIEW failed: " + e.GetType().Name + ": " + e.Message);
                Releases.Retire(rows, () =>
                {
                    if (cloned != null) UnityObject.Destroy(cloned);
                });
            }
        }

        // Backfills InventoryHelper.s_hierarchicalItemTypeMap using template sort indices so vendor/bag
        // sorters never throw KeyNotFoundException on custom JadeStaff items (weapon + all 3 runes).
        private static void EnsureItemSortOrder()
        {
            if (_orderFailed) return;
            int expected = (_weaponWrapper != null ? 1 : 0) + RuneWrappers.Count;
            if (expected == 0) return;

            try
            {
                var map = InventoryHelper.s_hierarchicalItemTypeMap;
                if (map == null || (map.Pointer == _orderMapPtr && _orderRegisteredCount == expected))
                    return;

                int added = 0;
                if (_weaponWrapper != null)
                {
                    long tmpl = JadeStaffRegistry.WeaponTemplateGuid != 0
                        ? JadeStaffRegistry.WeaponTemplateGuid
                        : JadeStaffPolicy.FallbackTemplateWeaponGuid;
                    added += AddItemOrder(map, JadeStaffPolicy.WeaponItemGuid, tmpl);
                }

                if (RuneWrappers.Count > 0)
                {
                    long tmpl = JadeStaffRegistry.RuneTemplateGuid != 0
                        ? JadeStaffRegistry.RuneTemplateGuid
                        : JadeStaffPolicy.TemplateRuneItemGuid;
                    foreach (long runeGuid in RuneWrappers.Keys)
                        added += AddItemOrder(map, runeGuid, tmpl);
                }

                _orderMapPtr = map.Pointer;
                _orderRegisteredCount = expected;
                if (added > 0)
                    JadeStaffMod.Write("item sort order backfilled: added=" + added + " mapEntries=" + map.Count);
            }
            catch (Exception e)
            {
                _orderFailed = true;
                JadeStaffMod.Write("WARN item sort order failed: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static LocalizedMessage? ResolveLocalizedMsgTemplate(RuntimeAssetResolutionContext ctx)
        {
            if (_weaponWrapper?.ItemNameMsg != null)
                return _weaponWrapper.ItemNameMsg;

            long weaponTplGuid = JadeStaffRegistry.WeaponTemplateGuid != 0
                ? JadeStaffRegistry.WeaponTemplateGuid
                : JadeStaffPolicy.FallbackTemplateWeaponGuid;
            if (ctx.TryFindWrapperImpl(MakeGuid(weaponTplGuid), out var wBase, true))
                return wBase?.TryCast<HeroItemDataAsset>()?.ItemNameMsg;

            return null;
        }

        private static int AddItemOrder(
            Il2CppSystem.Collections.Generic.Dictionary<AssetRefHeroItemData, int> map,
            long customItemGuid,
            long templateItemGuid)
        {
            var key = new AssetRefHeroItemData { Id = MakeGuid(customItemGuid) };
            if (map.ContainsKey(key)) return 0;
            var tmplKey = new AssetRefHeroItemData { Id = MakeGuid(templateItemGuid) };
            int order = map.TryGetValue(tmplKey, out int tmplOrder) ? tmplOrder : map.Count;
            map[key] = order;
            return 1;
        }

        private static LocalizedMessage? CloneLocalizedMessage(
            LocalizedMessage? template,
            string id,
            string textZh,
            string textEn)
        {
            if (template == null) return null;
            var msg = UnityObject.Instantiate(template);
            if (msg == null) throw new InvalidOperationException("LocalizedMessage Instantiate failed");
            msg.hideFlags = HideFlags.DontSave;
            string zh = JadeStaffMod.UseEnglishText ? textEn : textZh;
            msg.Id = id;
            msg.English = textEn;
            msg.SimplifiedChinese = zh;
            msg.TraditionalChinese = zh;
            msg.French = textEn;
            msg.Italian = textEn;
            msg.German = textEn;
            msg.Spanish = textEn;
            msg.BrazilianPortuguese = textEn;
            msg.Korean = textEn;
            msg.Russian = textEn;
            msg.Japanese = textEn;
            msg.Polish = textEn;
            return msg;
        }

        private static void VerifyWrapperReadback(
            RuntimeAssetResolutionContext ctx,
            AssetGuid guid,
            AssetBase wrapper,
            AssetObject asset,
            string label)
        {
            if (!ctx.TryFindWrapperImpl(guid, out var found, false) ||
                found?.Pointer != wrapper.Pointer ||
                found.AssetGuid.Value != guid.Value ||
                !ctx.m_assetByGuid.TryGetValue(guid, out var data) ||
                data?.Pointer != asset.Pointer ||
                found.AssetObject?.Pointer != asset.Pointer)
            {
                throw new InvalidOperationException(label + " wrapper readback verification failed");
            }
        }

        private static void AfterItemGetName(HeroItemDataAsset __instance, ref string __result)
        {
            if (!JadeStaffMod.IsEnabled || __instance == null) return;
            try
            {
                long guid = __instance.AssetGuid.Value;
                if (JadeStaffPolicy.IsJadeStaffWeaponGuid(guid))
                {
                    __result = JadeStaffMod.UseEnglishText
                        ? JadeStaffRegistry.WeaponDisplayNameEn
                        : JadeStaffRegistry.WeaponDisplayNameZh;
                }
                else if (JadeStaffPolicy.TryGetRuneDescriptor(guid, out var runeDesc))
                {
                    __result = JadeStaffMod.UseEnglishText ? runeDesc.NameEn : runeDesc.NameZh;
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("GetName", e);
            }
        }

        private static void AfterItemGetDescription(HeroItemDataAsset __instance, ref string __result)
        {
            if (!JadeStaffMod.IsEnabled || __instance == null) return;
            try
            {
                long guid = __instance.AssetGuid.Value;
                if (JadeStaffPolicy.IsJadeStaffWeaponGuid(guid))
                {
                    __result = JadeStaffMod.UseEnglishText
                        ? JadeStaffRegistry.WeaponDescriptionEn
                        : JadeStaffRegistry.WeaponDescriptionZh;
                }
                else if (JadeStaffPolicy.TryGetRuneDescriptor(guid, out var runeDesc))
                {
                    __result = JadeStaffMod.UseEnglishText ? runeDesc.DescEn : runeDesc.DescZh;
                }
            }
            catch (Exception e)
            {
                JadeStaffMod.ReportError("GetDescription", e);
            }
        }

        private static AssetGuid MakeGuid(long value) => new() { Value = value };
    }
}
