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
    // Main-thread asset wrapper & UI registration for NRFW Jade Staff:
    // - WeaponStaticDataAsset (Jade Bo Staff)
    // - ArmamentViews mapping (RuntimeArmamentView)
    // - 4 custom MeleeAttackDataAsset wrappers (B2, B2124, Razor-Rang 1 & 2)
    // - HeroRuneDataAsset (Razor-Rang Rune)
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

        private static HeroRuneDataAsset? _runeWrapper;
        private static LocalizedMessage? _runeNameMsg;
        private static ViewOwnership? _runeRows;
        private static bool _runeViewFailed;

        private static ProjectileDataAsset? _projectileWrapper;
        private static ViewOwnership? _projectileRows;
        private static bool _projectileViewFailed;

        private static readonly Dictionary<long, ActionWrapperRecord> ActionWrappers = new();
        private static readonly HashSet<long> ActionWrapperFailures = new();

        private static bool _resolverWaitLogged;
        private static bool _weaponTemplateWaitLogged;
        private static bool _actionTemplateWaitLogged;
        private static bool _runeTemplateWaitLogged;
        private static bool _projectileTemplateWaitLogged;

        private static IntPtr _orderMapPtr;
        private static int _orderRegisteredCount;
        private static bool _orderFailed;

        private sealed class ActionWrapperRecord
        {
            internal long ActionGuid;
            internal MeleeAttackDataAsset? Wrapper;
            internal LocalizedMessage? NameMsg;
            internal bool UsesRuneIcon;
            internal readonly ViewOwnership Rows = new();
        }

        private readonly record struct ActionViewDescriptor(
            long ActionGuid,
            string Key,
            string NameZh,
            string NameEn,
            bool UsesRuneIcon);

        private static ActionViewDescriptor[] GetActionDescriptors() => new[]
        {
            new ActionViewDescriptor(JadeStaffPolicy.ActionJadeB2Guid, "jade_b2", "翡翠长棍 · 后2", "Jade Staff: B2", UsesRuneIcon: false),
            new ActionViewDescriptor(JadeStaffPolicy.ActionJadeB2124Guid, "jade_b2124", "翡翠长棍 · 旋棍跃击", "Jade Staff: B2124", UsesRuneIcon: false),
            new ActionViewDescriptor(JadeStaffPolicy.ActionRazorRang1Guid, "jade_razorrang_1", JadeStaffRegistry.RuneDisplayNameZh, JadeStaffRegistry.RuneDisplayNameEn, UsesRuneIcon: true),
            new ActionViewDescriptor(JadeStaffPolicy.ActionRazorRang2Guid, "jade_razorrang_2", "翡翠飞镖 · 连掷", "Razor-Rang: Chain Throw", UsesRuneIcon: true),
        };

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

                if (_runeWrapper == null && !_runeViewFailed)
                    TryRegisterRuneView(ctx, regStorage);

                if (_projectileWrapper == null && !_projectileViewFailed)
                    TryRegisterProjectileView(ctx, regStorage);

                EnsureItemSortOrder();

                bool readyNow = _weaponWrapper != null && _weaponArmamentMapped;
                if (readyNow && !JadeStaffRegistry.WeaponViewReady)
                {
                    JadeStaffRegistry.WeaponViewReady = true;
                    JadeStaffMod.Write("JadeStaff views READY (weapon=true armament=true actions=" + ActionWrappers.Count +
                        " rune=" + (_runeWrapper != null) + " projectile=" + (_projectileWrapper != null) + ")");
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
                var runeIcon = JadeStaffAssets.RuneIconSprite;

                if (_weaponWrapper != null && weaponIcon != null)
                {
                    _weaponWrapper.ItemIcon = weaponIcon;
                    _weaponWrapper.ItemTexture = weaponIcon;
                }

                if (_runeWrapper != null && runeIcon != null)
                {
                    _runeWrapper.ItemIcon = runeIcon;
                    _runeWrapper.ItemTexture = runeIcon;
                }

                foreach (var rec in ActionWrappers.Values)
                {
                    if (rec.Wrapper == null) continue;
                    var sprite = rec.UsesRuneIcon ? runeIcon : weaponIcon;
                    if (sprite != null)
                        rec.Wrapper.Icon = sprite;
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
                    if (_runeWrapper != null && _runeRows != null)
                        visit(_runeWrapper, _runeRows.Insert);
                });
        }

        private static void RetireAllViews()
        {
            JadeStaffRegistry.WeaponViewReady = false;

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

            if (_runeRows != null || _runeWrapper != null || _runeNameMsg != null)
            {
                var rows = _runeRows ?? new ViewOwnership();
                var wrapper = _runeWrapper;
                var nameMsg = _runeNameMsg;
                Releases.Retire(rows, () =>
                {
                    if (wrapper != null) UnityObject.Destroy(wrapper);
                    if (nameMsg != null) UnityObject.Destroy(nameMsg);
                });
            }

            if (_projectileRows != null || _projectileWrapper != null)
            {
                var rows = _projectileRows ?? new ViewOwnership();
                var wrapper = _projectileWrapper;
                Releases.Retire(rows, () =>
                {
                    if (wrapper != null) UnityObject.Destroy(wrapper);
                });
            }

            foreach (var rec in ActionWrappers.Values)
            {
                var wrapper = rec.Wrapper;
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

            _runeWrapper = null;
            _runeNameMsg = null;
            _runeRows = null;
            _runeViewFailed = false;

            _projectileWrapper = null;
            _projectileRows = null;
            _projectileViewFailed = false;

            ActionWrappers.Clear();
            ActionWrapperFailures.Clear();

            _resolverWaitLogged = false;
            _weaponTemplateWaitLogged = false;
            _actionTemplateWaitLogged = false;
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
            var descriptors = GetActionDescriptors();
            if (ActionWrappers.Count + ActionWrapperFailures.Count >= descriptors.Length)
                return;

            long actionTplGuidRaw = JadeStaffRegistry.ActionTemplateGuid != 0
                ? JadeStaffRegistry.ActionTemplateGuid
                : JadeStaffPolicy.TemplateMeleeActionGuid;
            if (!ctx.TryFindWrapperImpl(MakeGuid(actionTplGuidRaw), out var tplBase, true))
            {
                if (!_actionTemplateWaitLogged)
                {
                    _actionTemplateWaitLogged = true;
                    JadeStaffMod.Write("action VIEW waiting for template wrapper " + actionTplGuidRaw);
                }
                return;
            }

            var actionTpl = tplBase?.TryCast<MeleeAttackDataAsset>();
            if (actionTpl == null)
            {
                foreach (var d in descriptors) ActionWrapperFailures.Add(d.ActionGuid);
                JadeStaffMod.Write("WARN action template wrapper is not MeleeAttackDataAsset");
                return;
            }

            LocalizedMessage? msgTemplate = _weaponWrapper?.ItemNameMsg;
            if (msgTemplate == null)
            {
                long weaponTplGuid = JadeStaffRegistry.WeaponTemplateGuid != 0
                    ? JadeStaffRegistry.WeaponTemplateGuid
                    : JadeStaffPolicy.FallbackTemplateWeaponGuid;
                if (ctx.TryFindWrapperImpl(MakeGuid(weaponTplGuid), out var wBase, true))
                    msgTemplate = wBase?.TryCast<HeroItemDataAsset>()?.ItemNameMsg;
            }

            foreach (var desc in descriptors)
            {
                if (ActionWrappers.ContainsKey(desc.ActionGuid) || ActionWrapperFailures.Contains(desc.ActionGuid))
                    continue;

                if (!JadeStaffRegistry.TryGetRegisteredAction(desc.ActionGuid, out var simAction) || simAction == null)
                    continue;

                var guid = MakeGuid(desc.ActionGuid);
                if (!Releases.CanInsert(ctx, guid)) continue;

                var rec = new ActionWrapperRecord
                {
                    ActionGuid = desc.ActionGuid,
                    UsesRuneIcon = desc.UsesRuneIcon,
                };

                try
                {
                    var cloned = UnityObject.Instantiate(actionTpl);
                    if (cloned == null) throw new InvalidOperationException("MeleeAttackDataAsset Instantiate failed");
                    rec.Wrapper = cloned;
                    cloned.AssetGuid = guid;
                    cloned.hideFlags = HideFlags.DontSave;
                    cloned.View = null;

                    string title = JadeStaffMod.UseEnglishText ? desc.NameEn : desc.NameZh;
                    cloned.name = title;

                    var sprite = desc.UsesRuneIcon ? JadeStaffAssets.RuneIconSprite : JadeStaffAssets.WeaponIconSprite;
                    if (sprite != null)
                        cloned.Icon = sprite;

                    if (msgTemplate != null)
                    {
                        var msg = CloneLocalizedMessage(msgTemplate, "nrfw.jadestaff.action." + desc.Key, desc.NameZh, desc.NameEn);
                        rec.NameMsg = msg;
                        var info = cloned.Info;
                        info.LocalizedLegacyName = msg;
                        info.NameString = title;
                        cloned.Info = info;
                    }

                    if (JadeStaffRegistry.SessionStorage != expectedStorage ||
                        Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                    {
                        UnityObject.Destroy(cloned);
                        if (rec.NameMsg != null) UnityObject.Destroy(rec.NameMsg);
                        return;
                    }

                    ResolverViews.Insert(rec.Rows, ctx, guid, simAction, cloned);
                    VerifyWrapperReadback(ctx, guid, cloned, simAction, "action-" + desc.Key);
                    ActionWrappers[desc.ActionGuid] = rec;
                }
                catch (Exception e)
                {
                    ActionWrapperFailures.Add(desc.ActionGuid);
                    JadeStaffMod.Write("WARN action VIEW failed (" + desc.Key + "): " + e.GetType().Name + ": " + e.Message);
                    Releases.Retire(rec.Rows, () =>
                    {
                        if (rec.Wrapper != null) UnityObject.Destroy(rec.Wrapper);
                        if (rec.NameMsg != null) UnityObject.Destroy(rec.NameMsg);
                    });
                }
            }
        }

        private static void TryRegisterRuneView(RuntimeAssetResolutionContext ctx, IntPtr expectedStorage)
        {
            var runeData = JadeStaffRegistry.RegisteredRuneItem;
            if (runeData == null) return;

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

            HeroRuneDataAsset? cloned = null;
            LocalizedMessage? nameMsg = null;
            var rows = new ViewOwnership();
            try
            {
                var templateWrapper = templateBase?.TryCast<HeroRuneDataAsset>();
                if (templateWrapper == null || templateWrapper.AssetGuid.Value != templateGuidRaw)
                    throw new InvalidOperationException("rune template wrapper type/GUID mismatch");

                var runeGuid = MakeGuid(JadeStaffPolicy.RazorRangRuneItemGuid);
                if (!Releases.CanInsert(ctx, runeGuid)) return;

                cloned = UnityObject.Instantiate(templateWrapper);
                if (cloned == null) throw new InvalidOperationException("HeroRuneDataAsset Instantiate failed");
                cloned.AssetGuid = runeGuid;
                cloned.hideFlags = HideFlags.DontSave;
                cloned.name = JadeStaffMod.UseEnglishText
                    ? JadeStaffRegistry.RuneDisplayNameEn
                    : JadeStaffRegistry.RuneDisplayNameZh;

                LocalizedMessage? msgTpl = templateWrapper.ItemNameMsg ?? _weaponWrapper?.ItemNameMsg;
                if (msgTpl != null)
                {
                    nameMsg = CloneLocalizedMessage(
                        msgTpl,
                        "nrfw.jadestaff.rune.razorrang.Name",
                        JadeStaffRegistry.RuneDisplayNameZh,
                        JadeStaffRegistry.RuneDisplayNameEn);
                    if (nameMsg != null) cloned.ItemNameMsg = nameMsg;
                }

                var icon = JadeStaffAssets.RuneIconSprite;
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

                ResolverViews.Insert(rows, ctx, runeGuid, runeData, cloned);
                VerifyWrapperReadback(ctx, runeGuid, cloned, runeData, "rune");

                _runeWrapper = cloned;
                _runeNameMsg = nameMsg;
                _runeRows = rows;
                JadeStaffMod.Write("rune VIEW READY icon=" + (icon != null));
            }
            catch (Exception e)
            {
                _runeViewFailed = true;
                JadeStaffMod.Write("WARN rune VIEW failed: " + e.GetType().Name + ": " + e.Message);
                Releases.Retire(rows, () =>
                {
                    if (cloned != null) UnityObject.Destroy(cloned);
                    if (nameMsg != null) UnityObject.Destroy(nameMsg);
                });
            }
        }

        private static void TryRegisterProjectileView(RuntimeAssetResolutionContext ctx, IntPtr expectedStorage)
        {
            var projData = JadeStaffRegistry.RegisteredProjectile;
            if (projData == null) return;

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

                var projGuid = MakeGuid(JadeStaffPolicy.RazorRangProjectileGuid);
                if (!Releases.CanInsert(ctx, projGuid)) return;

                cloned = UnityObject.Instantiate(templateWrapper);
                if (cloned == null) throw new InvalidOperationException("ProjectileDataAsset Instantiate failed");
                cloned.AssetGuid = projGuid;
                cloned.hideFlags = HideFlags.DontSave;
                cloned.name = "NRFW_JadeRazorRangProjectile";

                if (JadeStaffRegistry.SessionStorage != expectedStorage ||
                    Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                {
                    UnityObject.Destroy(cloned);
                    return;
                }

                ResolverViews.Insert(rows, ctx, projGuid, projData, cloned);
                VerifyWrapperReadback(ctx, projGuid, cloned, projData, "projectile");

                _projectileWrapper = cloned;
                _projectileRows = rows;
                JadeStaffMod.Write("projectile VIEW READY");
            }
            catch (Exception e)
            {
                _projectileViewFailed = true;
                JadeStaffMod.Write("WARN projectile VIEW failed: " + e.GetType().Name + ": " + e.Message);
                Releases.Retire(rows, () =>
                {
                    if (cloned != null) UnityObject.Destroy(cloned);
                });
            }
        }

        // Backfills InventoryHelper.s_hierarchicalItemTypeMap using template sort indices so vendor/bag
        // sorters never throw KeyNotFoundException on custom JadeStaff items.
        private static void EnsureItemSortOrder()
        {
            if (_orderFailed) return;
            int expected = (_weaponWrapper != null ? 1 : 0) + (_runeWrapper != null ? 1 : 0);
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

                if (_runeWrapper != null)
                {
                    long tmpl = JadeStaffRegistry.RuneTemplateGuid != 0
                        ? JadeStaffRegistry.RuneTemplateGuid
                        : JadeStaffPolicy.TemplateRuneItemGuid;
                    added += AddItemOrder(map, JadeStaffPolicy.RazorRangRuneItemGuid, tmpl);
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
                else if (JadeStaffPolicy.IsJadeRuneItemGuid(guid))
                {
                    __result = JadeStaffMod.UseEnglishText
                        ? JadeStaffRegistry.RuneDisplayNameEn
                        : JadeStaffRegistry.RuneDisplayNameZh;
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
                else if (JadeStaffPolicy.IsJadeRuneItemGuid(guid))
                {
                    __result = JadeStaffMod.UseEnglishText
                        ? JadeStaffRegistry.RuneDescriptionEn
                        : JadeStaffRegistry.RuneDescriptionZh;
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
