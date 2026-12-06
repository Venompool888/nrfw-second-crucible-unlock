using System;
using System.Collections.Generic;

namespace TownEconomy
{
    internal enum RuneIconCategory
    {
        Greatshield,
        MediumShield,
        LightShield,
        TwoHandedMelee,
        PrototypeSpell,
    }

    internal sealed record RuneIconSpec(
        string Key,
        long RuneGuid,
        long ActionGuid,
        string NameZh,
        string NameEn,
        RuneIconCategory Category,
        string ResourceName
    );

    // Pure managed icon catalog for restored/unreleased shoppable runes whose vanilla assets share
    // placeholder sprites (skyfallShot, *TEMP swirl, or evade). Zero IL2CPP/Unity dependencies.
    internal static class RuneIconCatalog
    {
        internal const string ResourcePrefix = "TownEconomy.Icons.Runes.";

        internal static readonly RuneIconSpec[] AllSpecs =
        {
            // 11 Arsenal ShieldRunes (vanilla assets share skyfallShot icon)
            new("shield_pushBack", 4573976572552600279L, 1856462506922076574L, "大盾震退", "Greatshield Pushback", RuneIconCategory.Greatshield, ResourcePrefix + "shield_pushBack.png"),
            new("shield_shieldRush", 2038304841394432203L, 2419142986628841105L, "重盾冲锋", "Greatshield Rush", RuneIconCategory.Greatshield, ResourcePrefix + "shield_shieldRush.png"),
            new("shield_specialMultiHit", 324987915660506834L, 2700578419439406313L, "大盾连砸", "Greatshield Barrage", RuneIconCategory.Greatshield, ResourcePrefix + "shield_specialMultiHit.png"),
            new("shield_specialMultiHitThreeHit", 2250504576868932831L, 275304906962451527L, "大盾三连击", "Greatshield Triple Bash", RuneIconCategory.Greatshield, ResourcePrefix + "shield_specialMultiHitThreeHit.png"),
            new("shield_charge", 181307658755416007L, 1104661929174562390L, "中盾突进", "Shield Charge", RuneIconCategory.MediumShield, ResourcePrefix + "shield_charge.png"),
            new("shield_shieldThrow", 1932758997301941310L, 1926435650713038136L, "盾击挥抛", "Shield Hurl", RuneIconCategory.MediumShield, ResourcePrefix + "shield_shieldThrow.png"),
            new("shield_specialDash", 3584137397152135416L, 492988636708932084L, "盾影疾冲", "Shield Dash", RuneIconCategory.MediumShield, ResourcePrefix + "shield_specialDash.png"),
            new("shield_specialDodge", 1436646249263465568L, 2437118604898205902L, "盾步闪击", "Shield Evade", RuneIconCategory.MediumShield, ResourcePrefix + "shield_specialDodge.png"),
            new("shield_specialSlam", 868539563352394587L, 3773702639468295871L, "中盾重砸", "Shield Slam", RuneIconCategory.MediumShield, ResourcePrefix + "shield_specialSlam.png"),
            new("shield_shieldSmash", 756428970821212210L, 2391823368467527496L, "轻盾猛击", "Buckler Smash", RuneIconCategory.LightShield, ResourcePrefix + "shield_shieldSmash.png"),
            new("shield_throw", 3434208283508554389L, 1509863855119400446L, "轻盾投掷", "Buckler Throw", RuneIconCategory.LightShield, ResourcePrefix + "shield_throw.png"),

            // 4 Arsenal PlugAndPlayRunes (vanilla assets share *TEMP purple swirl placeholder)
            new("rune_doubleSlash", 2521376681474687373L, 2105226859076317425L, "双重斩击", "Double Slash", RuneIconCategory.TwoHandedMelee, ResourcePrefix + "rune_doubleSlash.png"),
            new("rune_specialWave", 3876313629377318510L, 1569163669659859075L, "裂波横扫", "Shockwave Sweep", RuneIconCategory.TwoHandedMelee, ResourcePrefix + "rune_specialWave.png"),
            new("rune_critBackstab", 959019902052665792L, 2753587733003227854L, "致命震击", "Crushing Impact", RuneIconCategory.TwoHandedMelee, ResourcePrefix + "rune_critBackstab.png"),
            new("rune_specialStompGround", 4341968543321769936L, 1882362422473101894L, "踏地震击", "Ground Stomp", RuneIconCategory.TwoHandedMelee, ResourcePrefix + "rune_specialStompGround.png"),

            // 3 Exotics PrototypeSpells (vanilla assets share evade icon)
            new("proto_delayedDamageArea", 2732087268654029007L, 291517825053101284L, "烈焰延迟爆裂", "Delayed Flame Eruption", RuneIconCategory.PrototypeSpell, ResourcePrefix + "proto_delayedDamageArea.png"),
            new("proto_waveBasedSpell", 4436657265679010306L, 1883260156094150432L, "烈焰震荡波", "Flame Shockwave", RuneIconCategory.PrototypeSpell, ResourcePrefix + "proto_waveBasedSpell.png"),
            new("proto_shortRangeProjectileSpell", 4509037407149065910L, 2990277567306550591L, "短程炽焰弹", "Short-Range Flame Bolt", RuneIconCategory.PrototypeSpell, ResourcePrefix + "proto_shortRangeProjectileSpell.png"),
        };

