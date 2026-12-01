using System.Collections.Generic;

namespace Classes
{
    internal sealed class TraitDefinition
    {
        internal string Id { get; }
        internal int SlotIndex { get; }
        internal string NameEn { get; }
        internal string NameZh { get; }
        internal string SummaryZh { get; }
        internal int MaxRank { get; }
        internal StatEffectSpec[] Effects { get; }

        internal TraitDefinition(string id, int slotIndex, string nameEn, string nameZh, string summaryZh, int maxRank, params StatEffectSpec[] effects)
        {
            Id = id;
            SlotIndex = slotIndex;
            NameEn = nameEn;
            NameZh = nameZh;
            SummaryZh = summaryZh;
            MaxRank = maxRank;
            Effects = effects;
        }
    }

    internal sealed class ClassDefinition
    {
        // Exact integer value matching Il2CppQuantum.CharacterClass
        internal int EnumId { get; }
        internal string EnumName { get; }
        internal string NameEn { get; }
        internal string NameZh { get; }
        internal string RoleZh { get; }
        internal StatEffectSpec InnateEffect { get; }
        internal TraitDefinition[] Traits { get; }

        internal ClassDefinition(int enumId, string enumName, string nameEn, string nameZh, string roleZh,
            StatEffectSpec innateEffect, TraitDefinition[] traits)
        {
            EnumId = enumId;
            EnumName = enumName;
            NameEn = nameEn;
            NameZh = nameZh;
            RoleZh = roleZh;
            InnateEffect = innateEffect;
            Traits = traits;
        }
    }

    // 20 curated classes aligned 1:1 with official Il2CppQuantum.CharacterClass enum values, with 3 trait slots each (60 total traits).
    internal static class ClassesCatalog
    {
        private static StatEffectSpec Pct(int stat, double val, string label) => new(stat, ClassesPolicy.ModPercentage, val, label);
        private static StatEffectSpec Base(int stat, double val, string label) => new(stat, ClassesPolicy.ModBase, val, label);

