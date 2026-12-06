using System;
using System.Collections.Generic;
using System.IO;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using UnityEngine;
using UnityObject = UnityEngine.Object;

namespace TownEconomy
{
    public sealed partial class TownEconomyMod
    {
        private const int RuneIconRetryIntervalUpdates = 60;

        private sealed record OwnedRuneIconBinding(
            HeroItemDataAsset Wrapper,
            Sprite OriginalIcon,
            Sprite OriginalTexture,
            Sprite OwnedSprite);

        private sealed record OwnedActionIconBinding(
            AssetBase Wrapper,
            Sprite OriginalIcon,
            Sprite OwnedSprite);

        private static readonly Dictionary<long, Sprite> CachedRuneSprites = new();
        private static readonly List<Texture2D> CachedRuneTextures = new();
        private static readonly HashSet<long> AppliedRuneIconGuids = new();
        private static readonly HashSet<long> AppliedActionIconGuids = new();
        private static readonly HashSet<long> UnsupportedActionIconGuids = new();
        private static readonly Dictionary<long, OwnedRuneIconBinding> OwnedRuneIconBindings = new();
        private static readonly Dictionary<long, OwnedActionIconBinding> OwnedActionIconBindings = new();

        private static bool _spritesLoaded;
        private static bool _runeIconsFailed;
        private static IntPtr _runeIconsLastCtx;
        private static int _runeIconRetryCooldown;
        private static int _runeIconsAppliedCount;
        private static int _runeActionIconsAppliedCount;

        private static void EnsureRuneIconOverrides()
        {
            if (!_enabled || !_enableRuneIcons || _runeIconsFailed)
                return;

            try
            {
                var ctx = Core.AssetCtx?.TryCast<RuntimeAssetResolutionContext>();
                if (ctx == null || ctx.Pointer == IntPtr.Zero)
                    return;

                if (ctx.Pointer != _runeIconsLastCtx)
                {
                    RestoreAppliedRuneIcons();
                    _runeIconsLastCtx = ctx.Pointer;
                    AppliedRuneIconGuids.Clear();
                    AppliedActionIconGuids.Clear();
                    UnsupportedActionIconGuids.Clear();
                    _runeIconRetryCooldown = 0;
                    _runeIconsAppliedCount = 0;
                    _runeActionIconsAppliedCount = 0;
                }

                if (RuneIconCatalog.IsOverrideComplete(
                        AppliedRuneIconGuids.Count,
                        AppliedActionIconGuids.Count + UnsupportedActionIconGuids.Count))
                    return;

                if (_runeIconRetryCooldown > 0)
                {
                    --_runeIconRetryCooldown;
                    return;
                }
                _runeIconRetryCooldown = RuneIconRetryIntervalUpdates;

                EnsureRuneSpritesLoaded();

                int newlyAppliedItems = 0;
                int newlyAppliedActions = 0;
                foreach (var spec in RuneIconCatalog.AllSpecs)
                {
                    if (!CachedRuneSprites.TryGetValue(spec.RuneGuid, out var sprite) || sprite == null)
                        continue;

                    if (!AppliedRuneIconGuids.Contains(spec.RuneGuid)
                        && ctx.TryFindWrapperImpl(new AssetGuid { Value = spec.RuneGuid }, out var wrapperBase, true)
                        && wrapperBase != null)
                    {
                        var itemAsset = wrapperBase.TryCast<HeroItemDataAsset>();
                        if (itemAsset != null)
                        {
                            if (!OwnedRuneIconBindings.ContainsKey(spec.RuneGuid))
                            {
                                OwnedRuneIconBindings[spec.RuneGuid] = new OwnedRuneIconBinding(
                                    itemAsset,
                                    itemAsset.ItemIcon,
                                    itemAsset.ItemTexture,
                                    sprite);
                            }

                            itemAsset.ItemIcon = sprite;
                            itemAsset.ItemTexture = sprite;
                            AppliedRuneIconGuids.Add(spec.RuneGuid);
                            ++newlyAppliedItems;
                        }
                    }

                    if (!AppliedActionIconGuids.Contains(spec.ActionGuid)
                        && !UnsupportedActionIconGuids.Contains(spec.ActionGuid)
                        && ctx.TryFindWrapperImpl(new AssetGuid { Value = spec.ActionGuid }, out var actionWrapperBase, true)
                        && actionWrapperBase != null)
                    {
                        if (!TryGetActionIcon(actionWrapperBase, out var originalActionIcon))
                        {
                            Write("rune-icons unsupported action wrapper for " + spec.Key
                                + " guid=" + spec.ActionGuid
                                + " type=" + (actionWrapperBase.GetIl2CppType()?.FullName ?? "<null>"));
                            UnsupportedActionIconGuids.Add(spec.ActionGuid);
                        }
                        else
                        {
                            if (!OwnedActionIconBindings.ContainsKey(spec.ActionGuid))
                            {
                                OwnedActionIconBindings[spec.ActionGuid] = new OwnedActionIconBinding(
                                    actionWrapperBase,
                                    originalActionIcon,
                                    sprite);
                            }

                            TrySetActionIcon(actionWrapperBase, sprite);
                            AppliedActionIconGuids.Add(spec.ActionGuid);
                            ++newlyAppliedActions;
                        }
                    }
                }

                if (newlyAppliedItems > 0 || newlyAppliedActions > 0)
                {
                    _runeIconsAppliedCount = AppliedRuneIconGuids.Count;
                    _runeActionIconsAppliedCount = AppliedActionIconGuids.Count;
                    Write("rune-icons applied items +" + newlyAppliedItems
                        + " (" + AppliedRuneIconGuids.Count + "/" + RuneIconCatalog.AllSpecs.Length + ")"
                        + ", actions +" + newlyAppliedActions
                        + " (" + AppliedActionIconGuids.Count + "/" + RuneIconCatalog.AllSpecs.Length + ")");
                }
            }
            catch (Exception e)
            {
                _runeIconsFailed = true;
                LogError("rune-icons", e);
                Write("rune-icons FAILED (vanilla placeholder icons kept) " + e.GetType().Name + ": " + e.Message);
            }
        }

