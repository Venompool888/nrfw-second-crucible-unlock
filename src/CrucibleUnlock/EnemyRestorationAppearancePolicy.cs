using System;
using System.Collections.Generic;

namespace CrucibleUnlock
{
    public sealed class EnemyAppearanceBaseline
    {
        public int Index { get; }
        public string RoomSlot { get; }
        public string Key { get; }
        public string NpcTemplateName { get; }
        public long NpcTemplateGuid { get; }
        public long ViewTemplateGuid { get; }
        public string PrefabName { get; }
        public string ExpectedAvatar { get; }
        public string CostumeSource { get; }
        public bool ExpectsCostumeConfigs { get; }
        public bool IsDeadTideHumanoidBorrowed { get; }
        public string BorrowedCostumeNote { get; }
        public string OptionalOriginalBodyTarget { get; }

        public EnemyAppearanceBaseline(
            int index,
            string roomSlot,
            string key,
            string npcTemplateName,
            long npcTemplateGuid,
            long viewTemplateGuid,
            string prefabName,
            string expectedAvatar,
            string costumeSource,
            bool expectsCostumeConfigs,
            bool isDeadTideHumanoidBorrowed = false,
            string borrowedCostumeNote = null,
            string optionalOriginalBodyTarget = null)
        {
            Index = index;
            RoomSlot = roomSlot;
            Key = key;
            NpcTemplateName = npcTemplateName;
            NpcTemplateGuid = npcTemplateGuid;
            ViewTemplateGuid = viewTemplateGuid;
            PrefabName = prefabName;
            ExpectedAvatar = expectedAvatar;
            CostumeSource = costumeSource;
            ExpectsCostumeConfigs = expectsCostumeConfigs;
            IsDeadTideHumanoidBorrowed = isDeadTideHumanoidBorrowed;
            BorrowedCostumeNote = borrowedCostumeNote;
            OptionalOriginalBodyTarget = optionalOriginalBodyTarget;
        }
    }

    public readonly struct EnemyAppearanceAuditRecord
    {
        public string Key { get; }
        public string Npc { get; }
        public string View { get; }
        public string Avatar { get; }
        public string Costume { get; }
        public string Result { get; }
        public string Reason { get; }

        public EnemyAppearanceAuditRecord(string key, string npc, string view, string avatar, string costume, string result, string reason)
        {
            Key = key;
            Npc = npc;
            View = view;
            Avatar = avatar;
            Costume = costume;
            Result = result;
            Reason = reason;
        }

        public string ToLogLine() => EnemyRestorationAppearancePolicy.FormatAuditLog(Key, Npc, View, Avatar, Costume, Result, Reason);
    }

    public static class EnemyRestorationAppearancePolicy
    {
        public const string DeadTideBorrowedTag = "原生套装借用 / 待考";
        public const string LogPrefix = "[enemy-appearance]";

