using System;
using System.Collections.Generic;
using Il2Cpp;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace TownEconomy
{
    public sealed partial class TownEconomyMod
    {
        private static IntPtr _locCtxPtr;
        private static readonly HashSet<long> PatchedRingLocs = new();
        private static readonly HashSet<long> PatchedModifierLocs = new();
        private static readonly List<LocalizedMessage> OwnedLocalizedMessages = new();
        private static bool _locFailed;
        private static bool _locWaitLogged;

        private static void EnsureRingAndEnchantLocalization()
        {
            if (_locFailed || (!_enableUnreleasedRings && !_enableUnreferencedEnchants)) return;

            var ctx = Il2CppMoon.Forsaken.Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
            if (ctx == null || ctx.m_loadedWrappers == null) return;

            if (ctx.Pointer != _locCtxPtr)
            {
                RetireOwnedLocalizedMessages();
                _locCtxPtr = ctx.Pointer;
                PatchedRingLocs.Clear();
                PatchedModifierLocs.Clear();
                _locWaitLogged = false;
            }

            bool ringsDone = !_enableUnreleasedRings || PatchedRingLocs.Count >= RingLocalizationCatalog.RingSpecs.Length;
            bool modsDone = PatchedModifierLocs.Count >= RingLocalizationCatalog.ModifierSpecs.Length;
            if (ringsDone && modsDone)
                return;

            try
            {
                if (!ctx.TryFindWrapperImpl(MakeAssetGuid(RingLocalizationCatalog.TemplateLookupRingGuid), out var tplBase, true) ||
                    tplBase?.TryCast<HeroItemDataAsset>()?.ItemNameMsg == null)
                {
                    if (!_locWaitLogged)
                    {
                        _locWaitLogged = true;
                        Write("localization waiting for template LocalizedMessage wrapper");
                    }
                    return;
                }

                var template = tplBase.TryCast<HeroItemDataAsset>().ItemNameMsg;
                int ringsPatched = 0;
                int modsPatched = 0;

                if (_enableUnreleasedRings)
                {
                    foreach (var spec in RingLocalizationCatalog.RingSpecs)
                    {
                        if (PatchedRingLocs.Contains(spec.ItemGuid)) continue;
                        if (!ctx.TryFindWrapperImpl(MakeAssetGuid(spec.ItemGuid), out var wrapperBase, true)) continue;
                        var wrapper = wrapperBase?.TryCast<HeroItemDataAsset>();
                        if (wrapper == null) continue;

                        bool touched = false;
                        var existingName = wrapper.ItemNameMsg;
                        if (existingName == null || RingLocalizationCatalog.ShouldPatchMessage(
                                existingName.Id, existingName.English, existingName.SimplifiedChinese))
                        {
                            var nameMsg = CloneLocalizedMessage(template, spec.NameId, spec.NameZh, spec.NameEn);
                            if (nameMsg != null)
                            {
                                wrapper.ItemNameMsg = nameMsg;
                                wrapper.name = RingLocalizationCatalog.ResolveRingName(spec, _useEnglishText);
                                OwnedLocalizedMessages.Add(nameMsg);
                                touched = true;
                            }
                        }

                        var dd = wrapper.DescriptionData;
                        var existingDesc = dd?.Description;
                        if (existingDesc == null || RingLocalizationCatalog.ShouldPatchMessage(
                                existingDesc.Id, existingDesc.English, existingDesc.SimplifiedChinese))
                        {
                            var descMsg = CloneLocalizedMessage(template, spec.DescriptionId, spec.DescriptionZh, spec.DescriptionEn);
                            if (descMsg != null)
                            {
                                if (dd == null)
                                    dd = new DescriptionData();
                                dd.IsPlaceholder = false;
                                dd.Description = descMsg;
                                wrapper.DescriptionData = dd;
                                OwnedLocalizedMessages.Add(descMsg);
                                if (spec.SyncFlavourMsg ||
                                    (wrapper.ItemFlavourMsg != null && RingLocalizationCatalog.ShouldPatchMessage(
                                        wrapper.ItemFlavourMsg.Id, wrapper.ItemFlavourMsg.English, wrapper.ItemFlavourMsg.SimplifiedChinese)))
                                {
                                    wrapper.ItemFlavourMsg = descMsg;
                                }
                                touched = true;
                            }
                        }

                        PatchedRingLocs.Add(spec.ItemGuid);
                        if (touched) ++ringsPatched;
                    }
                }

                foreach (var spec in RingLocalizationCatalog.ModifierSpecs)
                {
                    if (PatchedModifierLocs.Contains(spec.ModifierGuid)) continue;
                    if (!ctx.TryFindWrapperImpl(MakeAssetGuid(spec.ModifierGuid), out var modBase, true)) continue;
                    var modWrapper = modBase?.TryCast<ModifierDataAsset>();
                    if (modWrapper == null) continue;

                    var dd = modWrapper.DescriptionData;
                    var existingDesc = dd?.Description;
                    bool touched = false;

                    if (existingDesc == null || RingLocalizationCatalog.ShouldPatchMessage(
                            existingDesc.Id, existingDesc.English, existingDesc.SimplifiedChinese, spec.BrokenVanillaId))
                    {
                        LocalizedMessage descMsg = null;
                        if (spec.ReferenceModifierGuid != 0L &&
                            ctx.TryFindWrapperImpl(MakeAssetGuid(spec.ReferenceModifierGuid), out var refBase, true))
                        {
                            var refMsg = refBase?.TryCast<ModifierDataAsset>()?.DescriptionData?.Description;
                            if (refMsg != null)
                                descMsg = CloneExistingLocalizedMessage(refMsg, spec.DescriptionId);
                        }
                        if (descMsg == null)
                            descMsg = CloneLocalizedMessage(template, spec.DescriptionId, spec.DescriptionZh, spec.DescriptionEn);

                        if (descMsg != null)
                        {
                            if (dd == null)
                                dd = new DescriptionData();
                            dd.IsPlaceholder = false;
                            dd.Description = descMsg;
                            if (spec.OrderOverrides != null && spec.OrderOverrides.Length > 0)
                            {
                                var overrides = dd.OrderOverrideList ?? new Il2CppSystem.Collections.Generic.List<int>();
                                overrides.Clear();
                                for (int i = 0; i < spec.OrderOverrides.Length; ++i)
                                    overrides.Add(spec.OrderOverrides[i]);
                                dd.OrderOverrideList = overrides;
                            }
                            modWrapper.DescriptionData = dd;
                            OwnedLocalizedMessages.Add(descMsg);
                            touched = true;
                        }
                    }

                    PatchedModifierLocs.Add(spec.ModifierGuid);
                    if (touched) ++modsPatched;
                }

                if (ringsPatched > 0 || modsPatched > 0)
                {
                    Write("localization patched rings=" + ringsPatched + "/" + RingLocalizationCatalog.RingSpecs.Length
                        + " modifiers=" + modsPatched + "/" + RingLocalizationCatalog.ModifierSpecs.Length
                        + " lang=" + (_useEnglishText ? "en" : "zh"));
                }
            }
            catch (Exception e)
            {
                _locFailed = true;
                Write("localization FAILED: " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static LocalizedMessage CloneLocalizedMessage(LocalizedMessage template, string id, string textZh, string textEn)
        {
            if (template == null) return null;
            var msg = UnityObject.Instantiate(template);
            if (msg == null) throw new InvalidOperationException("LocalizedMessage clone failed");
            msg.hideFlags = HideFlags.DontSave;
            string zh = _useEnglishText ? textEn : textZh;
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

        private static LocalizedMessage CloneExistingLocalizedMessage(LocalizedMessage source, string id)
        {
            if (source == null) return null;
            var msg = UnityObject.Instantiate(source);
            if (msg == null) throw new InvalidOperationException("LocalizedMessage reference clone failed");
            msg.hideFlags = HideFlags.DontSave;
            msg.Id = id;
            if (_useEnglishText && !string.IsNullOrEmpty(msg.English))
            {
                msg.SimplifiedChinese = msg.English;
                msg.TraditionalChinese = msg.English;
            }
            return msg;
        }

        private static void RetireOwnedLocalizedMessages()
        {
            for (int i = 0; i < OwnedLocalizedMessages.Count; ++i)
            {
                try
                {
                    if (OwnedLocalizedMessages[i] != null)
                        UnityObject.Destroy(OwnedLocalizedMessages[i]);
                }
                catch { }
            }
            OwnedLocalizedMessages.Clear();
        }

        private static AssetGuid MakeAssetGuid(long value) => new AssetGuid { Value = value };
    }
}