        internal static readonly ClassDefinition[] All =
        {
            // 1. Necromancer (35)
            new(35, "Necromancer", "Necromancer", "死灵法师", "暗影契约与生命汲取，擅长符文消耗循环",
                Pct(ClassesPolicy.StatMaxFocus, 0.06, "最大专注"),
                new[]
                {
                    new TraitDefinition("necro_t1", 0, "Soul Siphon", "噬魂汲取", "命中汲取生命并强化专注获取", 4,
                        Base(ClassesPolicy.StatLifesteal, 0.015, "吸血"),
                        Pct(ClassesPolicy.StatFocusGain, 0.04, "专注获取")),
                    new TraitDefinition("necro_t2", 1, "Grim Conduit", "幽冥导管", "提升符文伤害并降低专注消耗", 3,
                        Pct(ClassesPolicy.StatRuneDamage, 0.06, "符文伤害"),
                        Pct(ClassesPolicy.StatFocusCost, -0.05, "专注消耗")),
                    new TraitDefinition("necro_t3", 2, "Blight Vessel", "枯萎之躯", "扩展专注上限并增强疫毒威力", 3,
                        Pct(ClassesPolicy.StatMaxFocus, 0.07, "最大专注"),
                        Pct(ClassesPolicy.StatPlagueDamage, 0.06, "瘟疫伤害")),
                }),

            // 2. Paladin (12)
            new(12, "Paladin", "Paladin", "圣骑士", "圣盾重甲与坚守续航，兼顾防御与神圣回复",
                Pct(ClassesPolicy.StatArmor, 0.06, "总护甲"),
                new[]
                {
                    new TraitDefinition("paladin_t1", 0, "Aegis Vow", "圣盾誓言", "提升最大生命与物理护甲", 4,
                        Pct(ClassesPolicy.StatMaxHealth, 0.05, "最大生命"),
                        Pct(ClassesPolicy.StatPhysicalArmor, 0.05, "物理护甲")),
                    new TraitDefinition("paladin_t2", 1, "Radiant Grace", "圣光恩典", "强化受治疗效果与持续生命回复", 3,
                        Pct(ClassesPolicy.StatHealing, 0.07, "治疗增幅"),
                        Base(ClassesPolicy.StatHealthRegen, 0.8, "生命回复/秒")),
                    new TraitDefinition("paladin_t3", 2, "Oath of Bastion", "壁垒之誓", "减免承伤并提高装备负重上限", 3,
                        Pct(ClassesPolicy.StatDamageTaken, -0.04, "承受伤害"),
                        Pct(ClassesPolicy.StatEquipmentLoad, 0.07, "装备负重")),
                }),

            // 3. Assassin (15)
            new(15, "Assassin", "Assassin", "刺客", "高暴击、高爆伤与极速切入的影袭专家",
                Base(ClassesPolicy.StatCriticalDamageChance, 0.03, "暴击率"),
                new[]
                {
                    new TraitDefinition("assassin_t1", 0, "Lethal Precision", "致命精准", "大幅提升暴击率与暴击伤害", 4,
                        Base(ClassesPolicy.StatCriticalDamageChance, 0.025, "暴击率"),
                        Base(ClassesPolicy.StatCriticalDamage, 0.06, "暴击伤害")),
                    new TraitDefinition("assassin_t2", 1, "Shadowstep", "影步迅行", "加快移动速度并降低耐力消耗", 3,
                        Pct(ClassesPolicy.StatMovementSpeed, 0.04, "移动速度"),
                        Pct(ClassesPolicy.StatStaminaCost, -0.05, "耐力消耗")),
                    new TraitDefinition("assassin_t3", 2, "Silent Edge", "无声利刃", "提高护甲穿透与攻击速度", 3,
                        Base(ClassesPolicy.StatArmorPenetration, 0.05, "护甲穿透"),
                        Pct(ClassesPolicy.StatAttackSpeed, 0.035, "攻击速度")),
                }),

            // 4. Pyromancer (7)
            new(7, "Pyromancer", "Pyromancer", "烈焰术士", "专注炽焰爆发与高频火系符文输出",
                Pct(ClassesPolicy.StatFireDamage, 0.08, "火焰伤害"),
                new[]
                {
                    new TraitDefinition("pyro_t1", 0, "Cinder Mastery", "余烬精通", "强化火焰伤害与全元素增伤", 4,
                        Pct(ClassesPolicy.StatFireDamage, 0.05, "火焰伤害"),
                        Pct(ClassesPolicy.StatAllElementalDamage, 0.03, "元素伤害")),
                    new TraitDefinition("pyro_t2", 1, "Kindled Focus", "燃魂聚能", "提升专注回复与专注上限", 3,
                        Base(ClassesPolicy.StatFocusRegen, 0.45, "专注回复/秒"),
                        Pct(ClassesPolicy.StatMaxFocus, 0.07, "最大专注")),
                    new TraitDefinition("pyro_t3", 2, "Infernal Surge", "炼狱涌动", "提高符文伤害并小幅降低专注消耗", 3,
                        Pct(ClassesPolicy.StatRuneDamage, 0.06, "符文伤害"),
                        Pct(ClassesPolicy.StatFocusCost, -0.04, "专注消耗")),
                }),

            // 5. FrostMage (8)
            new(8, "FrostMage", "Frost Mage", "冰霜法师", "寒霜控场、元素护盾与稳健法术循环",
                Pct(ClassesPolicy.StatIceDamage, 0.08, "冰霜伤害"),
                new[]
                {
                    new TraitDefinition("frost_t1", 0, "Glacial Heart", "凛冬之心", "提升冰霜伤害与元素护甲", 4,
                        Pct(ClassesPolicy.StatIceDamage, 0.05, "冰霜伤害"),
                        Pct(ClassesPolicy.StatElementalArmor, 0.05, "元素护甲")),
                    new TraitDefinition("frost_t2", 1, "Crystalline Mind", "晶澈心智", "降低专注消耗并提升专注获取", 3,
                        Pct(ClassesPolicy.StatFocusCost, -0.05, "专注消耗"),
                        Pct(ClassesPolicy.StatFocusGain, 0.06, "专注获取")),
                    new TraitDefinition("frost_t3", 2, "Permafrost Ward", "永冻庇护", "减免所受伤害并强化符文伤害", 3,
                        Pct(ClassesPolicy.StatDamageTaken, -0.035, "承受伤害"),
                        Pct(ClassesPolicy.StatRuneDamage, 0.05, "符文伤害")),
                }),

            // 6. Stormbringer (9)
            new(9, "Stormbringer", "Stormbringer", "风暴使者", "雷霆连击与疾电移速，高频触发专注循环",
                Pct(ClassesPolicy.StatLightningDamage, 0.08, "雷电伤害"),
                new[]
                {
                    new TraitDefinition("storm_t1", 0, "Tempest Conduit", "雷暴导流", "强化雷电伤害与专注获取", 4,
                        Pct(ClassesPolicy.StatLightningDamage, 0.05, "雷电伤害"),
                        Pct(ClassesPolicy.StatFocusGain, 0.05, "专注获取")),
                    new TraitDefinition("storm_t2", 1, "Galeforce", "疾风迅雷", "同步提升攻击速度与移动速度", 3,
                        Pct(ClassesPolicy.StatAttackSpeed, 0.04, "攻击速度"),
                        Pct(ClassesPolicy.StatMovementSpeed, 0.04, "移动速度")),
                    new TraitDefinition("storm_t3", 2, "Arc Discharge", "电弧过载", "提高暴击率与耐力回复", 3,
                        Base(ClassesPolicy.StatCriticalDamageChance, 0.03, "暴击率"),
                        Pct(ClassesPolicy.StatStaminaRegen, 0.07, "耐力回复")),
                }),

            // 7. Plaguebearer (40)
            new(40, "Plaguebearer", "Plaguebearer", "瘟疫行者", "疫毒侵染与顽强生命续航的腐蚀战士",
                Pct(ClassesPolicy.StatPlagueDamage, 0.08, "瘟疫伤害"),
                new[]
                {
                    new TraitDefinition("plague_t1", 0, "Virulent Strain", "剧毒菌株", "大幅提升瘟疫伤害与全伤害", 4,
                        Pct(ClassesPolicy.StatPlagueDamage, 0.05, "瘟疫伤害"),
                        Pct(ClassesPolicy.StatOverallDamageDealt, 0.03, "总伤害")),
                    new TraitDefinition("plague_t2", 1, "Blighted Vitality", "腐化生机", "提升最大生命并获得吸血能力", 3,
                        Pct(ClassesPolicy.StatMaxHealth, 0.06, "最大生命"),
                        Base(ClassesPolicy.StatLifesteal, 0.02, "吸血")),
                    new TraitDefinition("plague_t3", 2, "Miasma Carapace", "瘴气甲壳", "增强元素护甲与韧性防御", 3,
                        Pct(ClassesPolicy.StatElementalArmor, 0.07, "元素护甲"),
                        Base(ClassesPolicy.StatPoiseDefense, 2.5, "韧性防御")),
                }),

            // 8. Berserker (21)
            new(21, "Berserker", "Berserker", "狂战士", "以血换伤的狂暴近战，强攻破韧且越战越勇",
                Pct(ClassesPolicy.StatPhysicalDamage, 0.06, "物理伤害"),
                new[]
                {
                    new TraitDefinition("zerk_t1", 0, "Bloodrage", "血怒狂潮", "提升物理伤害与吸血比例", 4,
                        Pct(ClassesPolicy.StatPhysicalDamage, 0.04, "物理伤害"),
                        Base(ClassesPolicy.StatLifesteal, 0.02, "吸血")),
                    new TraitDefinition("zerk_t2", 1, "Shattering Blows", "碎骨猛击", "强化削韧伤害与总输出", 3,
                        Pct(ClassesPolicy.StatPoiseDamage, 0.08, "削韧伤害"),
                        Pct(ClassesPolicy.StatOverallDamageDealt, 0.04, "总伤害")),
                    new TraitDefinition("zerk_t3", 2, "Unstoppable Fury", "狂怒不息", "增加最大生命与攻击速度", 3,
                        Pct(ClassesPolicy.StatMaxHealth, 0.07, "最大生命"),
                        Pct(ClassesPolicy.StatAttackSpeed, 0.035, "攻击速度")),
                }),

            // 9. Blademaster (33)
            new(33, "Blademaster", "Blademaster", "剑圣", "极致剑速与精准暴击的近战大师",
                Pct(ClassesPolicy.StatAttackSpeed, 0.04, "攻击速度"),
                new[]
                {
                    new TraitDefinition("blade_t1", 0, "Keen Steel", "绝影剑锋", "提升物理伤害与暴击伤害", 4,
                        Pct(ClassesPolicy.StatPhysicalDamage, 0.04, "物理伤害"),
                        Base(ClassesPolicy.StatCriticalDamage, 0.06, "暴击伤害")),
                    new TraitDefinition("blade_t2", 1, "Flowing Stance", "行云剑势", "提高攻击速度与耐力回复", 3,
                        Pct(ClassesPolicy.StatAttackSpeed, 0.035, "攻击速度"),
                        Pct(ClassesPolicy.StatStaminaRegen, 0.07, "耐力回复")),
                    new TraitDefinition("blade_t3", 2, "Razor Focus", "剑意凝神", "提升暴击率与专注获取", 3,
                        Base(ClassesPolicy.StatCriticalDamageChance, 0.035, "暴击率"),
                        Pct(ClassesPolicy.StatFocusGain, 0.06, "专注获取")),
                }),

            // 10. Monk (37)
            new(37, "Monk", "Monk", "武僧", "耐力调息、轻盈步法与内外兼修的禅武者",
                Pct(ClassesPolicy.StatStaminaRegen, 0.08, "耐力回复"),
                new[]
                {
                    new TraitDefinition("monk_t1", 0, "Inner Breath", "吐纳归元", "提升最大耐力与耐力回复", 4,
                        Pct(ClassesPolicy.StatMaxStamina, 0.06, "最大耐力"),
                        Pct(ClassesPolicy.StatStaminaRegen, 0.05, "耐力回复")),
                    new TraitDefinition("monk_t2", 1, "Tranquil Flow", "禅意流转", "加快移速并降低耐力消耗", 3,
                        Pct(ClassesPolicy.StatMovementSpeed, 0.04, "移动速度"),
                        Pct(ClassesPolicy.StatStaminaCost, -0.05, "耐力消耗")),
                    new TraitDefinition("monk_t3", 2, "Iron Palm", "铁掌明心", "强化专注回复与生命回复", 3,
                        Base(ClassesPolicy.StatFocusRegen, 0.5, "专注回复/秒"),
                        Base(ClassesPolicy.StatHealthRegen, 0.9, "生命回复/秒")),
                }),

            // 11. Cleric (4)
            new(4, "Cleric", "Cleric", "牧师", "高治疗收益、元素庇护与充沛专注储备",
                Pct(ClassesPolicy.StatHealing, 0.08, "治疗增幅"),
                new[]
                {
                    new TraitDefinition("cleric_t1", 0, "Sacred Mend", "神圣疗愈", "提升治疗增幅与持续生命回复", 4,
                        Pct(ClassesPolicy.StatHealing, 0.05, "治疗增幅"),
                        Base(ClassesPolicy.StatHealthRegen, 0.75, "生命回复/秒")),
                    new TraitDefinition("cleric_t2", 1, "Sanctuary", "圣域庇护", "提高元素护甲并降低所受伤害", 3,
                        Pct(ClassesPolicy.StatElementalArmor, 0.08, "元素护甲"),
                        Pct(ClassesPolicy.StatDamageTaken, -0.035, "承受伤害")),
                    new TraitDefinition("cleric_t3", 2, "Devout Chant", "虔诚咏唱", "扩大专注上限并加速专注回复", 3,
                        Pct(ClassesPolicy.StatMaxFocus, 0.08, "最大专注"),
                        Base(ClassesPolicy.StatFocusRegen, 0.5, "专注回复/秒")),
                }),

            // 12. Dragoon (17)
            new(17, "Dragoon", "Dragoon", "龙骑士", "重装承重、破甲强突与高韧性前排",
                Pct(ClassesPolicy.StatEquipmentLoad, 0.08, "装备负重"),
                new[]
                {
                    new TraitDefinition("dragoon_t1", 0, "Wyrmscale Harness", "龙鳞重甲", "大幅提升装备负重与物理护甲", 4,
                        Pct(ClassesPolicy.StatEquipmentLoad, 0.05, "装备负重"),
                        Pct(ClassesPolicy.StatPhysicalArmor, 0.05, "物理护甲")),
                    new TraitDefinition("dragoon_t2", 1, "Skybreaker Dive", "破空龙枪", "增强护甲穿透与削韧伤害", 3,
                        Base(ClassesPolicy.StatArmorPenetration, 0.055, "护甲穿透"),
                        Pct(ClassesPolicy.StatPoiseDamage, 0.07, "削韧伤害")),
                    new TraitDefinition("dragoon_t3", 2, "Dragonblood", "龙血体魄", "提升最大生命与韧性防御", 3,
                        Pct(ClassesPolicy.StatMaxHealth, 0.07, "最大生命"),
                        Base(ClassesPolicy.StatPoiseDefense, 2.5, "韧性防御")),
                }),

            // 13. Witch (18)
            new(18, "Witch", "Witch", "女巫", "全元素咒术精通、低耗高伤的秘术师",
                Pct(ClassesPolicy.StatAllElementalDamage, 0.06, "元素伤害"),
                new[]
                {
                    new TraitDefinition("witch_t1", 0, "Hexcraft", "秘咒编织", "强化全元素伤害与符文伤害", 4,
                        Pct(ClassesPolicy.StatAllElementalDamage, 0.04, "元素伤害"),
                        Pct(ClassesPolicy.StatRuneDamage, 0.045, "符文伤害")),
                    new TraitDefinition("witch_t2", 1, "Moonlit Pact", "月影契约", "大幅降低专注消耗并提升专注上限", 3,
                        Pct(ClassesPolicy.StatFocusCost, -0.06, "专注消耗"),
                        Pct(ClassesPolicy.StatMaxFocus, 0.08, "最大专注")),
                    new TraitDefinition("witch_t3", 2, "Coven Leech", "魔宴汲取", "附带法术吸血与专注回复", 3,
                        Base(ClassesPolicy.StatLifesteal, 0.02, "吸血"),
                        Base(ClassesPolicy.StatFocusRegen, 0.45, "专注回复/秒")),
                }),

            // 14. Archer (24)
            new(24, "Archer", "Archer", "弓箭手", "灵动游走、低耐耗射击与稳定暴击输出",
                Pct(ClassesPolicy.StatMovementSpeed, 0.04, "移动速度"),
                new[]
                {
                    new TraitDefinition("archer_t1", 0, "Hawkeye Draw", "鹰眼拉弦", "提升暴击率与物理伤害", 4,
                        Base(ClassesPolicy.StatCriticalDamageChance, 0.025, "暴击率"),
                        Pct(ClassesPolicy.StatPhysicalDamage, 0.04, "物理伤害")),
                    new TraitDefinition("archer_t2", 1, "Windrunner", "追风步法", "提高移动速度与耐力回复", 3,
                        Pct(ClassesPolicy.StatMovementSpeed, 0.035, "移动速度"),
                        Pct(ClassesPolicy.StatStaminaRegen, 0.07, "耐力回复")),
                    new TraitDefinition("archer_t3", 2, "Quick Volley", "连珠箭雨", "降低耐力消耗并加速攻击", 3,
                        Pct(ClassesPolicy.StatStaminaCost, -0.055, "耐力消耗"),
                        Pct(ClassesPolicy.StatAttackSpeed, 0.035, "攻击速度")),
                }),

            // 15. Rogue (25)
            new(25, "Rogue", "Rogue", "盗贼", "轻装灵巧、嗜血追击与高机动偷袭",
                Pct(ClassesPolicy.StatStaminaCost, -0.05, "耐力消耗"),
                new[]
                {
                    new TraitDefinition("rogue_t1", 0, "Cutpurse Agility", "巧手捷步", "降低耐力消耗并提升移动速度", 4,
                        Pct(ClassesPolicy.StatStaminaCost, -0.035, "耐力消耗"),
                        Pct(ClassesPolicy.StatMovementSpeed, 0.03, "移动速度")),
                    new TraitDefinition("rogue_t2", 1, "Wicked Strike", "狡诈背刺", "提升暴击伤害与暴击率", 3,
                        Base(ClassesPolicy.StatCriticalDamage, 0.08, "暴击伤害"),
                        Base(ClassesPolicy.StatCriticalDamageChance, 0.03, "暴击率")),
                    new TraitDefinition("rogue_t3", 2, "Sanguine Blade", "猩红匕锋", "强化吸血并增加最大耐力", 3,
                        Base(ClassesPolicy.StatLifesteal, 0.025, "吸血"),
                        Pct(ClassesPolicy.StatMaxStamina, 0.07, "最大耐力")),
                }),

            // 16. Wraith (16)
            new(16, "Wraith", "Wraith", "幽灵", "幽影疾行、魂能回流与灵体抗性",
                Pct(ClassesPolicy.StatFocusGain, 0.08, "专注获取"),
                new[]
                {
                    new TraitDefinition("wraith_t1", 0, "Spectral Drift", "幽魂滑步", "提升移动速度与最大专注", 4,
                        Pct(ClassesPolicy.StatMovementSpeed, 0.03, "移动速度"),
                        Pct(ClassesPolicy.StatMaxFocus, 0.06, "最大专注")),
                    new TraitDefinition("wraith_t2", 1, "Soul Harvest", "灵魂收割", "强化专注获取与生命汲取", 3,
                        Pct(ClassesPolicy.StatFocusGain, 0.06, "专注获取"),
                        Base(ClassesPolicy.StatLifesteal, 0.02, "吸血")),
                    new TraitDefinition("wraith_t3", 2, "Ethereal Veil", "虚空纱幕", "提高元素护甲与全元素伤害", 3,
                        Pct(ClassesPolicy.StatElementalArmor, 0.07, "元素护甲"),
                        Pct(ClassesPolicy.StatAllElementalDamage, 0.05, "元素伤害")),
                }),

            // 17. Marauder (1)
            new(1, "Marauder", "Marauder", "掠夺者", "重手压制、充沛耐力与狂野破阵",
                Pct(ClassesPolicy.StatOverallDamageDealt, 0.04, "总伤害"),
                new[]
                {
                    new TraitDefinition("marauder_t1", 0, "Reaver Might", "劫掠蛮力", "提升总伤害与最大耐力", 4,
                        Pct(ClassesPolicy.StatOverallDamageDealt, 0.035, "总伤害"),
                        Pct(ClassesPolicy.StatMaxStamina, 0.05, "最大耐力")),
                    new TraitDefinition("marauder_t2", 1, "Brutal Momentum", "残暴冲势", "增强削韧伤害与装备负重", 3,
                        Pct(ClassesPolicy.StatPoiseDamage, 0.08, "削韧伤害"),
                        Pct(ClassesPolicy.StatEquipmentLoad, 0.07, "装备负重")),
                    new TraitDefinition("marauder_t3", 2, "Ironhide Grit", "铁皮韧志", "提高总护甲与最大生命", 3,
                        Pct(ClassesPolicy.StatArmor, 0.06, "总护甲"),
                        Pct(ClassesPolicy.StatMaxHealth, 0.06, "最大生命")),
                }),

            // 18. Fencer (3)
            new(3, "Fencer", "Fencer", "剑客", "高频突刺、精准反击与行云流水般的耐力管理",
                Pct(ClassesPolicy.StatAttackSpeed, 0.04, "攻击速度"),
                new[]
                {
                    new TraitDefinition("fencer_t1", 0, "Flashing Riposte", "疾电反刺", "加快攻速并提升暴击率", 4,
                        Pct(ClassesPolicy.StatAttackSpeed, 0.025, "攻击速度"),
                        Base(ClassesPolicy.StatCriticalDamageChance, 0.025, "暴击率")),
                    new TraitDefinition("fencer_t2", 1, "Duelist Footwork", "决斗步法", "提高耐力回复并降低耐力消耗", 3,
                        Pct(ClassesPolicy.StatStaminaRegen, 0.07, "耐力回复"),
                        Pct(ClassesPolicy.StatStaminaCost, -0.05, "耐力消耗")),
                    new TraitDefinition("fencer_t3", 2, "Needle Thrust", "穿心直刺", "提高护甲穿透与暴击伤害", 3,
                        Base(ClassesPolicy.StatArmorPenetration, 0.05, "护甲穿透"),
                        Base(ClassesPolicy.StatCriticalDamage, 0.07, "暴击伤害")),
                }),

            // 19. Lancer (23)
            new(23, "Lancer", "Lancer", "长枪手", "长兵穿甲、稳固架势与冲锋破防",
                Base(ClassesPolicy.StatArmorPenetration, 0.04, "护甲穿透"),
                new[]
                {
                    new TraitDefinition("lancer_t1", 0, "Piercing Pike", "破甲长矛", "强化护甲穿透与物理伤害", 4,
                        Base(ClassesPolicy.StatArmorPenetration, 0.035, "护甲穿透"),
                        Pct(ClassesPolicy.StatPhysicalDamage, 0.04, "物理伤害")),
                    new TraitDefinition("lancer_t2", 1, "Phalanx Guard", "方阵铁壁", "提升韧性防御与物理护甲", 3,
                        Base(ClassesPolicy.StatPoiseDefense, 2.5, "韧性防御"),
                        Pct(ClassesPolicy.StatPhysicalArmor, 0.06, "物理护甲")),
                    new TraitDefinition("lancer_t3", 2, "Relentless Charge", "疾驰突进", "增加最大耐力与削韧伤害", 3,
                        Pct(ClassesPolicy.StatMaxStamina, 0.07, "最大耐力"),
                        Pct(ClassesPolicy.StatPoiseDamage, 0.07, "削韧伤害")),
                }),

            // 20. Marksman (28) — aligned 1:1 with Il2CppQuantum.CharacterClass.Marksman = 28 (游侠/神射手)
            new(28, "Marksman", "Marksman", "神射手", "远距致命狙杀、高额爆伤与高效聚能射击",
                Base(ClassesPolicy.StatCriticalDamage, 0.08, "暴击伤害"),
                new[]
                {
                    new TraitDefinition("marksman_t1", 0, "Deadeye Sight", "死眼瞄准", "强化暴击伤害与暴击率", 4,
                        Base(ClassesPolicy.StatCriticalDamage, 0.06, "暴击伤害"),
                        Base(ClassesPolicy.StatCriticalDamageChance, 0.025, "暴击率")),
                    new TraitDefinition("marksman_t2", 1, "Trueshot Piercing", "贯甲狙击", "提升护甲穿透与总伤害", 3,
                        Base(ClassesPolicy.StatArmorPenetration, 0.05, "护甲穿透"),
                        Pct(ClassesPolicy.StatOverallDamageDealt, 0.04, "总伤害")),
                    new TraitDefinition("marksman_t3", 2, "Focused Quiver", "聚能箭囊", "提升专注获取与符文伤害", 3,
                        Pct(ClassesPolicy.StatFocusGain, 0.07, "专注获取"),
                        Pct(ClassesPolicy.StatRuneDamage, 0.06, "符文伤害")),
                }),
        };

        private static readonly Dictionary<int, ClassDefinition> ById = BuildIndex();

        private static Dictionary<int, ClassDefinition> BuildIndex()
        {
            var map = new Dictionary<int, ClassDefinition>(All.Length);
            for (int i = 0; i < All.Length; ++i)
                map[All[i].EnumId] = All[i];
            return map;
        }

        internal static bool TryGetClass(int enumId, out ClassDefinition def) => ById.TryGetValue(enumId, out def);
    }
}