        private static bool TryGetActionIcon(AssetBase wrapper, out Sprite icon)
        {
            if (wrapper.TryCast<MeleeAttackDataBaseAsset>() is { } melee) { icon = melee.Icon; return true; }
            if (wrapper.TryCast<RangedAttackDataAsset>() is { } ranged) { icon = ranged.Icon; return true; }
            if (wrapper.TryCast<ChargedMagicActionDataAsset>() is { } charged) { icon = charged.Icon; return true; }
            if (wrapper.TryCast<AnimatedActionDataCommonAsset>() is { } animated) { icon = animated.Icon; return true; }
            if (wrapper.TryCast<StartLoopEndActionDataAsset>() is { } startLoopEnd) { icon = startLoopEnd.Icon; return true; }
            if (wrapper.TryCast<BowAttackDataAsset>() is { } bow) { icon = bow.Icon; return true; }
            if (wrapper.TryCast<BowMultishotAttackDataAsset>() is { } bowMulti) { icon = bowMulti.Icon; return true; }
            if (wrapper.TryCast<ParryActionDataAsset>() is { } parry) { icon = parry.Icon; return true; }
            if (wrapper.TryCast<ReturnSpellActionDataAsset>() is { } ret) { icon = ret.Icon; return true; }
            icon = null;
            return false;
        }

        private static bool TrySetActionIcon(AssetBase wrapper, Sprite sprite)
        {
            if (wrapper.TryCast<MeleeAttackDataBaseAsset>() is { } melee) { melee.Icon = sprite; return true; }
            if (wrapper.TryCast<RangedAttackDataAsset>() is { } ranged) { ranged.Icon = sprite; return true; }
            if (wrapper.TryCast<ChargedMagicActionDataAsset>() is { } charged) { charged.Icon = sprite; return true; }
            if (wrapper.TryCast<AnimatedActionDataCommonAsset>() is { } animated) { animated.Icon = sprite; return true; }
            if (wrapper.TryCast<StartLoopEndActionDataAsset>() is { } startLoopEnd) { startLoopEnd.Icon = sprite; return true; }
            if (wrapper.TryCast<BowAttackDataAsset>() is { } bow) { bow.Icon = sprite; return true; }
            if (wrapper.TryCast<BowMultishotAttackDataAsset>() is { } bowMulti) { bowMulti.Icon = sprite; return true; }
            if (wrapper.TryCast<ParryActionDataAsset>() is { } parry) { parry.Icon = sprite; return true; }
            if (wrapper.TryCast<ReturnSpellActionDataAsset>() is { } ret) { ret.Icon = sprite; return true; }
            return false;
        }

