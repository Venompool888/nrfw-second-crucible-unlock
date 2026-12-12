using System;
using System.Collections.Generic;
using System.Linq;

namespace Arsenal
{
    internal sealed record ArsenalConfig(
        bool EnableShieldRunes = true,
        bool EnableBucklerBoomerang = true,
        bool ShieldRunesAnyShield = false,
        bool EnableBucklerRicochet = true,
        bool EnableShieldRuneRebalance = true,
        bool EnableShieldShockwave = true,
        bool EnableShieldViewFeedback = true,
        bool EnablePlugAndPlayRunes = true,
        bool EnableWeaponsAndQuivers = true,
        bool EnableArmor = true,
        bool EnableClearGems = true,
        bool EnableBleedSystem = true,
        bool EnableBombs = true,
        bool EnableVendorStocking = true,
        bool EnableRuneIcons = true,
        bool EnablePlagueWhip = true,
        bool EnablePlagueWhipSoftPhysics = true,
        bool EnablePlagueWhipInnatePlagueVfx = true,
        bool EnablePlagueWhipTipBonus = true,
        bool EnablePlagueWhipTelemetry = false,
        bool AllowOnlineCoop = false,
        bool OnlinePeerGate = true,
        bool UseEnglishText = false);

    internal sealed record VendorStockEntry(string Key, long ItemGuid, int Count);

    internal sealed record HookContract(string Type, string Method, string Return, string[] Args);

    internal static class ArsenalPolicy
    {
        internal const double MenuHookDelaySeconds = 0.0;
        internal const int ShelfSettleFrames = 90;
        internal const int MaxSupportedDropLevel = 21;

        internal static int ClampSupportedDropLevel(int dropLevel) =>
            dropLevel > MaxSupportedDropLevel ? MaxSupportedDropLevel : dropLevel;

        /// <summary>
        /// Mirrors Quantum.PersistentItemInstance.AdditionalContentValidation: unique items MUST use their
        /// authored UniqueItemConfig.UniqueRarity; non-unique items use the default vendor stock rarity.
        /// </summary>
        internal static int ResolveStockItemRarity(bool isUnique, int uniqueRarity, int defaultRarity) =>
            isUnique ? uniqueRarity : defaultRarity;

        /// <summary>Converts an authored 60 FPS frame index to Quantum deterministic FP raw value.</summary>
        internal static long FrameToRawFP(int frame, int frameRate = ArsenalCatalog.ActionFrameRate) =>
            (long)frame * 65536L / frameRate;

        private static readonly Dictionary<long, ShieldRuneSpec> ShieldRunesByGuid =
            ArsenalCatalog.ShieldRunes.ToDictionary(r => r.ItemGuid);

        private static readonly Dictionary<long, PlugAndPlayRuneSpec> PlugRunesByGuid =
            ArsenalCatalog.PlugAndPlayRunes.ToDictionary(r => r.ItemGuid);

        internal static bool IsShieldRune(long runeGuid) => ShieldRunesByGuid.ContainsKey(runeGuid);

        internal static bool TryGetShieldRune(long runeGuid, out ShieldRuneSpec spec) =>
            ShieldRunesByGuid.TryGetValue(runeGuid, out spec);

        internal static bool IsValidShieldType(int shieldType) =>
            shieldType == ArsenalCatalog.ShieldTypeLight ||
            shieldType == ArsenalCatalog.ShieldTypeMedium ||
            shieldType == ArsenalCatalog.ShieldTypeGreat;

        internal static bool IsShieldRuneCompatible(long runeGuid, int shieldType, bool allowAnyShield)
        {
            if (!IsValidShieldType(shieldType)) return false;
            if (!ShieldRunesByGuid.TryGetValue(runeGuid, out var spec)) return false;
            return allowAnyShield || spec.RequiredShieldType == shieldType;
        }

        // Returns true if this policy owns the compatibility decision (i.e. runeGuid is one of the 11 shield runes),
        // writing the authoritative result into compatible. Bows and all non-shields are explicitly rejected.
        internal static bool TryEvaluateRuneCompatibility(
            long runeGuid,
            int weaponClass,
            int shieldType,
            bool enableShieldRunes,
            bool allowAnyShield,
            out bool compatible)
        {
            compatible = false;
            if (!enableShieldRunes || !ShieldRunesByGuid.ContainsKey(runeGuid)) return false;
            if (weaponClass != ArsenalCatalog.WeaponClassNone || !IsValidShieldType(shieldType))
            {
                compatible = false;
                return true;
            }
            compatible = IsShieldRuneCompatible(runeGuid, shieldType, allowAnyShield);
            return true;
        }