        internal static IReadOnlyList<long> AllRuneIconCatalogGuids()
        {
            var guids = new long[AllSpecs.Length];
            for (int i = 0; i < AllSpecs.Length; i++)
                guids[i] = AllSpecs[i].RuneGuid;
            return guids;
        }

        internal static IReadOnlyList<long> AllRuneActionIconGuids()
        {
            var guids = new long[AllSpecs.Length];
            for (int i = 0; i < AllSpecs.Length; i++)
                guids[i] = AllSpecs[i].ActionGuid;
            return guids;
        }

        internal static bool IsOverrideComplete(int appliedItemCount, int resolvedActionCount) =>
            appliedItemCount >= AllSpecs.Length && resolvedActionCount >= AllSpecs.Length;

        internal static bool TryGetSpec(long runeGuid, out RuneIconSpec spec)
        {
            foreach (var candidate in AllSpecs)
            {
                if (candidate.RuneGuid == runeGuid)
                {
                    spec = candidate;
                    return true;
                }
            }

            spec = null;
            return false;
        }

        internal static bool TryGetSpecByActionGuid(long actionGuid, out RuneIconSpec spec)
        {
            foreach (var candidate in AllSpecs)
            {
                if (candidate.ActionGuid == actionGuid)
                {
                    spec = candidate;
                    return true;
                }
            }

            spec = null;
            return false;
        }

        internal static bool ValidateCatalog(out string error)
        {
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var guids = new HashSet<long>();
            var actionGuids = new HashSet<long>();
            var resources = new HashSet<string>(StringComparer.Ordinal);

            foreach (var spec in AllSpecs)
            {
                if (string.IsNullOrWhiteSpace(spec.Key))
                {
                    error = "Empty key in RuneIconCatalog";
                    return false;
                }

                if (!keys.Add(spec.Key))
                {
                    error = $"Duplicate key in RuneIconCatalog: {spec.Key}";
                    return false;
                }

                if (spec.RuneGuid <= 0)
                {
                    error = $"Non-positive RuneGuid for {spec.Key}: {spec.RuneGuid}";
                    return false;
                }

                if (!guids.Add(spec.RuneGuid))
                {
                    error = $"Duplicate RuneGuid for {spec.Key}: {spec.RuneGuid}";
                    return false;
                }

                if (spec.ActionGuid <= 0)
                {
                    error = $"Non-positive ActionGuid for {spec.Key}: {spec.ActionGuid}";
                    return false;
                }

                if (!actionGuids.Add(spec.ActionGuid))
                {
                    error = $"Duplicate ActionGuid for {spec.Key}: {spec.ActionGuid}";
                    return false;
                }

                if (guids.Contains(spec.ActionGuid))
                {
                    error = $"ActionGuid collides with RuneGuid for {spec.Key}: {spec.ActionGuid}";
                    return false;
                }

                if (string.IsNullOrWhiteSpace(spec.NameZh) || string.IsNullOrWhiteSpace(spec.NameEn))
                {
                    error = $"Missing localized name for {spec.Key}";
                    return false;
                }

                string expectedResource = ResourcePrefix + spec.Key + ".png";
                if (!string.Equals(spec.ResourceName, expectedResource, StringComparison.Ordinal))
                {
                    error = $"Unexpected ResourceName for {spec.Key}: {spec.ResourceName} != {expectedResource}";
                    return false;
                }

                if (!resources.Add(spec.ResourceName))
                {
                    error = $"Duplicate ResourceName in RuneIconCatalog: {spec.ResourceName}";
                    return false;
                }
            }

            foreach (long actionGuid in actionGuids)
            {
                if (guids.Contains(actionGuid))
                {
                    error = $"ActionGuid collides with RuneGuid: {actionGuid}";
                    return false;
                }
            }

            error = "";
            return true;
        }
    }
}