        public static readonly EnemyAppearanceBaseline[] Baselines =
        {
            new EnemyAppearanceBaseline(0, "1-1", "inquisitor_halberd", "npcHumanoidHalberdFighterA_DONOTUSE", 1084336240379028843L, 119240058291119044L,
                "humanoidEnemyViewBase", "humanoidEnemyViewBase", "inquisitorViewData(1179561040136451724):heroMaleInquisitor", true),
            new EnemyAppearanceBaseline(1, "2-1", "inquisitor_greatsword", "npcHumanoidGreatSwordFighterA_DONOTUSE", 3492132779696034020L, 3052168366862240214L,
                "humanoidEnemyViewBaseGreatSword", "humanoidEnemyViewBaseGreatSword", "keeperViewData(3921529471912811674):heroMaleInquisitorBlack", true),
            new EnemyAppearanceBaseline(2, "3-1", "inquisitor_bruiser", "npcRisenBruiserGoliathGreatHammer", 1476551916947896192L, 2075775989851067815L,
                "bruiserViewBase", "bruiserAvatar", "none(non-wearable-bruiser)", false,
                optionalOriginalBodyTarget: "bruiserInquisitorVariantViewBase/inquisitorBruiserAvatar/inquisitorBruiser_Material"),
            new EnemyAppearanceBaseline(3, "4-1", "keeper_greatsword", "npcHumanoidGreatSwordFighterA_DONOTUSE", 3492132779696034020L, 383052750050437675L,
                "humanoidEnemyKeeperGreatSwordViewVariant", "humanoidEnemyKeeperGreatSwordViewVariant", "native:keeperGreatSwordBossViewData:heroMaleInquisitorElite", true),
            new EnemyAppearanceBaseline(4, "3-2", "keeper_sword_shield_left", "npcRisenFortressBlackmouthSwordShield", 864870403553114849L, 245547919822075436L,
                "humanoidEnemyViewBase", "humanoidEnemyViewBase", "native:keeperBossViewData:heroMaleInquisitorElite", true),
            new EnemyAppearanceBaseline(5, "1-2", "inquisitor_double_daggers", "npcRisenFortressKnaveKnife", 1566415545170177120L, 3427086223859630021L,
                "humanoidEnemyViewBase", "humanoidEnemyViewBase", "inquisitorViewData(1179561040136451724):heroMaleInquisitor", true),
            new EnemyAppearanceBaseline(6, "5-1", "dead_tide_curved_sword", "npcRisenFortressWildlingSwordA", 2685015411955791552L, 4069788601314390549L,
                "humanoidEnemyViewBase", "humanoidEnemyViewBase", "native:risenSwordViewAData:heroMaleRisenKnave", true,
                isDeadTideHumanoidBorrowed: true,
                borrowedCostumeNote: DeadTideBorrowedTag + ": no weapon preview body, ViewDataOverride, or scene costume override found"),
            new EnemyAppearanceBaseline(7, "6-1", "dead_tide_great_curved_sword", "npcHumanoidGreatSwordFighterA_DONOTUSE", 3492132779696034020L, 3052168366862240214L,
                "humanoidEnemyViewBaseGreatSword", "humanoidEnemyViewBaseGreatSword", "risenGreatAxeViewAData(2296993486721618178):heroMaleBanditArmoredC", true,
                isDeadTideHumanoidBorrowed: true,
                borrowedCostumeNote: DeadTideBorrowedTag + ": no weapon preview body, ViewDataOverride, or scene costume override found"),
            new EnemyAppearanceBaseline(8, "5-2", "dead_tide_crossbow", "npcRisenFortressStalkerCrossbow", 2387481653164533623L, 4215792579854712723L,
                "humanoidEnemyViewBaseRanged", "humanoidEnemyViewBaseRanged", "native:risenCrossbowViewAData:heroMaleWretchedArcher", true,
                isDeadTideHumanoidBorrowed: true,
                borrowedCostumeNote: DeadTideBorrowedTag + ": no weapon preview body, ViewDataOverride, or scene costume override found"),
            new EnemyAppearanceBaseline(9, "7-1", "dead_tide_bruiser", "npcRisenBruiserMaulerGreatAxeA", 231941218437941599L, 2982238890988587382L,
                "risenBruiserVariantBase", "heavyBruiserBanditAvatar", "none(non-wearable-bruiser)", false,
                optionalOriginalBodyTarget: "bruiserDeadTideVariantBase/fishermanBruiserAvatar/fishermanBruiser_Material"),
            new EnemyAppearanceBaseline(10, "2-2", "inquisitor_staff", "npcHumanoidHalberdFighterA_DONOTUSE", 1084336240379028843L, 119240058291119044L,
                "humanoidEnemyViewBase", "humanoidEnemyViewBase", "inquisitorViewData(1179561040136451724):heroMaleInquisitor", true),
            new EnemyAppearanceBaseline(11, "4-2", "duelist_rapier", "npcDuelist", 3530714546651076487L, 2068748903748226794L,
                "humanoidEnemyViewBase", "humanoidEnemyViewBase", "native:duelistViewAData:heroMaleDuelist", true),
            new EnemyAppearanceBaseline(12, "6-2", "cave_greathammer", "npcTempEnemyCaves", 2560689218566558532L, 2052555454811022408L,
                "humanoidEnemyViewBase", "humanoidEnemyViewBase", "native:tempEnemyCavesViewData:heroMaleExecutioner", true),
            new EnemyAppearanceBaseline(13, "7-2", "brute_female", "DONT_USE_npcBruteFemale", 3849849111957931604L, 722855385675698443L,
                "bruteFemaleBaseVariant", "bruteFemaleBaseVariant(generic)", "generic-no-costume", false),
        };

        private static readonly Dictionary<string, EnemyAppearanceBaseline> BaselineByKey = BuildMap();

        private static Dictionary<string, EnemyAppearanceBaseline> BuildMap()
        {
            var map = new Dictionary<string, EnemyAppearanceBaseline>(Baselines.Length, StringComparer.Ordinal);
            for (int i = 0; i < Baselines.Length; ++i)
            {
                var item = Baselines[i];
                map.Add(item.Key, item);
            }
            return map;
        }