        internal static bool IsModuleEnabled(ArsenalModule module, ArsenalConfig config)
        {
            if (config == null) return false;
            return module switch
            {
                ArsenalModule.ShieldRunes => config.EnableShieldRunes,
                ArsenalModule.PlugAndPlayRunes => config.EnablePlugAndPlayRunes,
                ArsenalModule.WeaponsAndQuivers => config.EnableWeaponsAndQuivers,
                ArsenalModule.Armor => config.EnableArmor,
                ArsenalModule.ClearGems => config.EnableClearGems,
                ArsenalModule.BleedSystem => config.EnableBleedSystem,
                ArsenalModule.Bombs => config.EnableBombs,
                ArsenalModule.PlagueWhip => config.EnablePlagueWhip,
                _ => false,
            };
        }

        internal static IReadOnlyList<VendorStockEntry> GetAllShoppableItems()
        {
            var list = new List<VendorStockEntry>();
            foreach (var r in ArsenalCatalog.ShieldRunes)
                list.Add(new VendorStockEntry(r.Key, r.ItemGuid, 1));
            foreach (var r in ArsenalCatalog.PlugAndPlayRunes)
                list.Add(new VendorStockEntry(r.Key, r.ItemGuid, 1));
            foreach (var item in ArsenalCatalog.EquipmentAndConsumables)
                list.Add(new VendorStockEntry(item.Key, item.ItemGuid, item.ShopStackCount));
            return list;
        }

        internal static IReadOnlyList<VendorStockEntry> GetVendorItems(VendorBucket vendor, ArsenalConfig config)
        {
            if (config == null || !config.EnableVendorStocking) return Array.Empty<VendorStockEntry>();
            var list = new List<VendorStockEntry>();
            if (vendor == VendorBucket.Eleanor)
            {
                if (config.EnableShieldRunes)
                    foreach (var r in ArsenalCatalog.ShieldRunes)
                        list.Add(new VendorStockEntry(r.Key, r.ItemGuid, 1));
                if (config.EnablePlugAndPlayRunes)
                    foreach (var r in ArsenalCatalog.PlugAndPlayRunes)
                        list.Add(new VendorStockEntry(r.Key, r.ItemGuid, 1));
            }
            foreach (var item in ArsenalCatalog.EquipmentAndConsumables)
            {
                if (item.Vendor == vendor && IsModuleEnabled(item.Module, config))
                    list.Add(new VendorStockEntry(item.Key, item.ItemGuid, item.ShopStackCount));
            }
            return list;
        }

        internal static HashSet<long> GetAllManagedShopGuids()
        {
            var set = new HashSet<long>();
            foreach (var entry in GetAllShoppableItems()) set.Add(entry.ItemGuid);
            return set;
        }

        internal static bool TryGetTextOverride(long itemGuid, bool english, ArsenalConfig config, out string name, out string description)
        {
            name = null;
            description = null;
            if (config == null) return false;
            if (config.EnableShieldRunes && ShieldRunesByGuid.TryGetValue(itemGuid, out var shield))
            {
                name = english ? shield.NameEn : shield.NameZh;
                description = english ? shield.DescEn : shield.DescZh;
                return true;
            }
            if (config.EnablePlugAndPlayRunes && PlugRunesByGuid.TryGetValue(itemGuid, out var plug))
            {
                string n = english ? plug.NameEnOverride : plug.NameZhOverride;
                string d = english ? plug.DescEnOverride : plug.DescZhOverride;
                if (!string.IsNullOrEmpty(n) || !string.IsNullOrEmpty(d))
                {
                    name = n;
                    description = d;
                    return true;
                }
            }
            if (config.EnablePlagueWhip && itemGuid == ArsenalCatalog.PlagueWhipItemGuid)
            {
                name = english ? ArsenalCatalog.PlagueWhipNameEn : ArsenalCatalog.PlagueWhipNameZh;
                description = english ? ArsenalCatalog.PlagueWhipDescEn : ArsenalCatalog.PlagueWhipDescZh;
                return true;
            }
            return false;
        }

