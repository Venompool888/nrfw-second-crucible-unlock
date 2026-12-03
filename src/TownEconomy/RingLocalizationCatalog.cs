using System;
using System.Collections.Generic;
using System.Linq;

namespace TownEconomy
{
    internal sealed record RingLocalizationSpec(
        string Key,
        long ItemGuid,
        string NameId,
        string NameEn,
        string NameZh,
        string DescriptionId,
        string DescriptionEn,
        string DescriptionZh,
        bool SyncFlavourMsg
    );

    internal sealed record ModifierLocalizationSpec(
        string Key,
        long ModifierGuid,
        long ReferenceModifierGuid,
        string BrokenVanillaId,
        string DescriptionId,
        string DescriptionEn,
        string DescriptionZh,
        int[] OrderOverrides
    );

    // Pure managed localization catalog and policy rules for unreleased rings/medallions and modifiers.
    // Zero IL2CPP/Unity dependencies so TownEconomyTests compiles and verifies it standalone.
    internal static class RingLocalizationCatalog
    {
        // Vanilla deathDefianceRing carries a valid 12-language ItemNameMsg wrapper we can clone safely as template.
        internal const long TemplateLookupRingGuid = 2048977294794254632L;

        // Vanilla bloodStone lifestealIncreased.minorModifierA carries authentic 12-language Lifesteal text.
        internal const long ReferenceLifestealModifierGuid = 1487416781218249331L;

        internal static readonly RingLocalizationSpec[] RingSpecs =
        {
            new(
                Key: "brittleRing",
                ItemGuid: 3169469747012599685L,
                NameId: "items.gear.rings.brittleRing.Name",
                NameEn: "Brittle Ring",
                NameZh: "脆裂指环",
                DescriptionId: "items.gear.rings.brittleRing.Description",
                DescriptionEn: "A fractured glass band brimming with perilous power. Boosts damage at full health and against low-health foes, at the cost of self-inflicted health loss on each strike.",
                DescriptionZh: "一枚布满裂痕却蕴含危险力量的玻璃指环。满血及面对低生命值敌人时大幅提升伤害，但每次造成伤害都会损及自身生命。",
                SyncFlavourMsg: false),
            new(
                Key: "deathDefianceRing",
                ItemGuid: 2048977294794254632L,
                NameId: "items.gear.rings.deathDefianceRing.Name",
                NameEn: "Death Defiance Ring",
                NameZh: "死亡蔑视指环",
                DescriptionId: "items.gear.rings.deathDefianceRing.Description",
                DescriptionEn: "An obsidian band forged for those who refuse to fall. Increases max health and healing received while empowering strikes as health dwindles.",
                DescriptionZh: "为不屈于死境者铸就的指环。提升最大生命值与治疗效果，并在生命值越低时赋予越强的反击伤害。",
                SyncFlavourMsg: false),
            new(
                Key: "chloranthyRing",
                ItemGuid: 4030552121549453804L,
                NameId: "items.gear.rings.chloranthyRing.Name",
                NameEn: "Chloranthy Ring",
                NameZh: "绿花指环",
                DescriptionId: "items.gear.rings.chloranthyRing.Description",
                DescriptionEn: "A ring woven with ever-blooming verdant petals. Removes sprinting stamina cost, reduces dodge stamina cost, and hastens movement.",
                DescriptionZh: "以常青绿花编织而成的指环。消除冲刺体力消耗，降低闪避体力消耗，并提升移动速度。",
                SyncFlavourMsg: false),
            new(
                Key: "ringOfTruth",
                ItemGuid: 278481757417478823L,
                NameId: "items.gear.rings.ringOfTruth.Name",
                NameEn: "Ring of Truth",
                NameZh: "真实指环",
                DescriptionId: "items.gear.rings.ringOfTruth.Description",
                DescriptionEn: "A clear-eyed signet that rewards flawless timing. Successful parries deal counter-damage, refill stamina, and restore Focus.",
                DescriptionZh: "嘉奖精准招架的徽戒。成功招架时造成反击伤害、回满体力并恢复专注。",
                SyncFlavourMsg: false),
            new(
                Key: "cerimRing",
                ItemGuid: 173035172883443704L,
                NameId: "items.gear.rings.cerimRing.Name",
                NameEn: "Cerim Ring",
                NameZh: "塞利姆指环",
                DescriptionId: "items.gear.rings.cerimRing.Description",
                DescriptionEn: "An ancient Cerim relic attuned to Focus. Amplifies damage with current Focus, grants Focus when hit, and restores stamina upon spending Focus.",
                DescriptionZh: "与专注共鸣的塞利姆古老遗物。依据当前专注提升伤害，受击时获得专注，消耗专注时恢复体力。",
                SyncFlavourMsg: false),
            new(
                Key: "fragileRebirthMedallion",
                ItemGuid: 4373770882628519412L,
                NameId: "items.gear.rings.fragileRebirthMedallion.Name",
                NameEn: "Fragile Medallion",
                NameZh: "脆弱徽章",
                DescriptionId: "items.gear.rings.fragileRebirthMedallion.Description",
                DescriptionEn: "A cracked rebirth medallion imbued with lingering vitality. Grants 5% Lifesteal on hit, while converting food healing into gradual regeneration over time.",
                DescriptionZh: "带有裂纹的重生徽章，仍残留着汲取生机之力。攻击附带 5% 生命值吸取，但食物治疗效果会随时间逐步生效。",
                SyncFlavourMsg: false),
            new(
                Key: "permanentRebirthMedallion",
                ItemGuid: 3294361336318856785L,
                NameId: "items.gear.rings.permanentRebirthMedallion.Name",
                NameEn: "Rebirth Medallion",
                NameZh: "重生徽章",
                DescriptionId: "items.gear.rings.permanentRebirthMedallion.Description",
                DescriptionEn: "An unblemished medallion of the Cerim rebirth rites. Grants 5% Lifesteal on hit alongside increased Healing and Max Health.",
                DescriptionZh: "完好无损的塞利姆重生仪式徽章。攻击附带 5% 生命值吸取，并提升治疗效果与最大生命值。",
                SyncFlavourMsg: true),
            new(
                Key: "onyxRing",
                ItemGuid: 2315762371447110771L,
                NameId: "items.gear.rings.onyxRing.Name",
                NameEn: "Onyx Ring",
                NameZh: "黑玛瑙指环",
                DescriptionId: "items.gear.rings.onyxRing.Description",
                DescriptionEn: "A storm-charged onyx band built for relentless momentum. Boosts Lightning Damage, accelerates attack speed after kills, and empowers normal attacks after charged strikes.",
                DescriptionZh: "蓄满雷霆之势的黑玛瑙指环。提升闪电伤害，击杀后提高攻速，并在蓄力攻击后强化普通攻击伤害。",
                SyncFlavourMsg: false),
        };

