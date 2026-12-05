using Nrfw;
using System;
using System.Collections.Generic;
using System.IO;
using Il2Cpp;
using Il2Cppframeworks.armaments;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Forsaken.Effects;
using Il2CppMoon.Pooling;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace NRFWWeapons
{
    public sealed partial class WeaponsMod
    {
        private static readonly ResolverViews Releases = new(e => ReportError("resolver-release", e));
        private static RuntimeAssetResolutionContext _viewContext;
        private static WeaponSession _viewSession;
        private static readonly Dictionary<long, WeaponViewRecord> WeaponViews = new();
        private static readonly Dictionary<long, ClonedWrapperRecord> SupportingWrappers = new();
        private static readonly HashSet<long> WeaponViewFailures = new();
        private static readonly HashSet<long> SupportingWrapperFailures = new();
        private static readonly HashSet<long> TemplateWaitLogged = new();
        private static readonly Dictionary<IntPtr, NunchakuViewWhipState> NunchakuWhipStates = new();
        private static readonly Dictionary<long, (Texture2D Texture, Sprite Sprite)> EmbeddedIcons = new();
        private static IntPtr _orderMapPtr;
        private static int _orderRegisteredCount;
        private static bool _orderFailed;
        private static bool _nunchakuViewMatchedLogged;

        private sealed class WeaponViewRecord
        {
            internal RegisteredWeapon Weapon;
            internal WeaponStaticDataAsset Wrapper;
            internal LocalizedMessage NameMsg;
            internal readonly ViewOwnership Rows = new();
        }

        private sealed class ClonedWrapperRecord
        {
            internal AssetObject Data;
            internal AssetBase Wrapper;
            internal readonly ViewOwnership Rows = new();
        }

        private sealed class NunchakuHandState
        {
            internal Transform Root;
            internal Transform Rig;
            internal Transform TrailStart;
            internal Transform TrailEnd;
            internal Transform HeatTrailEnd;
            internal Vector3 PrevWorldPos;
            internal bool HasPrevPos;
            internal float PitchDeg;
            internal float RollDeg;
            internal bool HiddenForThrow;
            internal bool HadThrowGlow;
            internal MeshRenderer RigidRenderer;
            internal NunchakuSoftChainRig SoftChain;
        }

        private sealed class NunchakuViewWhipState
        {
            internal NunchakuHandState Right;
            internal NunchakuHandState Left;
            internal bool BluntSynced;
        }

        private static void RetireWeaponViews()
        {
            foreach (var rec in WeaponViews.Values)
            {
                rec.Weapon.ViewReady = false;
                rec.Weapon.ArmamentViewMapped = false;
                QueueRelease(rec);
            }

            foreach (var sup in SupportingWrappers.Values)
            {
                Releases.Retire(sup.Rows, () =>
                {
                    if (sup.Wrapper != null) UnityObject.Destroy(sup.Wrapper);
                });
            }

            RetireDualThrowViews();

            Write("resolver retire views=" + WeaponViews.Count + " allAssets=0");
            WeaponViews.Clear();
            SupportingWrappers.Clear();
            WeaponViewFailures.Clear();
            SupportingWrapperFailures.Clear();
            TemplateWaitLogged.Clear();
            DisposeAllNunchakuSoftChains(clearMeshCache: true);
            _nunchakuViewMatchedLogged = false;
            _orderRegisteredCount = 0;
            _viewContext = null;
            _viewSession = null;
        }

        private static void QueueRelease(WeaponViewRecord rec) => Releases.Retire(rec.Rows, () =>
        {
            if (rec.Wrapper != null) UnityObject.Destroy(rec.Wrapper);
            if (rec.NameMsg != null) UnityObject.Destroy(rec.NameMsg);
        });

        private static void PumpWeaponViews()
        {
            try
            {
                var session = _session;
                var live = Releases.LiveStorage();
                Releases.Drain();
                if (!live.HasValue) return;
                if (session != null && session.Storage != live.Value) session = null;
                if (session == null && _viewSession == null) return;

                var resolver = Il2CppMoon.Forsaken.Core.AssetCtx;
                var manager = Il2CppMoon.Forsaken.Core.ResourceManager;
                if (_viewSession != null && (session != _viewSession ||
                    resolver?.Pointer != _viewContext?.Pointer ||
                    manager?.Pointer != _viewSession.Manager))
                {
                    RetireWeaponViews();
                    Releases.Drain();
                }

                if (session == null || (session.Weapons.Count == 0 && session.DualThrowRune == null)) return;

                var ctx = manager?.Pointer == session.Manager
                    ? _viewContext ?? resolver?.TryCast<RuntimeAssetResolutionContext>()
                    : null;
                if (ctx == null || ctx.m_assetByGuid == null || ctx.m_loadedWrappers == null || ctx.m_allAssets == null)
                {
                    if (!session.ViewContextWaitLogged)
                    {
                        session.ViewContextWaitLogged = true;
                        Write("weapons VIEW waiting for runtime resolver");
                    }
                    return;
                }

                if (_session != session) return;
                _viewSession = session;
                _viewContext = ctx;

                foreach (var reg in session.Weapons.Values)
                {
                    long id = reg.Spec.ItemGuid;
                    if (!reg.ViewReady && !WeaponViewFailures.Contains(id))
                    {
                        if (_session != session || Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer) return;
                        TryRegisterWeaponView(ctx, reg, session);
                    }
                    if (reg.ViewReady && !reg.ArmamentViewMapped)
                    {
                        TryMapArmamentView(reg);
                    }
                }

                PumpNunchakuActionWrappers(ctx, session);
                PumpDualThrowViews(ctx, session);
                EnsureItemSortOrder();
            }
            catch (Exception e)
            {
                ReportError("view-pump", e);
            }
        }

        private static void TryRegisterWeaponView(RuntimeAssetResolutionContext ctx, RegisteredWeapon reg, WeaponSession session)
        {
            var spec = reg.Spec;
            var templateGuid = MakeGuid(spec.TemplateWeaponGuid);
            if (!ctx.TryFindWrapperImpl(templateGuid, out var templateBase, true))
            {
                if (TemplateWaitLogged.Add(spec.TemplateWeaponGuid))
                    Write("weapon " + spec.Key + " VIEW waiting for template wrapper " + spec.TemplateWeaponGuid);
                return;
            }

            WeaponStaticDataAsset cloned = null;
            LocalizedMessage nameMsg = null;
            var rec = new WeaponViewRecord { Weapon = reg };
            try
            {
                var templateWrapper = templateBase?.TryCast<WeaponStaticDataAsset>();
                if (templateWrapper == null || templateWrapper.AssetGuid.Value != spec.TemplateWeaponGuid)
                    throw new InvalidOperationException("template wrapper type/GUID mismatch");

                var itemGuid = MakeGuid(spec.ItemGuid);
                if (!Releases.CanInsert(ctx, itemGuid)) return;
                rec.Wrapper = cloned = UnityObject.Instantiate(templateWrapper);
                if (cloned == null) throw new InvalidOperationException("WeaponStaticDataAsset clone failed");
                cloned.AssetGuid = itemGuid;
                cloned.hideFlags = HideFlags.DontSave;
                cloned.Moveset = (WeaponStaticDataAsset.MovesetLabel)spec.MovesetLabel;
                cloned.name = _englishText ? spec.NameEn : spec.NameZh;

                if (_useCustomPrefabs && (spec.PrefabGuidData1 != 0 || spec.PrefabGuidData2 != 0))
                {
                    var prefabGuid = new SerializableGuid(spec.PrefabGuidData1, spec.PrefabGuidData2);
                    cloned.PrefabRef = new PooledPrefabRef { Guid = prefabGuid };
                }

                rec.NameMsg = nameMsg = CloneWeaponNameMsg(templateWrapper, spec);
                if (nameMsg != null) cloned.ItemNameMsg = nameMsg;
                TryApplyEmbeddedIcon(cloned, spec);

                if (_session != session || Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                {
                    UnityObject.Destroy(cloned);
                    if (nameMsg != null) UnityObject.Destroy(nameMsg);
                    return;
                }

                ResolverViews.Insert(rec.Rows, ctx, itemGuid, reg.Item, cloned);

                if (!ctx.TryFindWrapperImpl(itemGuid, out var found, false) || found?.Pointer != cloned.Pointer ||
                    found.AssetGuid.Value != itemGuid.Value ||
                    !ctx.m_assetByGuid.TryGetValue(itemGuid, out var data) || data?.Pointer != reg.Item.Pointer ||
                    found.AssetObject?.Pointer != reg.Item.Pointer)
                    throw new InvalidOperationException("wrapper readback verification failed");

                WeaponViews[spec.ItemGuid] = rec;
                reg.ViewReady = true;
                Write("weapon " + spec.Key + " VIEW READY prefab=" + (_useCustomPrefabs ? spec.PrefabGuidHex : "template"));
            }
            catch (Exception e)
            {
                WeaponViewFailures.Add(spec.ItemGuid);
                Write("weapon " + spec.Key + " VIEW NOT READY: " + e.GetType().Name + ": " + e.Message);
                QueueRelease(rec);
            }
        }

        private static LocalizedMessage CloneWeaponNameMsg(WeaponStaticDataAsset template, CustomWeaponSpec spec)
        {
            if (template.ItemNameMsg == null) return null;
            var msg = UnityObject.Instantiate(template.ItemNameMsg);
            if (msg == null) throw new InvalidOperationException("ItemNameMsg clone failed");
            msg.hideFlags = HideFlags.DontSave;
            string en = spec.NameEn;
            string zh = _englishText ? en : spec.NameZh;
            msg.Id = "nrfw.weapons." + spec.Key + ".Name";
            msg.English = en;
            msg.SimplifiedChinese = zh;
            msg.TraditionalChinese = zh;
            msg.French = en;
            msg.Italian = en;
            msg.German = en;
            msg.Spanish = en;
            msg.BrazilianPortuguese = en;
            msg.Korean = en;
            msg.Russian = en;
            msg.Japanese = en;
            msg.Polish = en;
            return msg;
        }

        private static void TryMapArmamentView(RegisteredWeapon reg)
        {
            var viewFrame = ViewFrame.Active;
            if (viewFrame == null || viewFrame.IsDisposed) return;
            var viewsLookup = viewFrame.ArmamentViews.Item1?.ViewsLookup;
            if (viewsLookup == null) return;

            var templateArmRef = new AssetRefArmamentData { Id = MakeGuid(reg.Spec.TemplateArmamentGuid) };
            if (!viewsLookup.TryGetValue(templateArmRef, out var templateArmView) || templateArmView == null) return;

            RuntimeArmamentView mappedView = templateArmView;
            bool nativeFilterBound = false;
            var customArmRef = new AssetRefArmamentData { Id = MakeGuid(reg.Spec.ArmamentGuid) };

            if (reg.Spec.Family == WeaponFamily.Nunchaku)
            {
                var nunchakuFilter = FindArmamentViewFilterFromWorldLut(WeaponsPolicy.NunchucksArmamentFilterGuid)
                    ?? FindArmamentViewFilter(templateArmView.Parent, WeaponsPolicy.NunchucksArmamentFilterGuid);
                if (nunchakuFilter != null)
                {
                    mappedView = new RuntimeArmamentView
                    {
                        Data = customArmRef,
                        Filter = nunchakuFilter.Data,
                        Weapon = new AssetRefWeaponStaticData { Id = MakeGuid(reg.Spec.ItemGuid) },
                        Parent = nunchakuFilter,
                        ParentViewFilterIndex = -1,
                    };
                    nativeFilterBound = true;
                }
            }

            if (!viewsLookup.ContainsKey(customArmRef))
                WeaponViews[reg.Spec.ItemGuid].Rows.Insert(() => viewsLookup.Add(customArmRef, mappedView),
                    () => viewsLookup.TryGetValue(customArmRef, out var current) && current?.Pointer == mappedView.Pointer,
                    () => viewsLookup.Remove(customArmRef));

            reg.ArmamentViewMapped = true;
            Write("weapon " + reg.Spec.Key + " ARMAMENT-VIEW mapped" + (nativeFilterBound ? " (native nunchucks filter)" : ""));
        }

        private static RuntimeArmamentViewFilter FindArmamentViewFilterFromWorldLut(long targetFilterGuid)
        {
            if (_viewContext == null) return null;
            if (!_viewContext.TryFindWrapperImpl(MakeGuid(WeaponsPolicy.OfficialWorldLutGuid), out var wrapper, true) || wrapper == null)
                return null;
            var lut = wrapper.TryCast<WorldLUTAsset>();
            var filters = lut?.ArmamentViewsFilters;
            if (filters == null) return null;
            for (int i = 0; i < filters.Length; ++i)
            {
                var f = filters[i];
                if (f != null && f.Data.Id.Value == targetFilterGuid)
                    return f;
            }
            return null;
        }

        private static RuntimeArmamentViewFilter FindArmamentViewFilter(RuntimeArmamentViewFilter startFilter, long targetFilterGuid)
        {
            if (startFilter == null) return null;
            var root = startFilter;
            for (int depth = 0; depth < 16 && root.Parent != null; ++depth)
                root = root.Parent;

            var visited = new HashSet<IntPtr>();
            var queue = new Queue<RuntimeArmamentViewFilter>();
            queue.Enqueue(root);
            while (queue.Count > 0)
            {
                var cur = queue.Dequeue();
                if (cur == null || !visited.Add(cur.Pointer)) continue;
                if (cur.Data.Id.Value == targetFilterGuid)
                    return cur;
                var children = cur.Children;
                if (children == null) continue;
                for (int i = 0; i < children.Count; ++i)
                {
                    if (children[i] != null) queue.Enqueue(children[i]);
                }
            }
            return null;
        }

        // Registers custom weapons in InventoryHelper.s_hierarchicalItemTypeMap using their template's sort position,
        // preventing KeyNotFoundException in Fillmore's shop and player bag sorters.
        private static void EnsureItemSortOrder()
        {
            int totalReady = WeaponViews.Count + (_dualThrowView != null ? 1 : 0);
            if (_orderFailed || totalReady == 0) return;
            try
            {
                var map = InventoryHelper.s_hierarchicalItemTypeMap;
                if (map == null || (map.Pointer == _orderMapPtr && totalReady == _orderRegisteredCount)) return;

                int added = 0;
                foreach (var rec in WeaponViews.Values)
                {
                    var spec = rec.Weapon.Spec;
                    var key = new AssetRefHeroItemData { Id = MakeGuid(spec.ItemGuid) };
                    if (map.ContainsKey(key)) continue;
                    var tmplKey = new AssetRefHeroItemData { Id = MakeGuid(spec.TemplateWeaponGuid) };
                    int order = map.TryGetValue(tmplKey, out int tmplOrder) ? tmplOrder : map.Count;
                    map[key] = order;
                    ++added;
                }

                if (_dualThrowView != null)
                {
                    var runeKey = new AssetRefHeroItemData { Id = MakeGuid(NunchakuDualThrowPolicy.RuneItemGuid) };
                    if (!map.ContainsKey(runeKey))
                    {
                        var tmplRuneKey = new AssetRefHeroItemData { Id = MakeGuid(NunchakuDualThrowPolicy.TemplateFireThrowRuneGuid) };
                        int runeOrder = map.TryGetValue(tmplRuneKey, out int rOrder) ? rOrder : map.Count;
                        map[runeKey] = runeOrder;
                        ++added;
                    }
                }

                _orderMapPtr = map.Pointer;
                _orderRegisteredCount = totalReady;
                if (added > 0)
                    Write("item sort order registered: added=" + added + " total=" + totalReady + " mapEntries=" + map.Count);
            }
            catch (Exception e)
            {
                _orderFailed = true;
                Write("item sort order FAILED: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static CustomWeaponSpec FindTextSpec(HeroItemDataAsset wrapper)
        {
            if (wrapper == null) return null;
            long guid = wrapper.AssetGuid.Value;
            if (WeaponViews.TryGetValue(guid, out var rec) && rec.Wrapper != null && rec.Wrapper.Pointer == wrapper.Pointer)
                return rec.Weapon.Spec;
            return ActiveSpecsByItemGuid.TryGetValue(guid, out var spec) ? spec : null;
        }

        private static void AfterWeaponName(HeroItemDataAsset __instance, ref string __result)
        {
            try
            {
                if (__instance != null && __instance.AssetGuid.Value == NunchakuDualThrowPolicy.RuneItemGuid)
                {
                    __result = _englishText ? NunchakuDualThrowPolicy.RuneNameEn : NunchakuDualThrowPolicy.RuneNameZh;
                    return;
                }
                var spec = FindTextSpec(__instance);
                if (spec != null) __result = _englishText ? spec.NameEn : spec.NameZh;
            }
            catch (Exception e) { ReportError("GetName", e); }
        }

        private static void AfterWeaponDescription(HeroItemDataAsset __instance, ref string __result)
        {
            try
            {
                if (__instance != null && __instance.AssetGuid.Value == NunchakuDualThrowPolicy.RuneItemGuid)
                {
                    __result = _englishText ? NunchakuDualThrowPolicy.RuneDescEn : NunchakuDualThrowPolicy.RuneDescZh;
                    return;
                }
                var spec = FindTextSpec(__instance);
                if (spec != null) __result = _englishText ? spec.DescEn : spec.DescZh;
            }
            catch (Exception e) { ReportError("GetDescription", e); }
        }

        private static void PumpNunchakuActionWrappers(RuntimeAssetResolutionContext ctx, WeaponSession session)
        {
            if (ctx == null || session == null) return;
            if (!SupportingWrappers.ContainsKey(WeaponsPolicy.NunchakuColliderGuid) &&
                !SupportingWrapperFailures.Contains(WeaponsPolicy.NunchakuColliderGuid))
            {
                TryRegisterClonedWrapper(ctx, session, WeaponsPolicy.TemplateChippedDaggersColliderGuid,
                    WeaponsPolicy.NunchakuColliderGuid, "nunchaku-collider", optionalMissing: true);
            }
        }

        private static void TryRegisterClonedWrapper(
            RuntimeAssetResolutionContext ctx, WeaponSession session, long templateGuidRaw, long customGuidRaw, string label, bool optionalMissing = false)
        {
            var customGuid = MakeGuid(customGuidRaw);
            var templateGuid = MakeGuid(templateGuidRaw);
            var rec = new ClonedWrapperRecord();

            try
            {
                if (!session.SupportingAssets.TryGetValue(customGuidRaw, out var dataObj) || dataObj == null)
                    return;
                rec.Data = dataObj;

                if (!ctx.TryFindWrapperImpl(templateGuid, out var templateWrapper, true) || templateWrapper == null)
                {
                    if (optionalMissing) SupportingWrapperFailures.Add(customGuidRaw);
                    return;
                }

                if (!Releases.CanInsert(ctx, customGuid)) return;

                var clonedWrapper = UnityObject.Instantiate(templateWrapper);
                if (clonedWrapper == null) throw new InvalidOperationException("wrapper Instantiate failed");
                rec.Wrapper = clonedWrapper;
                clonedWrapper.AssetGuid = customGuid;
                clonedWrapper.hideFlags = HideFlags.DontSave;
                clonedWrapper.name = "NRFW_" + label;

                ResolverViews.Insert(rec.Rows, ctx, customGuid, dataObj, clonedWrapper);
                SupportingWrappers[customGuidRaw] = rec;
            }
            catch (Exception e)
            {
                SupportingWrapperFailures.Add(customGuidRaw);
                Write("support wrapper " + label + " FAILED: " + e.GetType().Name + ": " + e.Message);
                Releases.Retire(rec.Rows, () =>
                {
                    if (rec.Wrapper != null) UnityObject.Destroy(rec.Wrapper);
                });
            }
        }

        private static void BeforeWeaponViewCleanUp(HeroWeaponView __instance)
        {
            try
            {
                if (__instance == null) return;
                UnregisterDualThrowHeroWeaponView(__instance);
                if (NunchakuWhipStates.Remove(__instance.Pointer, out var oldState))
                    DisposeViewWhipState(oldState);
            }
            catch (Exception e)
            {
                ReportError("weapon-view-cleanup", e);
            }
        }

        private static bool IsNunchakuView(HeroWeaponView view)
        {
            if (view == null) return false;
            long weaponGuid = view.WeaponData.Id.Value;
            string viewName = view.name;
            bool matched = WeaponsPolicy.IsNunchakuViewWeapon(weaponGuid, viewName);
            if (matched && !_nunchakuViewMatchedLogged)
            {
                _nunchakuViewMatchedLogged = true;
                Write("nunchaku view matched name=" + (viewName ?? "(null)") + " weaponData=" + weaponGuid);
            }
            return matched;
        }

        private static void AfterWeaponViewEquip(HeroWeaponView __instance)
        {
            try
            {
                if (!_enabled || __instance == null) return;
                if (NunchakuWhipStates.Remove(__instance.Pointer, out var oldState))
                    DisposeViewWhipState(oldState);

                if (!IsNunchakuView(__instance))
                    return;

                PatchNunchakuEquippedViewData(__instance);
                var equipMelee = __instance.MeleeEffects;
                if (equipMelee != null && !equipMelee.IsBlunt) equipMelee.IsBlunt = true;

                var right = SetupNunchakuHandRig(__instance.RightHandWeapon?.Transform, "weaponRigRight", "locatorBlockHit");
                var left = SetupNunchakuHandRig(__instance.LeftHandWeapon?.Transform, "weaponRigLeft", null);
                NunchakuWhipStates[__instance.Pointer] = new NunchakuViewWhipState
                {
                    Right = right,
                    Left = left,
                };
                RegisterDualThrowHeroWeaponView(__instance);
                SyncNunchakuMeleeEffectsBlunt(__instance, NunchakuWhipStates[__instance.Pointer]);
            }
            catch (Exception e)
            {
                ReportError("weapon-view-equip", e);
            }
        }

        private static void AfterWeaponViewUpdate(HeroWeaponView __instance, float __0)
        {
            try
            {
                if (!_enabled || __instance == null) return;
                if (!IsNunchakuView(__instance))
                {
                    UnregisterDualThrowHeroWeaponView(__instance);
                    if (NunchakuWhipStates.Remove(__instance.Pointer, out var oldState))
                        DisposeViewWhipState(oldState);
                    return;
                }

                PatchNunchakuEquippedViewData(__instance);
                var updateMelee = __instance.MeleeEffects;
                if (updateMelee != null && !updateMelee.IsBlunt) updateMelee.IsBlunt = true;

                Transform rightRoot = __instance.RightHandWeapon?.Transform;
                Transform leftRoot = __instance.LeftHandWeapon?.Transform;

                if (!NunchakuWhipStates.TryGetValue(__instance.Pointer, out var state))
                {
                    state = new NunchakuViewWhipState
                    {
                        Right = SetupNunchakuHandRig(rightRoot, "weaponRigRight", "locatorBlockHit"),
                        Left = SetupNunchakuHandRig(leftRoot, "weaponRigLeft", null),
                    };
                    NunchakuWhipStates[__instance.Pointer] = state;
                }
                else
                {
                    IntPtr curRightPtr = rightRoot != null ? rightRoot.Pointer : IntPtr.Zero;
                    IntPtr oldRightPtr = state.Right?.Root != null ? state.Right.Root.Pointer : IntPtr.Zero;
                    if (curRightPtr != oldRightPtr)
                    {
                        DisposeHandState(state.Right);
                        state.Right = SetupNunchakuHandRig(rightRoot, "weaponRigRight", "locatorBlockHit");
                    }

                    IntPtr curLeftPtr = leftRoot != null ? leftRoot.Pointer : IntPtr.Zero;
                    IntPtr oldLeftPtr = state.Left?.Root != null ? state.Left.Root.Pointer : IntPtr.Zero;
                    if (curLeftPtr != oldLeftPtr)
                    {
                        DisposeHandState(state.Left);
                        state.Left = SetupNunchakuHandRig(leftRoot, "weaponRigLeft", null);
                    }
                }

                bool isSheathed = __instance.IsSheated;
                UpdateNunchakuHandWhip(state.Right, __0, isSheathed);
                UpdateNunchakuHandWhip(state.Left, __0, isSheathed);
                RegisterDualThrowHeroWeaponView(__instance);
                SyncDualThrowHandVisibility(__instance, state);
                if (!state.BluntSynced) SyncNunchakuMeleeEffectsBlunt(__instance, state);
            }
            catch (Exception e)
            {
                ReportError("weapon-view-update", e);
            }
        }

        private static void SyncNunchakuMeleeEffectsBlunt(HeroWeaponView view, NunchakuViewWhipState state)
        {
            if (view == null || state == null) return;
            int expected = (state.Right != null ? 1 : 0) + (state.Left != null ? 1 : 0);
            var mainMelee = view.MeleeEffects;
            if (mainMelee != null && !mainMelee.IsBlunt) mainMelee.IsBlunt = true;

            var allMelee = MeleeEffects.m_all;
            if (allMelee == null) return;
            int matched = 0;
            for (int i = 0; i < allMelee.Count; ++i)
            {
                var me = allMelee[i];
                if (me == null) continue;
                var ownerView = me.m_heroWeaponView;
                if (ownerView == null || ownerView.Pointer != view.Pointer) continue;
                if (!me.IsBlunt) me.IsBlunt = true;
                ++matched;
            }
            if (expected > 0 && matched >= expected)
                state.BluntSynced = true;
        }

        private static void PatchNunchakuEquippedViewData(HeroWeaponView view)
        {
            if (view == null || view.WeaponData.Id.Value != WeaponsPolicy.OriginalIronwhipWeaponDataGuid)
                return;
            var itemEntity = view.ItemEntity;
            if (!itemEntity.IsValid) return;

            var frame = ViewFrame.Active?.GetQtnVerified();
            if (frame == null) return;

            var attachments = ItemsAPI.GetAttachments(frame, itemEntity);
            if (attachments == null) return;

            long actualItemGuid = attachments.OldItemId.Id.Value;
            if (WeaponsPolicy.IsNunchakuItemGuid(actualItemGuid))
                view.WeaponData = new AssetRefWeaponStaticData { Id = MakeGuid(actualItemGuid) };
        }

        private static NunchakuHandState SetupNunchakuHandRig(Transform root, string rigName, string blockHitName)
        {
            if (root == null) return null;
            var rig = root.Find(rigName);
            if (rig == null) return null;

            rig.localPosition = new Vector3(0f, WeaponsPolicy.NunchakuGripOffsetY, 0f);
            rig.localRotation = Quaternion.identity;

            if (!string.IsNullOrEmpty(blockHitName))
            {
                var hit = root.Find(blockHitName);
                if (hit != null) hit.localPosition = new Vector3(0f, WeaponsPolicy.NunchakuGripOffsetY, 0f);
            }

            var trailStart = root.Find("trailStart");
            if (trailStart != null) trailStart.localPosition = new Vector3(0f, 0.75f, 0f);

            var trailEnd = root.Find("trailEnd");
            if (trailEnd != null) trailEnd.localPosition = new Vector3(0f, 1.21f, 0f);

            var heatTrailEnd = root.Find("heatTrailEnd");
            if (heatTrailEnd != null) heatTrailEnd.localPosition = new Vector3(0f, 1.21f, 0f);

            var surfStart = root.Find("surfaceCollisionStart");
            if (surfStart != null) surfStart.localPosition = new Vector3(0f, 0.25f, 0f);

            var rigidRenderer = rig.gameObject.GetComponent(Il2CppInterop.Runtime.Il2CppType.Of<MeshRenderer>())?.TryCast<MeshRenderer>();
            NunchakuSoftChainRig softChain = TryAttachSoftChainRig(rig, rigName);
            if (softChain != null && softChain.IsAlive)
            {
                Vector3 farStartLocal = root.InverseTransformPoint(ToUnityVec3(softChain.Solver.FarHandleWorldPos));
                Vector3 farTipLocal = root.InverseTransformPoint(ToUnityVec3(softChain.Solver.FarHandleTipWorldPos));
                Quaternion farRot = softChain.FarHandleTransform.rotation;
                if (trailStart != null)
                {
                    trailStart.localPosition = farStartLocal;
                    trailStart.rotation = farRot;
                }
                if (trailEnd != null)
                {
                    trailEnd.localPosition = farTipLocal;
                    trailEnd.rotation = farRot;
                }
                if (heatTrailEnd != null) heatTrailEnd.localPosition = farTipLocal;
            }

            return new NunchakuHandState
            {
                Root = root,
                Rig = rig,
                TrailStart = trailStart,
                TrailEnd = trailEnd,
                HeatTrailEnd = heatTrailEnd,
                PrevWorldPos = root.position,
                HasPrevPos = true,
                RigidRenderer = rigidRenderer,
                SoftChain = softChain,
            };
        }

        private static void UpdateNunchakuHandWhip(NunchakuHandState hand, float dt, bool isSheathed)
        {
            if (hand == null || hand.Root == null || hand.Rig == null) return;

            if (hand.SoftChain != null && hand.SoftChain.IsAlive)
            {
                UpdateSoftChainRig(hand, dt, isSheathed);
                return;
            }

            Vector3 worldPos = hand.Root.position;
            if (isSheathed)
            {
                hand.PrevWorldPos = worldPos;
                hand.HasPrevPos = true;
                float calmDt = float.IsFinite(dt) && dt > 1e-4f ? System.Math.Min(dt, 0.05f) : 0.016f;
                float calmBlend = 1f - (float)System.Math.Exp(-WeaponsPolicy.NunchakuWhipReturnRate * calmDt);
                hand.PitchDeg = (float)WeaponsPolicy.ClampWhipAngle(hand.PitchDeg * (1f - calmBlend));
                hand.RollDeg = (float)WeaponsPolicy.ClampWhipAngle(hand.RollDeg * (1f - calmBlend));
                Quaternion calmRot = Quaternion.Euler(hand.PitchDeg, 0f, hand.RollDeg);
                hand.Rig.localPosition = calmRot * new Vector3(0f, WeaponsPolicy.NunchakuGripOffsetY, 0f);
                hand.Rig.localRotation = calmRot;
                if (hand.TrailStart != null) hand.TrailStart.localPosition = calmRot * new Vector3(0f, 0.75f, 0f);
                if (hand.TrailEnd != null) hand.TrailEnd.localPosition = calmRot * new Vector3(0f, 1.21f, 0f);
                if (hand.HeatTrailEnd != null) hand.HeatTrailEnd.localPosition = calmRot * new Vector3(0f, 1.21f, 0f);
                return;
            }

            if (!hand.HasPrevPos || dt <= 1e-4f || dt > 0.2f)
            {
                hand.PrevWorldPos = worldPos;
                hand.HasPrevPos = true;
                return;
            }

            Vector3 worldVel = (worldPos - hand.PrevWorldPos) / dt;
            hand.PrevWorldPos = worldPos;
            Vector3 localVel = hand.Root.InverseTransformDirection(worldVel);

            float targetPitch = (float)WeaponsPolicy.ClampWhipAngle(-localVel.z * WeaponsPolicy.NunchakuWhipVelocityGain);
            float targetRoll = (float)WeaponsPolicy.ClampWhipAngle(localVel.x * WeaponsPolicy.NunchakuWhipVelocityGain);
            float rate = System.Math.Abs(targetPitch) + System.Math.Abs(targetRoll) > 1.0f
                ? WeaponsPolicy.NunchakuWhipFollowRate
                : WeaponsPolicy.NunchakuWhipReturnRate;
            float blend = 1f - (float)System.Math.Exp(-rate * dt);

            hand.PitchDeg = (float)WeaponsPolicy.ClampWhipAngle(hand.PitchDeg + (targetPitch - hand.PitchDeg) * blend);
            hand.RollDeg = (float)WeaponsPolicy.ClampWhipAngle(hand.RollDeg + (targetRoll - hand.RollDeg) * blend);

            // Pivot around hand palm (0,0,0) so gripped handle stays locked in palm while outer chain/baton whips.
            Quaternion rot = Quaternion.Euler(hand.PitchDeg, 0f, hand.RollDeg);
            hand.Rig.localPosition = rot * new Vector3(0f, WeaponsPolicy.NunchakuGripOffsetY, 0f);
            hand.Rig.localRotation = rot;

            if (hand.TrailStart != null) hand.TrailStart.localPosition = rot * new Vector3(0f, 0.75f, 0f);
            if (hand.TrailEnd != null) hand.TrailEnd.localPosition = rot * new Vector3(0f, 1.21f, 0f);
            if (hand.HeatTrailEnd != null) hand.HeatTrailEnd.localPosition = rot * new Vector3(0f, 1.21f, 0f);
        }

        private static bool TryApplyEmbeddedIcon(WeaponStaticDataAsset wrapper, CustomWeaponSpec spec)
        {
            string resourceName = WeaponsPolicy.GetEmbeddedIconResourceName(spec);
            if (wrapper == null || string.IsNullOrEmpty(resourceName)) return false;
            var sprite = LoadEmbeddedIcon(spec.ItemGuid, resourceName, "weapon " + spec.Key);
            if (sprite == null) return false;
            wrapper.ItemIcon = sprite;
            wrapper.ItemTexture = sprite;
            return true;
        }

        private static Sprite LoadEmbeddedIcon(long cacheKey, string resourceName, string label)
        {
            if (string.IsNullOrEmpty(resourceName)) return null;
            if (EmbeddedIcons.TryGetValue(cacheKey, out var cached))
                return cached.Sprite;

            Texture2D texture = null;
            Sprite sprite = null;
            try
            {
                using var stream = typeof(WeaponsMod).Assembly.GetManifestResourceStream(resourceName)
                    ?? throw new FileNotFoundException("Embedded PNG not found: " + resourceName);
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                var bytes = ms.ToArray();

                texture = new Texture2D(2, 2) { hideFlags = HideFlags.DontSave };
                if (!ImageConversion.LoadImage(texture, new Il2CppStructArray<byte>(bytes), false))
                    throw new InvalidOperationException("PNG decode failed");
                sprite = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), 100);
                if (sprite == null) throw new InvalidOperationException("Sprite.Create returned null");
                sprite.hideFlags = HideFlags.DontSave;
                Write(label + " ICON loaded " + resourceName + " " + texture.width + "x" + texture.height);
            }
            catch (Exception e)
            {
                Write(label + " ICON fallback: " + e.GetType().Name + ": " + e.Message);
                if (sprite != null) UnityObject.Destroy(sprite);
                if (texture != null) UnityObject.Destroy(texture);
                texture = null;
                sprite = null;
            }
            EmbeddedIcons[cacheKey] = (texture, sprite);
            return sprite;
        }
    }
}