        public static bool TryGetBaseline(string key, out EnemyAppearanceBaseline baseline)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                baseline = null;
                return false;
            }
            return BaselineByKey.TryGetValue(key, out baseline);
        }

        public static bool ValidateCatalogCoverage(EnemyRestorationCatalog catalog, out string error)
        {
            error = null;
            if (catalog?.Profiles == null)
            {
                error = "Catalog or Profiles is null.";
                return false;
            }
            if (catalog.Profiles.Length != Baselines.Length)
            {
                error = $"Expected {Baselines.Length} profiles, found {catalog.Profiles.Length}.";
                return false;
            }
            for (int i = 0; i < Baselines.Length; ++i)
            {
                var b = Baselines[i];
                var p = catalog.Profiles[i];
                if (p == null || !string.Equals(p.Key, b.Key, StringComparison.Ordinal))
                {
                    error = $"Profile mismatch at index {i}: expected {b.Key}, got {p?.Key ?? "null"}.";
                    return false;
                }
                if (p.NpcTemplateGuid != b.NpcTemplateGuid ||
                    p.ViewTemplateGuid != b.ViewTemplateGuid ||
                    !string.Equals(p.PrefabName, b.PrefabName, StringComparison.Ordinal))
                {
                    error = $"Profile metadata drift at {b.Key}.";
                    return false;
                }
            }
            return true;
        }

        public static EnemyAppearanceAuditRecord EvaluateProfileAudit(
            EnemyRestorationProfile profile,
            bool snapshotAvailable,
            string observedAvatarName,
            int costumeSettingsCount,
            int nonCostumeCount,
            string faultReason = null)
        {
            if (profile == null)
                return new EnemyAppearanceAuditRecord("unknown", "unknown", "unknown", "unavailable", "unavailable", "fallback", "profile_null");

            TryGetBaseline(profile.Key, out var baseline);
            string npc = baseline != null
                ? $"{baseline.NpcTemplateName}({baseline.NpcTemplateGuid})"
                : $"guid:{profile.NpcTemplateGuid}";
            string view = $"{profile.PrefabName}@{profile.ViewTemplateGuid}";
            string costume = baseline != null
                ? (baseline.IsDeadTideHumanoidBorrowed ? $"{baseline.CostumeSource} [{DeadTideBorrowedTag}]" : baseline.CostumeSource)
                : (profile.CostumeSourceViewGuid > 0 ? $"override:{profile.CostumeSourceViewGuid}" : "native");

            if (!string.IsNullOrWhiteSpace(faultReason))
                return new EnemyAppearanceAuditRecord(profile.Key, npc, view, Sanitize(observedAvatarName, "unavailable"), costume, "fallback", faultReason);

            if (baseline == null)
                return new EnemyAppearanceAuditRecord(profile.Key, npc, view, Sanitize(observedAvatarName, "unavailable"), costume, "fallback", "missing_baseline_policy");

            if (!snapshotAvailable)
                return new EnemyAppearanceAuditRecord(profile.Key, npc, view, "unavailable", costume, "fallback", "snapshot_unavailable");

            if (profile.IsGeneric)
            {
                string genericAvatar = string.IsNullOrWhiteSpace(observedAvatarName) ? "missing" : observedAvatarName;
                if (string.IsNullOrWhiteSpace(observedAvatarName))
                    return new EnemyAppearanceAuditRecord(profile.Key, npc, view, genericAvatar, costume, "fallback", "missing_generic_root");
                return new EnemyAppearanceAuditRecord(profile.Key, npc, view, genericAvatar, costume, "ok", "verified_generic_baseline");
            }

            if (string.IsNullOrWhiteSpace(observedAvatarName))
                return new EnemyAppearanceAuditRecord(profile.Key, npc, view, "missing", costume, "fallback", "avatar_component_missing");

            if (baseline.ExpectsCostumeConfigs && costumeSettingsCount <= 0)
                return new EnemyAppearanceAuditRecord(profile.Key, npc, view, observedAvatarName, costume, "fallback", "missing_humanoid_costume_settings");

            if (profile.CostumeSourceViewGuid > 0 && nonCostumeCount > 0)
                return new EnemyAppearanceAuditRecord(profile.Key, npc, view, observedAvatarName, costume, "fallback", "unexpected_non_costume_settings");

            string costumeSummary = $"{costume}(settings={costumeSettingsCount})";
            if (baseline.IsDeadTideHumanoidBorrowed)
                return new EnemyAppearanceAuditRecord(profile.Key, npc, view, observedAvatarName, costumeSummary, "borrowed", baseline.BorrowedCostumeNote);

            string reason = baseline.OptionalOriginalBodyTarget != null
                ? $"verified_baseline(original_body_target={baseline.OptionalOriginalBodyTarget})"
                : "verified_baseline";
            return new EnemyAppearanceAuditRecord(profile.Key, npc, view, observedAvatarName, costumeSummary, "ok", reason);
        }

        public static string FormatAuditLog(string key, string npc, string view, string avatar, string costume, string result, string reason) =>
            $"{LogPrefix} key={Sanitize(key, "unknown")}; npc={Sanitize(npc, "unknown")}; view={Sanitize(view, "unknown")}; avatar={Sanitize(avatar, "unavailable")}; costume={Sanitize(costume, "none")}; result={Sanitize(result, "fallback")}; reason={Sanitize(reason, "none")}";

        private static string Sanitize(string value, string fallback)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            return value.Replace(';', ',').Replace('\r', ' ').Replace('\n', ' ').Trim();
        }
    }
}
