using MelonLoader;

namespace DarakDualBoss
{
    internal sealed class DarakDualBossConfig
    {
        private readonly MelonPreferences_Category _category;

        public MelonPreferences_Entry<bool> Enabled { get; }
        public MelonPreferences_Entry<bool> EnableSewer { get; }
        public MelonPreferences_Entry<bool> EnableCrucible { get; }
        public MelonPreferences_Entry<bool> EnablePlagueOutbreak { get; }
        public MelonPreferences_Entry<bool> TrueDualBoss { get; }
        public MelonPreferences_Entry<bool> EnableDualBossHud { get; }
        public MelonPreferences_Entry<bool> EnablePoisonPuddle { get; }
        public MelonPreferences_Entry<bool> EnableSurvivorEnrage { get; }
        public MelonPreferences_Entry<bool> EnableHeadAudio { get; }
        public MelonPreferences_Entry<bool> EnableExpandedKit { get; }
        public MelonPreferences_Entry<float> HeadHpMultiplier { get; }
        public MelonPreferences_Entry<float> HeadDamageMultiplier { get; }

        public DarakDualBossConfig()
        {
            _category = MelonPreferences.CreateCategory("NRFWDarakDualBoss", "NRFW Darak Dual Boss");

            Enabled = _category.CreateEntry(
                "enabled",
                true,
                "启用达拉克二阶段残肢双 Boss 战",
                "总开关：仅在单人离线会话还原达拉克二阶段残肢（npcDarakMutantHead）的 AI 行为与双 Boss 战斗逻辑；多人联机会话自动旁路以确保帧确定性。");

            EnableSewer = _category.CreateEntry(
                "enable_sewer",
                true,
                "下水道主线生效",
                "在下水道主线达拉克战区启用二阶段残肢双 Boss 战。");

            EnableCrucible = _category.CreateEntry(
                "enable_crucible",
                true,
                "试炼场第 4 层生效",
                "在试炼场瘟疫达拉克战区启用二阶段残肢双 Boss 战。");

            EnablePlagueOutbreak = _category.CreateEntry(
                "enable_plague_outbreak",
                true,
                "大世界瘟疫爆发生效",
                "在大世界瘟疫爆发达拉克战区启用二阶段残肢双 Boss 战。");

            TrueDualBoss = _category.CreateEntry(
                "true_dual_boss",
                true,
                "真双 Boss 胜利判定",
                "开启后需同时击杀变异本体与残肢才算通关并掉宝；关闭则采用主从制（本体死亡后残肢同步阵亡）。");

            EnableDualBossHud = _category.CreateEntry(
                "enable_dual_boss_hud",
                true,
                "双 Boss 血条 HUD",
                "在屏幕上方同时显示本体与残躯两条 Boss 血条并隐藏残肢头顶小血条。");

            EnablePoisonPuddle = _category.CreateEntry(
                "enable_poison_puddle",
                true,
                "残肢飞扑毒洼",
                "恢复原包未接入的 darakHeadPoisonPuddleData，在残肢飞扑落地时生成毒洼。");

            EnableSurvivorEnrage = _category.CreateEntry(
                "enable_survivor_enrage",
                true,
                "真双 Boss 残余狂暴",
                "真双 Boss 模式下任一方先倒下后，存活一方伤害提升 15%，残肢进入狂暴阶段。");

            EnableHeadAudio = _category.CreateEntry(
                "enable_head_audio",
                true,
                "残肢 3D 空间音效",
                "通过私有子 SoundHost 播放原包 Character 音库中的残肢生成、飞扑、挥击、受击、死亡及狂暴空间音效。");

            EnableExpandedKit = _category.CreateEntry(
                "enable_expanded_kit",
                true,
                "残肢拓展战术招式",
                "启用 9 招式全场地零盲区战术 AI（双连挥击、受击反击、远距追击飞扑、飞扑震荡环、预判瘟疫毒球、喝药/放风筝/斩杀/防发呆反制与狂暴触手突袭）。");

            HeadHpMultiplier = _category.CreateEntry(
                "head_hp_multiplier",
                DarakDualBossPolicy.DefaultHpMultiplier,
                "残肢生命倍率",
                "在默认 Boss 级生命缩放基础上叠加的倍率（0.25–5.0）。");

            HeadDamageMultiplier = _category.CreateEntry(
                "head_damage_multiplier",
                DarakDualBossPolicy.DefaultDamageMultiplier,
                "残肢伤害倍率",
                "在默认 Boss 级伤害缩放基础上叠加的倍率（0.25–4.0）。");
        }

        internal bool IsScopeEnabled(DarakEncounterScope scope) =>
            Enabled.Value &&
            DarakDualBossPolicy.IsScopeEnabled(
                scope,
                EnableSewer.Value,
                EnableCrucible.Value,
                EnablePlagueOutbreak.Value);
    }
}
