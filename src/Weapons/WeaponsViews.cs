using System;
using System.Collections.Generic;
using System.IO;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon;
using Il2CppMoon.Forsaken;
using Il2CppMoon.Pooling;
using Il2CppMoon.TheLoop;
using Il2CppQuantum;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace NRFWWeapons
{
    public sealed partial class WeaponsMod
    {
        private static readonly object ViewContextLock = new();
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

        private sealed class WeaponViewRecord
        {
            internal RegisteredWeapon Weapon;
            internal WeaponStaticDataAsset Wrapper;
            internal LocalizedMessage NameMsg;
            internal bool ItemListed;
            internal bool ContextDetached;
        }

        private static void DetachWrapperFromContext(RuntimeAssetResolutionContext ctx, AssetObject data, AssetBase wrapper, bool listed)
        {
            if (ctx == null || data == null) return;
            var guid = data.Guid;
            if (wrapper != null && ctx.m_loadedWrappers != null &&
                ctx.m_loadedWrappers.TryGetValue(guid, out var old) && old?.Pointer == wrapper.Pointer)
                ctx.m_loadedWrappers.Remove(guid);
            if (ctx.m_assetByGuid != null &&
                ctx.m_assetByGuid.TryGetValue(guid, out var asset) && asset?.Pointer == data.Pointer)
                ctx.m_assetByGuid.Remove(guid);
            if (listed && ctx.m_allAssets != null)
                ctx.m_allAssets.Remove(data);
        }

        // Simulation-thread ResetSession runs before InitializeContentSystem.OnInit / SelectionSystem.GetLootSelectionPool.
        // Detach stale 0xC000... HeroItemData entries from ResourceManager before asset validation iterates m_allAssets.
        private static void DetachStaleWeaponViewsFromContext()
        {
            lock (ViewContextLock)
            {
                var ctx = _viewContext;
                if (ctx == null || (WeaponViews.Count == 0 && SupportingWrappers.Count == 0)) return;
                try
                {
                    foreach (var rec in WeaponViews.Values)
                    {
                        if (rec.ContextDetached) continue;
                        rec.ContextDetached = true;
                        if (rec.Weapon != null)
                        {
                            rec.Weapon.ViewReady = false;
                            rec.Weapon.ArmamentViewMapped = false;
                        }
                        DetachWrapperFromContext(ctx, rec.Weapon?.Item, rec.Wrapper, rec.ItemListed);
                        rec.ItemListed = false;
                    }
                    foreach (var sup in SupportingWrappers.Values)
                    {
                        if (sup.ContextDetached) continue;
                        sup.ContextDetached = true;
                        DetachWrapperFromContext(ctx, sup.Data, sup.Wrapper, sup.Listed);
                        sup.Listed = false;
                    }
                }
                catch (Exception e)
                {
                    ReportError("view-detach", e);
                }
            }
        }

        private sealed class ClonedWrapperRecord
        {
            internal AssetObject Data;
            internal AssetBase Wrapper;
            internal bool Listed;
            internal bool ContextDetached;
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
        }

        private sealed class NunchakuViewWhipState
        {
            internal NunchakuHandState Right;
            internal NunchakuHandState Left;
        }

        private static void RetireWeaponViews(IntPtr currentResolver)
        {
            WeaponViewRecord[] records;
            ClonedWrapperRecord[] supRecords;
            lock (ViewContextLock)
            {
                var oldCtx = _viewContext;
                records = new WeaponViewRecord[WeaponViews.Count];
                WeaponViews.Values.CopyTo(records, 0);
                foreach (var rec in records)
                {
                    if (rec.Weapon != null)
                    {
                        rec.Weapon.ViewReady = false;
                        rec.Weapon.ArmamentViewMapped = false;
                    }
                    if (!rec.ContextDetached && oldCtx != null && oldCtx.Pointer == currentResolver)
                    {
                        try { DetachWrapperFromContext(oldCtx, rec.Weapon?.Item, rec.Wrapper, rec.ItemListed); }
                        catch (Exception e) { ReportError("view-retire", e); }
                    }
                    rec.ContextDetached = true;
                    rec.ItemListed = false;
                }

                supRecords = new ClonedWrapperRecord[SupportingWrappers.Count];
                SupportingWrappers.Values.CopyTo(supRecords, 0);
                foreach (var sup in supRecords)
                {
                    if (!sup.ContextDetached && oldCtx != null && oldCtx.Pointer == currentResolver)
                    {
                        try { DetachWrapperFromContext(oldCtx, sup.Data, sup.Wrapper, sup.Listed); }
                        catch (Exception e) { ReportError("support-view-retire", e); }
                    }
                    sup.ContextDetached = true;
                    sup.Listed = false;
                }

                WeaponViews.Clear();
                SupportingWrappers.Clear();
                WeaponViewFailures.Clear();
                SupportingWrapperFailures.Clear();
                TemplateWaitLogged.Clear();
                NunchakuWhipStates.Clear();
                _orderRegisteredCount = 0;
                _viewContext = null;
                _viewSession = null;
            }

            foreach (var rec in records)
            {
                try { if (rec.Wrapper != null) UnityObject.Destroy(rec.Wrapper); }
                catch (Exception e) { ReportError("view-destroy", e); }

                try
                {
                    if (rec.NameMsg != null) UnityObject.Destroy(rec.NameMsg);
                }
                catch (Exception e) { ReportError("namemsg-destroy", e); }

                try
                {
                    var viewFrame = ViewFrame.Active;
                    var lookup = viewFrame != null && !viewFrame.IsDisposed ? viewFrame.ArmamentViews.Item1?.ViewsLookup : null;
                    if (rec.Weapon != null)
                        lookup?.Remove(new AssetRefArmamentData { Id = MakeGuid(rec.Weapon.Spec.ArmamentGuid) });
                }
                catch (Exception e) { ReportError("armview-remove", e); }
            }

            foreach (var sup in supRecords)
            {
                try { if (sup.Wrapper != null) UnityObject.Destroy(sup.Wrapper); }
                catch (Exception e) { ReportError("support-view-destroy", e); }
            }
        }

        private static void PumpWeaponViews()
        {
            try
            {
                var session = _session;
                if (session == null && _viewSession == null) return;

                var resolver = Il2CppMoon.Forsaken.Core.AssetCtx;
                var manager = Il2CppMoon.Forsaken.Core.ResourceManager;
                if (_viewSession != null && (session != _viewSession ||
                    resolver?.Pointer != _viewContext?.Pointer ||
                    manager?.Pointer != _viewSession.Manager))
                {
                    RetireWeaponViews(resolver?.Pointer ?? IntPtr.Zero);
                }

                if (session == null || session.Weapons.Count == 0) return;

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

                lock (ViewContextLock)
                {
                    if (_session != session) return;
                    _viewSession = session;
                    _viewContext = ctx;
                }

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
            bool listed = false;
            try
            {
                var templateWrapper = templateBase?.TryCast<WeaponStaticDataAsset>();
                if (templateWrapper == null || templateWrapper.AssetGuid.Value != spec.TemplateWeaponGuid)
                    throw new InvalidOperationException("template wrapper type/GUID mismatch");

                var itemGuid = MakeGuid(spec.ItemGuid);
                cloned = UnityObject.Instantiate(templateWrapper);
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

                nameMsg = CloneWeaponNameMsg(templateWrapper, spec);
                if (nameMsg != null) cloned.ItemNameMsg = nameMsg;
                TryApplyEmbeddedIcon(cloned, spec);

                lock (ViewContextLock)
                {
                    if (_session != session || Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                    {
                        UnityObject.Destroy(cloned);
                        if (nameMsg != null) UnityObject.Destroy(nameMsg);
                        return;
                    }
                    if (ctx.m_assetByGuid.ContainsKey(itemGuid) || ctx.m_loadedWrappers.ContainsKey(itemGuid) ||
                        ctx.m_wrappersBeingLoaded?.ContainsKey(itemGuid) == true)
                        throw new InvalidOperationException("resolver GUID collision " + HexId(spec.ItemGuid));

                    ctx.m_assetByGuid.Add(itemGuid, reg.Item);
                    ctx.m_loadedWrappers.Add(itemGuid, cloned);
                    ctx.m_allAssets.Add(reg.Item);
                    listed = true;

                    if (!ctx.TryFindWrapperImpl(itemGuid, out var found, false) || found?.Pointer != cloned.Pointer ||
                        found.AssetGuid.Value != itemGuid.Value ||
                        !ctx.m_assetByGuid.TryGetValue(itemGuid, out var data) || data?.Pointer != reg.Item.Pointer ||
                        found.AssetObject?.Pointer != reg.Item.Pointer)
                        throw new InvalidOperationException("wrapper readback verification failed");

                    WeaponViews[spec.ItemGuid] = new WeaponViewRecord
                    {
                        Weapon = reg,
                        Wrapper = cloned,
                        NameMsg = nameMsg,
                        ItemListed = true,
                    };
                    reg.ViewReady = true;
                }
                Write("weapon " + spec.Key + " VIEW READY prefab=" + (_useCustomPrefabs ? spec.PrefabGuidHex : "template"));
            }
            catch (Exception e)
            {
                WeaponViewFailures.Add(spec.ItemGuid);
                Write("weapon " + spec.Key + " VIEW NOT READY: " + e.GetType().Name + ": " + e.Message);
                try { lock (ViewContextLock) { RemoveWrapper(ctx, reg.Item, cloned, listed); } } catch { }
                try { if (nameMsg != null) UnityObject.Destroy(nameMsg); } catch { }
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

            var customArmRef = new AssetRefArmamentData { Id = MakeGuid(reg.Spec.ArmamentGuid) };
            if (!viewsLookup.ContainsKey(customArmRef))
                viewsLookup.Add(customArmRef, templateArmView);

            reg.ArmamentViewMapped = true;
            Write("weapon " + reg.Spec.Key + " ARMAMENT-VIEW mapped");
        }

        // Registers custom weapons in InventoryHelper.s_hierarchicalItemTypeMap using their template's sort position,
        // preventing KeyNotFoundException in Fillmore's shop and player bag sorters.
        private static void EnsureItemSortOrder()
        {
            if (_orderFailed || WeaponViews.Count == 0) return;
            try
            {
                var map = InventoryHelper.s_hierarchicalItemTypeMap;
                if (map == null || (map.Pointer == _orderMapPtr && WeaponViews.Count == _orderRegisteredCount)) return;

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

                _orderMapPtr = map.Pointer;
                _orderRegisteredCount = WeaponViews.Count;
                if (added > 0)
                    Write("item sort order registered: added=" + added + " total=" + WeaponViews.Count + " mapEntries=" + map.Count);
            }
            catch (Exception e)
            {
                _orderFailed = true;
                Write("item sort order FAILED: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static void RemoveWrapper(RuntimeAssetResolutionContext ctx, AssetObject data, AssetBase wrapper, bool listed)
        {
            if (wrapper == null) return;
            if (ctx != null && data != null)
            {
                var guid = data.Guid;
                if (ctx.m_loadedWrappers.TryGetValue(guid, out var old) && old?.Pointer == wrapper.Pointer)
                    ctx.m_loadedWrappers.Remove(guid);
                if (ctx.m_assetByGuid.TryGetValue(guid, out var asset) && asset?.Pointer == data.Pointer)
                    ctx.m_assetByGuid.Remove(guid);
                if (listed) ctx.m_allAssets.Remove(data);
            }
            UnityObject.Destroy(wrapper);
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
                var spec = FindTextSpec(__instance);
                if (spec != null) __result = _englishText ? spec.NameEn : spec.NameZh;
            }
            catch (Exception e) { ReportError("GetName", e); }
        }

        private static void AfterWeaponDescription(HeroItemDataAsset __instance, ref string __result)
        {
            try
            {
                var spec = FindTextSpec(__instance);
                if (spec != null) __result = _englishText ? spec.DescEn : spec.DescZh;
            }
            catch (Exception e) { ReportError("GetDescription", e); }
        }

        private static void PumpNunchakuActionWrappers(RuntimeAssetResolutionContext ctx, WeaponSession session)
        {
            if (ctx == null || session == null) return;
            foreach (var act in WeaponsPolicy.NunchakuActionTimelines)
            {
                if (!SupportingWrappers.ContainsKey(act.ClonedActionGuid) &&
                    !SupportingWrapperFailures.Contains(act.ClonedActionGuid))
                {
                    TryRegisterClonedWrapper(ctx, session, act.BaseActionGuid, act.ClonedActionGuid, "action:" + act.PathSuffix);
                }
            }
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
            AssetObject dataObj = null;
            AssetBase clonedWrapper = null;
            bool listed = false;

            try
            {
                if (!session.SupportingAssets.TryGetValue(customGuidRaw, out dataObj) || dataObj == null)
                    return;

                if (!ctx.TryFindWrapperImpl(templateGuid, out var templateWrapper, true) || templateWrapper == null)
                {
                    if (optionalMissing) SupportingWrapperFailures.Add(customGuidRaw);
                    return;
                }

                if (ctx.m_assetByGuid.ContainsKey(customGuid) || ctx.m_loadedWrappers.ContainsKey(customGuid) ||
                    ctx.m_wrappersBeingLoaded?.ContainsKey(customGuid) == true)
                    throw new InvalidOperationException("wrapper GUID collision " + HexId(customGuidRaw));

                clonedWrapper = UnityObject.Instantiate(templateWrapper);
                if (clonedWrapper == null) throw new InvalidOperationException("wrapper Instantiate failed");
                clonedWrapper.AssetGuid = customGuid;
                clonedWrapper.hideFlags = HideFlags.DontSave;
                clonedWrapper.name = "NRFW_" + label;

                lock (ViewContextLock)
                {
                    if (_session != session || Il2CppMoon.Forsaken.Core.AssetCtx?.Pointer != ctx.Pointer)
                    {
                        UnityObject.Destroy(clonedWrapper);
                        return;
                    }
                    if (ctx.m_assetByGuid.ContainsKey(customGuid) || ctx.m_loadedWrappers.ContainsKey(customGuid) ||
                        ctx.m_wrappersBeingLoaded?.ContainsKey(customGuid) == true)
                        throw new InvalidOperationException("wrapper GUID collision " + HexId(customGuidRaw));

                    ctx.m_assetByGuid.Add(customGuid, dataObj);
                    ctx.m_loadedWrappers.Add(customGuid, clonedWrapper);
                    ctx.m_allAssets.Add(dataObj);
                    listed = true;

                    SupportingWrappers[customGuidRaw] = new ClonedWrapperRecord
                    {
                        Data = dataObj,
                        Wrapper = clonedWrapper,
                        Listed = true,
                    };
                }
            }
            catch (Exception e)
            {
                SupportingWrapperFailures.Add(customGuidRaw);
                Write("support wrapper " + label + " FAILED: " + e.GetType().Name + ": " + e.Message);
                try { lock (ViewContextLock) { RemoveWrapper(ctx, dataObj, clonedWrapper, listed); } } catch { }
            }
        }

        private static void AfterWeaponViewEquip(HeroWeaponView __instance)
        {
            try
            {
                if (!_enabled || __instance == null) return;
                long weaponGuid = __instance.WeaponData.Id.Value;
                if (!WeaponsPolicy.IsNunchakuItemGuid(weaponGuid))
                {
                    NunchakuWhipStates.Remove(__instance.Pointer);
                    return;
                }

                var right = SetupNunchakuHandRig(__instance.RightHandWeapon?.Transform, "weaponRigRight", "locatorBlockHit");
                var left = SetupNunchakuHandRig(__instance.LeftHandWeapon?.Transform, "weaponRigLeft", null);
                NunchakuWhipStates[__instance.Pointer] = new NunchakuViewWhipState
                {
                    Right = right,
                    Left = left,
                };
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
                long weaponGuid = __instance.WeaponData.Id.Value;
                if (!WeaponsPolicy.IsNunchakuItemGuid(weaponGuid))
                {
                    if (NunchakuWhipStates.Count > 0) NunchakuWhipStates.Remove(__instance.Pointer);
                    return;
                }

                if (!NunchakuWhipStates.TryGetValue(__instance.Pointer, out var state))
                {
                    state = new NunchakuViewWhipState
                    {
                        Right = SetupNunchakuHandRig(__instance.RightHandWeapon?.Transform, "weaponRigRight", "locatorBlockHit"),
                        Left = SetupNunchakuHandRig(__instance.LeftHandWeapon?.Transform, "weaponRigLeft", null),
                    };
                    NunchakuWhipStates[__instance.Pointer] = state;
                }

                UpdateNunchakuHandWhip(state.Right, __0);
                UpdateNunchakuHandWhip(state.Left, __0);
            }
            catch (Exception e)
            {
                ReportError("weapon-view-update", e);
            }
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

            return new NunchakuHandState
            {
                Root = root,
                Rig = rig,
                TrailStart = trailStart,
                TrailEnd = trailEnd,
                HeatTrailEnd = heatTrailEnd,
                PrevWorldPos = root.position,
                HasPrevPos = true,
            };
        }

        private static void UpdateNunchakuHandWhip(NunchakuHandState hand, float dt)
        {
            if (hand == null || hand.Root == null || hand.Rig == null) return;
            Vector3 worldPos = hand.Root.position;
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
