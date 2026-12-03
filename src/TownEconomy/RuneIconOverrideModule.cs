using System;
using System.Collections.Generic;
using System.IO;
using Il2Cpp;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Il2CppMoon.Forsaken;
using Il2CppQuantum;
using UnityEngine;

namespace TownEconomy
{
    public sealed partial class TownEconomyMod
    {
        private const int RuneIconRetryIntervalUpdates = 60;

        private static readonly Dictionary<long, Sprite> CachedRuneSprites = new();
        private static readonly List<Texture2D> CachedRuneTextures = new();
        private static readonly HashSet<long> AppliedRuneIconGuids = new();

        private static bool _spritesLoaded;
        private static bool _runeIconsFailed;
        private static IntPtr _runeIconsLastCtx;
        private static int _runeIconRetryCooldown;
        private static int _runeIconsAppliedCount;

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
                    _runeIconsLastCtx = ctx.Pointer;
                    AppliedRuneIconGuids.Clear();
                    _runeIconRetryCooldown = 0;
                    _runeIconsAppliedCount = 0;
                }

                if (AppliedRuneIconGuids.Count >= RuneIconCatalog.AllSpecs.Length)
                    return;

                if (_runeIconRetryCooldown > 0)
                {
                    --_runeIconRetryCooldown;
                    return;
                }
                _runeIconRetryCooldown = RuneIconRetryIntervalUpdates;

                EnsureRuneSpritesLoaded();

                int newlyApplied = 0;
                foreach (var spec in RuneIconCatalog.AllSpecs)
                {
                    if (AppliedRuneIconGuids.Contains(spec.RuneGuid))
                        continue;

                    if (!CachedRuneSprites.TryGetValue(spec.RuneGuid, out var sprite) || sprite == null)
                        continue;

                    if (!ctx.TryFindWrapperImpl(new AssetGuid { Value = spec.RuneGuid }, out var wrapperBase, true) || wrapperBase == null)
                        continue;

                    var itemAsset = wrapperBase.TryCast<HeroItemDataAsset>();
                    if (itemAsset == null)
                        continue;

                    itemAsset.ItemIcon = sprite;
                    itemAsset.ItemTexture = sprite;
                    AppliedRuneIconGuids.Add(spec.RuneGuid);
                    ++newlyApplied;
                }

                if (newlyApplied > 0)
                {
                    _runeIconsAppliedCount = AppliedRuneIconGuids.Count;
                    Write("rune-icons applied +" + newlyApplied
                        + " (" + AppliedRuneIconGuids.Count + "/" + RuneIconCatalog.AllSpecs.Length + ")");
                }
            }
            catch (Exception e)
            {
                _runeIconsFailed = true;
                LogError("rune-icons", e);
                Write("rune-icons FAILED (vanilla placeholder icons kept) " + e.GetType().Name + ": " + e.Message);
            }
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
    }
}