        internal static readonly ModifierLocalizationSpec[] ModifierSpecs =
        {
            // rebirthMedallionEnchantModifierA (StatType=5 Lifesteal, BaseValue=3275 -> 5%) shipped with null DescriptionData.Description.
            new(
                Key: "rebirthMedallionEnchantModifierA",
                ModifierGuid: 3192894269604249404L,
                ReferenceModifierGuid: ReferenceLifestealModifierGuid,
                BrokenVanillaId: null,
                DescriptionId: "enchantments.rebirthMedallionEnchant.Description",
                DescriptionEn: "Gain {0} [StatLifesteal] <b>Lifesteal</b>",
                DescriptionZh: "获得{0}[StatLifesteal]<b>生命值吸取</b>",
                OrderOverrides: new[] { 0 }),
            // spawnExplosionOnParryModifierA shipped pointing at enchantments.spawnExplosionOnDodged.Description ("on Damage Dodged").
            new(
                Key: "spawnExplosionOnParryModifierA",
                ModifierGuid: 1636531165342158226L,
                ReferenceModifierGuid: 0L,
                BrokenVanillaId: "enchantments.spawnExplosionOnDodged.Description",
                DescriptionId: "enchantments.spawnExplosionOnParry.Description",
                DescriptionEn: "Deal {0} [StatElementalDamage] <b>Elemental Blast Damage</b> on Parry",
                DescriptionZh: "成功招架时造成{0}[StatElementalDamage]<b>元素爆裂伤害</b>",
                OrderOverrides: new[] { 0 }),
        };

        internal static bool IsPlaceholderText(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return true;
            string trimmed = text.Trim();
            if (trimmed == "..." || trimmed == "…") return true;
            return trimmed.IndexOf("missing localization", StringComparison.OrdinalIgnoreCase) >= 0
                || trimmed.IndexOf("missing description", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static bool ShouldPatchMessage(
            string existingId,
            string existingEn,
            string existingZh,
            string brokenIdOverride = null)
        {
            if (string.IsNullOrWhiteSpace(existingId)) return true;
            if (!string.IsNullOrEmpty(brokenIdOverride) &&
                string.Equals(existingId, brokenIdOverride, StringComparison.Ordinal))
                return true;
            return IsPlaceholderText(existingEn) || IsPlaceholderText(existingZh);
        }

        internal static string ResolveRingName(RingLocalizationSpec spec, bool useEnglish)
        {
            if (spec == null) return string.Empty;
            return useEnglish ? spec.NameEn : spec.NameZh;
        }

        internal static string ResolveRingDescription(RingLocalizationSpec spec, bool useEnglish)
        {
            if (spec == null) return string.Empty;
            return useEnglish ? spec.DescriptionEn : spec.DescriptionZh;
        }

        internal static string ResolveModifierDescription(ModifierLocalizationSpec spec, bool useEnglish)
        {
            if (spec == null) return string.Empty;
            return useEnglish ? spec.DescriptionEn : spec.DescriptionZh;
        }

        internal static long[] AllLocalizationCatalogGuids()
        {
            var guids = new HashSet<long>
            {
                TemplateLookupRingGuid,
                ReferenceLifestealModifierGuid,
            };
            foreach (var r in RingSpecs)
                guids.Add(r.ItemGuid);
            foreach (var m in ModifierSpecs)
            {
                guids.Add(m.ModifierGuid);
                if (m.ReferenceModifierGuid != 0L)
                    guids.Add(m.ReferenceModifierGuid);
            }
            return guids.OrderBy(x => x).ToArray();
        }
    }
}