        internal static IReadOnlyList<(long ItemGuid, string Key, string NameZh, string NameEn)> GetAllNameMsgTargets(ArsenalConfig config)
        {
            var list = new List<(long, string, string, string)>();
            if (config == null) return list;
            if (config.EnableShieldRunes)
                foreach (var s in ArsenalCatalog.ShieldRunes)
                    list.Add((s.ItemGuid, s.Key, s.NameZh, s.NameEn));
            if (config.EnablePlugAndPlayRunes)
                foreach (var p in ArsenalCatalog.PlugAndPlayRunes)
                    if (!string.IsNullOrEmpty(p.NameZhOverride) || !string.IsNullOrEmpty(p.NameEnOverride))
                        list.Add((p.ItemGuid, p.Key, p.NameZhOverride ?? p.NameEnOverride, p.NameEnOverride ?? p.NameZhOverride));
            if (config.EnablePlagueWhip)
                list.Add((ArsenalCatalog.PlagueWhipItemGuid, "exotic_plagueWhip", ArsenalCatalog.PlagueWhipNameZh, ArsenalCatalog.PlagueWhipNameEn));
            return list;
        }

        // Exact Harmony hook signatures audited by tools/ArsenalHookAudit.
        private const string Q = "Il2CppQuantum.";
        private const string F = "Il2CppMoon.Forsaken.";
        private const string P = "Il2CppPhoton.Realtime.";
        private const string PC = "Il2CppPhoton.Client.";
        private const string S = "Il2Cppframeworks.session.";
        internal static readonly HookContract[] Hooks =
        {
            new(Q + "SystemSetup", "CreateSystems", "Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray`1<Il2CppQuantum.SystemBase>", new[] { Q + "RuntimeConfig", Q + "SimulationConfig" }),
            new(Q + "InitializeContentSystem", "OnInit", "Void", new[] { Q + "Frame" }),
            new(Q + "ArmamentSystem", "OnInit", "Void", new[] { Q + "Frame" }),
            new(Q + "EndOfFrameSystem", "Update", "Void", new[] { Q + "Frame" }),
            new(Q + "RunesAPI+Weapon", "IsRuneCompatible", "System.Boolean", new[] { Q + "Frame", Q + "EntityRef", Q + "RuneData" }),
            new(Q + "RunesAPI+Weapon", "IsRuneCompatible", "System.Boolean", new[] { Q + "Frame", Q + "WeaponComponent*", Q + "HeroRuneData" }),
            new("Il2Cpp.HeroItemDataAsset", "GetName", "System.String", Array.Empty<string>()),
            new("Il2Cpp.HeroItemDataAsset", "GetDescription", "System.String", Array.Empty<string>()),
            new(F + "RuneScreen+__c__DisplayClass160_0", "_OnAsyncRequestsAreCompleted_b__0", "System.Boolean", new[] { Q + "Frame", Q + "EntityRef" }),
            // Plague Whip hooks
            new(F + "HeroWeaponView", "OnEquip", "Void", Array.Empty<string>()),
            new(F + "HeroWeaponView", "OnUpdate", "Void", new[] { "System.Single" }),
            new(F + "HeroWeaponView", "CleanUp", "Void", Array.Empty<string>()),
            new(F + "Effects.WeaponEnchantmentEffect", "LateUpdateTick", "Void", Array.Empty<string>()),
            new("Il2Cpp.WeaponEnchantments", "GetActiveDamageSchool", Q + "DamageSchool", new[] { Q + "Frame" }),
            // All-peers Photon capability gate hooks
            new(P + "RealtimeClient", "OpCreateRoom", "System.Boolean", new[] { P + "EnterRoomArgs" }),
            new(P + "RealtimeClient", "OpJoinRoom", "System.Boolean", new[] { P + "EnterRoomArgs" }),
            new(P + "RealtimeClient", "OpJoinOrCreateRoom", "System.Boolean", new[] { P + "EnterRoomArgs" }),
            new(P + "RealtimeClient", "OpRejoinRoom", "System.Boolean", new[] { "System.String", "Il2CppSystem.Object" }),
            new(P + "ConnectionCallbacksContainer", "OnConnectedToMaster", "Void", Array.Empty<string>()),
            new(P + "MatchMakingCallbacksContainer", "OnJoinedRoom", "Void", Array.Empty<string>()),
            new(P + "MatchMakingCallbacksContainer", "OnLeftRoom", "Void", Array.Empty<string>()),
            new(S + "SessionHandlerOnline", "OnDisconnected", "Void", new[] { P + "DisconnectCause" }),
            new(S + "SessionHandlerOnline", "OnDestroy", "Void", Array.Empty<string>()),
            new(P + "InRoomCallbacksContainer", "OnPlayerEnteredRoom", "Void", new[] { P + "Player" }),
            new(P + "InRoomCallbacksContainer", "OnPlayerLeftRoom", "Void", new[] { P + "Player" }),
            new(P + "InRoomCallbacksContainer", "OnPlayerPropertiesUpdate", "Void", new[] { P + "Player", PC + "PhotonHashtable" }),
        };
    }
}