        private static void EnsureRuneSpritesLoaded()
        {
            if (_spritesLoaded)
                return;

            var asm = typeof(TownEconomyMod).Assembly;
            foreach (var spec in RuneIconCatalog.AllSpecs)
            {
                using Stream stream = asm.GetManifestResourceStream(spec.ResourceName);
                if (stream == null)
                    throw new FileNotFoundException("Missing embedded rune icon resource", spec.ResourceName);

                byte[] bytes;
                using (var ms = new MemoryStream())
                {
                    stream.CopyTo(ms);
                    bytes = ms.ToArray();
                }

                var texture = new Texture2D(2, 2) { hideFlags = HideFlags.DontSave };
                if (!ImageConversion.LoadImage(texture, new Il2CppStructArray<byte>(bytes), false))
                    throw new InvalidOperationException("ImageConversion.LoadImage failed for " + spec.ResourceName);

                var sprite = Sprite.Create(
                    texture,
                    new Rect(0f, 0f, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f),
                    100f);
                sprite.hideFlags = HideFlags.DontSave;

                CachedRuneTextures.Add(texture);
                CachedRuneSprites[spec.RuneGuid] = sprite;
            }

            _spritesLoaded = true;
            Write("rune-icons loaded " + CachedRuneSprites.Count + " embedded sprites");
        }

        private static void RestoreAppliedRuneIcons()
        {
            foreach (var binding in OwnedRuneIconBindings.Values)
            {
                try
                {
                    if (binding.Wrapper == null || binding.OwnedSprite == null)
                        continue;
                    if (binding.Wrapper.ItemIcon == binding.OwnedSprite)
                        binding.Wrapper.ItemIcon = binding.OriginalIcon;
                    if (binding.Wrapper.ItemTexture == binding.OwnedSprite)
                        binding.Wrapper.ItemTexture = binding.OriginalTexture;
                }
                catch (Exception e)
                {
                    LogError("rune-icons-restore", e);
                }
            }
            OwnedRuneIconBindings.Clear();

            foreach (var binding in OwnedActionIconBindings.Values)
            {
                try
                {
                    if (binding.Wrapper == null || binding.OwnedSprite == null)
                        continue;
                    if (TryGetActionIcon(binding.Wrapper, out var current) && current == binding.OwnedSprite)
                        TrySetActionIcon(binding.Wrapper, binding.OriginalIcon);
                }
                catch (Exception e)
                {
                    LogError("rune-icons-action-restore", e);
                }
            }
            OwnedActionIconBindings.Clear();
        }

        private static void ResetRuneIconOverrides()
        {
            try
            {
                RestoreAppliedRuneIcons();
                AppliedRuneIconGuids.Clear();
                AppliedActionIconGuids.Clear();
                UnsupportedActionIconGuids.Clear();

                foreach (var sprite in CachedRuneSprites.Values)
                {
                    if (sprite != null)
                        UnityObject.Destroy(sprite);
                }
                CachedRuneSprites.Clear();

                foreach (var texture in CachedRuneTextures)
                {
                    if (texture != null)
                        UnityObject.Destroy(texture);
                }
                CachedRuneTextures.Clear();

                _spritesLoaded = false;
                _runeIconsFailed = false;
                _runeIconsLastCtx = IntPtr.Zero;
                _runeIconRetryCooldown = 0;
                _runeIconsAppliedCount = 0;
                _runeActionIconsAppliedCount = 0;
            }
            catch (Exception e)
            {
                LogError("rune-icons-reset", e);
            }
        }
    }
}
