using System;
using System.Collections.Generic;

namespace ExcavationHub
{
    public enum FragmentCategory
    {
        CutMaps = 0,
        DismantledSystems = 1,
        CutLoreAndNpcs = 2,
        ExcavationLeads = 3,
    }

    public enum RestorationStatus
    {
        Live = 0,
        Experimental = 1,
        Placeholder = 2,
        CutUnrestorable = 3,
        LoreOnly = 4,
    }

    public enum FragmentActionKind
    {
        None = 0,
        OpenHubTab = 1,
        TeleportSpot = 2,
        SummonWillem = 3,
        ToggleThirdPerson = 4,
        SpawnFarmPlot = 5,
    }

    public readonly struct FragmentActionSpec
    {
        public FragmentActionKind Kind { get; }
        public string Label { get; }
        public string Target { get; }

        public FragmentActionSpec(FragmentActionKind kind, string label, string target)
        {
            Kind = kind;
            Label = label ?? "";
            Target = target ?? "";
        }

        public bool IsValid => Kind != FragmentActionKind.None && !string.IsNullOrEmpty(Label);
        public static readonly FragmentActionSpec None = new FragmentActionSpec(FragmentActionKind.None, "", "");
    }

    public sealed class ArchaeologicalFragment
    {
        public string Id { get; }
        public FragmentCategory Category { get; }
        public RestorationStatus Status { get; }
        public string Title { get; }
        public string Subtitle { get; }
        public string LinkedTicket { get; }
        public string LinkedHotkey { get; }
        public string[] VerifiedEvidence { get; }
        public string StoryInference { get; }
        public string WhyCutOrPlaceholder { get; }
        public FragmentActionSpec PrimaryAction { get; }
        public FragmentActionSpec SecondaryAction { get; }

        public ArchaeologicalFragment(
            string id,
            FragmentCategory category,
            RestorationStatus status,
            string title,
            string subtitle,
            string linkedTicket,
            string linkedHotkey,
            string[] verifiedEvidence,
            string storyInference,
            string whyCutOrPlaceholder,
            FragmentActionSpec primaryAction,
            FragmentActionSpec secondaryAction = default)
        {
            Id = id;
            Category = category;
            Status = status;
            Title = title;
            Subtitle = subtitle;
            LinkedTicket = linkedTicket;
            LinkedHotkey = linkedHotkey;
            VerifiedEvidence = verifiedEvidence;
            StoryInference = storyInference;
            WhyCutOrPlaceholder = whyCutOrPlaceholder;
            PrimaryAction = primaryAction;
            SecondaryAction = secondaryAction;
        }
    }

    // 24 curated archaeological fragments verified exclusively from public Build 22928553.
    public static class ArchaeologyCodexCatalog
    {
        public const int ExpectedTotalCount = 24;

        public static string CategoryTitleZh(FragmentCategory cat) => cat switch
        {
            FragmentCategory.CutMaps => "未开放地图与删减场景",
            FragmentCategory.DismantledSystems => "拆解与未实装系统",
            FragmentCategory.CutLoreAndNpcs => "未放出剧情与人物线索",
            FragmentCategory.ExcavationLeads => "待深挖遗珠",
            _ => "未分类",
        };

        public static string CategoryShortZh(FragmentCategory cat) => cat switch
        {
            FragmentCategory.CutMaps => "未开放地图",
            FragmentCategory.DismantledSystems => "拆解系统",
            FragmentCategory.CutLoreAndNpcs => "剧情人物",
            FragmentCategory.ExcavationLeads => "待深挖遗珠",
            _ => "全部",
        };

        public static string StatusBadgeZh(RestorationStatus status) => status switch
        {
            RestorationStatus.Live => "实装",
            RestorationStatus.Experimental => "实验",
            RestorationStatus.Placeholder => "占位",
            RestorationStatus.CutUnrestorable => "仅档案",
            RestorationStatus.LoreOnly => "仅档案",
            _ => "仅档案",
        };

        public static string StatusColorHex(RestorationStatus status) => status switch
        {
            RestorationStatus.Live => "#34D399",
            RestorationStatus.Experimental => "#FBBF24",
            RestorationStatus.Placeholder => "#C084FC",
            RestorationStatus.CutUnrestorable => "#F87171",
            RestorationStatus.LoreOnly => "#94A3B8",
            _ => "#94A3B8",
        };

        public static readonly ArchaeologicalFragment[] All =
        {
            // ===================== Category 1: 未开放地图与删减场景 (6) =====================
            new ArchaeologicalFragment(
                id: "ARC-MAP-01",
                category: FragmentCategory.CutMaps,
                status: RestorationStatus.Live,
                title: "法伦大教堂实景",
                subtitle: "isolaSacra/phalen/phalenChurch/cinematic.unity",
                linkedTicket: "T-056",
                linkedHotkey: "F2 → 沙盒与世界",
                verifiedEvidence: new[]
                {
                    "场景包保留完整美术与过场文件：cinematic.unity（15.48 MB，9,549 个 GameObject，3,356 个 MeshRenderer，495 个 SkinnedMeshRenderer，874 盏光源）与 Art.unity（204 GO，156 MR）。",
                    "QDB 区块 Chunk 1215342544754766171，官方出生点 phalenChurch（GUID 3178293497964778988），坐标 (1705.17, -1.10, 793.06)，包围盒 X[1664, 1904] Y[-95.1, 86.9] Z[720, 948]。",
                    "已接入 NRFWSandboxTools 隐藏景点传送表（spotId = phalen_church），支持落地漫游与 F11 纯净拍照。",
                },
                storyInference: "此地即大陆本岛举行哈罗尔国王葬礼与王室仪仗的法伦大教堂。多达 495 个蒙皮角色模型对应序章过场中肃立的哀悼者与王室卫兵。",
                whyCutOrPlaceholder: "原版仅在序章即时演算过场中加载，正常流程无法步行前往；可通过下方「传送勘探」直接进入实景。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.TeleportSpot, "传送勘探 · 法伦教堂", "phalen_church"),
                secondaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往沙盒与世界", "sandbox_tools")),

            new ArchaeologicalFragment(
                id: "ARC-MAP-02",
                category: FragmentCategory.CutMaps,
                status: RestorationStatus.Live,
                title: "凯伦山门与赛琳崖台",
                subtitle: "isolaSacra/caylen/ + faithAndFlame/selineOverlookingCaylen",
                linkedTicket: "T-056",
                linkedHotkey: "F2 → 沙盒与世界",
                verifiedEvidence: new[]
                {
                    "保留三组实景：caylenMountainGate/art/art.unity（2.26 MB，3,834 GO，1,307 MR）、caylenVista/art/art.unity（517 KB，415 GO）以及 selineOverlookingCaylen/vignette.unity（389 KB，387 GO，148 光源）。",
                    "区块 Chunk 3622033114013279124，官方出生点 mountainPassPostQuestTunnelReturn（1930613613577075987，(575.99, 90.80, 571.13)）与 launcherCaylenSelineOnLedge（4075129788266650040，(523.0, 108.5, 480.0)）。",
                    "QDB 中还残留 fortCaylenCellKey、caylenStreetKey、enemyAffixCaylenMimic、caylenScholar* 学者护甲等条目，但凯伦主城区区块本身未打入公测包。",
                },
                storyInference: "位于无名山口北侧的高山要塞名城凯伦（学者驻地、凯伦要塞监狱与大教堂）原计划是继圣礼城之后的下一大幕主舞台，赛琳曾于崖台俯瞰整座城池。",
                whyCutOrPlaceholder: "山门出口与赛琳崖台实景完整，可直接传送参观；凯伦主城内部区块尚未实装打包。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.TeleportSpot, "传送 · 凯伦山门", "caylen_mountain_gate"),
                secondaryAction: new FragmentActionSpec(FragmentActionKind.TeleportSpot, "传送 · 赛琳崖台", "caylen_seline_ledge")),

            new ArchaeologicalFragment(
                id: "ARC-MAP-03",
                category: FragmentCategory.CutMaps,
                status: RestorationStatus.Live,
                title: "丘陵旧洞穴 C（成品实景）",
                subtitle: "isolaSacra/hills/hillsCaveC/artHillsCaveCDefault.unity",
                linkedTicket: "T-056",
                linkedHotkey: "F2 → 沙盒与世界",
                verifiedEvidence: new[]
                {
                    "完整美术成品洞窟：artHillsCaveCDefault.unity（1.14 MB，2,252 GO，627 MR，24 SMR，4 光源）与 interactive.unity（72 GO，32 MR）。",
                    "Chunk hillsCaveC（GUID 2491240079019513527），边界 X[1974, 2164] Y[3.70, 80.86] Z[-1368, -1234]。",
                    "QDB 未放置官方 SpawnPoint；已从公测 22928553 blockout/customColliders/ground (4) 碰撞网格实测出平坦落点 (2045.66, 11.13, -1299.06)。",
                },
                storyInference: "低地草甸区域与可进入的 hillsCaveA / hillsCaveB 同级的第三座地下洞穴，已完成完整美术与蒙皮植被制作，但地表入口在发售前被切断。",
                whyCutOrPlaceholder: "因缺少官方 SpawnPoint 而未与地表相连；现已通过绝对坐标 + 区块预载接入沙盒传送。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.TeleportSpot, "传送勘探 · 丘陵洞穴 C", "hills_cave_c|unreleased_hills_cave_c|hillsCaveC"),
                secondaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往沙盒与世界", "sandbox_tools")),

            new ArchaeologicalFragment(
                id: "ARC-MAP-04",
                category: FragmentCategory.CutMaps,
                status: RestorationStatus.Live,
                title: "圣城建造师室内（丹诺斯工坊）",
                subtitle: "isolaSacra/sacrament/sacramentBuilderInterior/art/art.unity",
                linkedTicket: "T-056",
                linkedHotkey: "F2 → 沙盒与世界",
                verifiedEvidence: new[]
                {
                    "完整美术室内：art/art.unity（2.28 MB，810 GO，421 MR，20 光源）+ audio.unity + sacramentBuilderInteriorUpgrades/default/interactives.unity。",
                    "Chunk 342449299659623489（X[1562, 1605] Y[43.59, 85.09] Z[1058, 1097]），保留两个有效官方出生点：EntranceATeleport（1787915878912904302，(1584, 52.86, 1074)）与 EntranceBTeleport（702960925810498849）。",
                },
                storyInference: "圣礼城建造师丹诺斯（Danos）原本拥有带多阶段升级外观的独立室内工会工坊，后期为了减少读图并精简城镇动线改为露天站岗。",
                whyCutOrPlaceholder: "门口传送门在正式城镇布局中被移除，但室内场景与升级交互件仍完整留在公测包中。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.TeleportSpot, "传送勘探 · 建造师室内", "sacrament_builder_interior|builder_interior|sacramentBuilderInterior"),
                secondaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往沙盒与世界", "sandbox_tools")),

            new ArchaeologicalFragment(
                id: "ARC-MAP-05",
                category: FragmentCategory.CutMaps,
                status: RestorationStatus.Live,
                title: "无名山口双白模洞窟 & 圣城工坊白模",
                subtitle: "5 处 blockout.unity（CaveA/B、厨师、裁缝、伊姆加德小屋）",
                linkedTicket: "T-056",
                linkedHotkey: "F2 → 沙盒与世界",
                verifiedEvidence: new[]
                {
                    "mountainPassCaveA（1,270 GO，604 MR，含 enemies/loot/interactives，Spawn 1956985339593387907）与 MountainPassCaveB（342 GO，34 光源，Spawn 834020466691828584）。",
                    "圣城厨师室内（260 GO，Spawn 2518576539275281869）、裁缝室内（360 GO + 250 GO 升级白模，Spawn 2637532019597306964）。",
                    "willsFarmIrmgardHouseInterior（125 GO，Spawn 2370129916723192083），室内残留 church/MagicStone 下的 MagiStone_LOD0 网格。",
                },
                storyInference: "早期原型阶段曾为圣礼城各商户（厨师、裁缝、建造师）及无名山口支线地牢规划了独立室内空间；伊姆加德屋内留存的魔法石网格暗示此处最初复用过教堂/圣坛白模。",
                whyCutOrPlaceholder: "停留在灰白盒（blockout）阶段未做最终贴图；传送后请随时使用底部「返回圣礼城」安全脱身。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.TeleportSpot, "传送 · 无名山口洞穴 A", "blockout_mp_cave_a"),
                secondaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "查看全部 12 景点", "sandbox_tools")),

            new ArchaeologicalFragment(
                id: "ARC-MAP-06",
                category: FragmentCategory.CutMaps,
                status: RestorationStatus.CutUnrestorable,
                title: "幽灵三地：沉船墓场、晶窟与圣城住宅 C",
                subtitle: "ShipGraveyard / Grotto / playerHouseSacramentC & Market",
                linkedTicket: "Lore-Only",
                linkedHotkey: "-",
                verifiedEvidence: new[]
                {
                    "ShipGraveyard：QDB 保留 launcherShipGraveyard（2663255563737579430）、launcherShipGraveyardDeadtide（3459014322496452098）、pweReachedShipGraveyard、shipGraveyardDeadtideDocksKey（430198139270208774）与 shipGraveyardRustedKey。",
                    "Grotto：QDB 保留 21 条 destructibleGrottoCrystalTreePillar* 与 destructibleGrottoCrystalsA..D 晶树破坏件定义。",
                    "圣城住宅：场景只打包了 A/B/D/E/F/G 六处室内，独缺 C，正好对应 QDB 中无室内区块的 playerHouseSacramentC（2500 币）与 playerHouseMarketData（500 币）。",
                },
                storyInference: "「沉船墓场」原为亡潮盘踞的海岸残骸与码头区；「晶窟」是布满可破坏晶树的地下溶洞；圣礼城原计划还提供 C 号住宅及一套廉价市场摊位小屋。",
                whyCutOrPlaceholder: "公测 22928553 仅留 QDB 钥匙、传送点名与破坏件记录，没有任何对应的 .unity 地形与模型几何体，无法在客户端中还原进入。",
                primaryAction: FragmentActionSpec.None),

            // ===================== Category 2: 拆解与未实装系统 (6) =====================
            new ArchaeologicalFragment(
                id: "ARC-SYS-01",
                category: FragmentCategory.DismantledSystems,
                status: RestorationStatus.Live,
                title: "官方越肩第三人称视角",
                subtitle: "PlayerCameraMode.ThirdPerson = 4（46 字段原厂配置）",
                linkedTicket: "T-044",
                linkedHotkey: "F7",
                verifiedEvidence: new[]
                {
                    "游戏原生保留完整的 PlayerCameraMode.ThirdPerson = 4 枚举、46 字段镜头参数结构以及自动关闭 Curved World 曲面弯曲的管线。",
                    "由 NRFWThirdPerson 接入，支持纯 F7（严格屏蔽 Ctrl/Alt/Shift）即时切换并在总控台内实时微调肩位偏移、距离与视野。",
                },
                storyInference: "Moon Studios 内部确实构建过与常规斜俯视角并行的越肩第三人称镜头系统，用于过场过渡测试或备选探索模式。",
                whyCutOrPlaceholder: "正式版未开放热键入口；已完整恢复，可按 F7 或点击下方按钮直接切换。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.ToggleThirdPerson, "立即切换越肩视角", "toggle"),
                secondaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "调整镜头参数", "third_person")),

            new ArchaeologicalFragment(
                id: "ARC-SYS-02",
                category: FragmentCategory.DismantledSystems,
                status: RestorationStatus.Experimental,
                title: "3 命硬核生存模式",
                subtitle: "5 套 Survival* 系统 + resources.assets PathID 3364",
                linkedTicket: "T-051",
                linkedHotkey: "F6（启用后）",
                verifiedEvidence: new[]
                {
                    "5 个 Quantum 生存系统里已有 3 个在列，SurvivalProgressionSystem 与 SurvivalQuestProgressionSystem 已编译但未注册到 SystemSetup。",
                    "resources.assets PathID 3364 保存了 264 字节已调优的 SurvivalModeConfig：300 饥饿值上限、3 次复活、死亡掉落包裹、6 档自动生存任务，但 playerMenu.unity 移除了原版饥饿 HUD。",
                    "NRFWSurvival 默认保持安全待机（enabled=false）以免误伤主存档；可在「生存模式」页一键预约下一会话开启。",
                },
                storyInference: "原计划作为独立硬核挑战模式推出：关闭预置篝火，要求玩家管理饥饿度、在 3 条命限制内通过生存任务推进进度。",
                whyCutOrPlaceholder: "原版 UI 与注册表被摘除；为保护主存档，必须由玩家在「生存模式」分页主动勾选开启。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往生存模式页", "survival")),

            new ArchaeologicalFragment(
                id: "ARC-SYS-03",
                category: FragmentCategory.DismantledSystems,
                status: RestorationStatus.Live,
                title: "圣礼城完整种田闭环",
                subtitle: "FarmableGroundData (11.8KB) + 6 锄/6 壶 + 11 原版种子",
                linkedTicket: "T-052",
                linkedHotkey: "F2 → 农耕与家园",
                verifiedEvidence: new[]
                {
                    "Quantum 端 FarmableGroundData（11.8 KB，6 个生长阶段）与 Unity 端 FarmableCropView 均为零空桩完整代码。",
                    "客户端自带 6 套农锄/6 套水壶 3D 预制体、3 种完整作物（土豆/南瓜/番茄）及 11 个原版 SeedItemData GUID（其中 8 种在原版 QDB 中指向番茄作物资产）。",
                    "NRFWFarming 在格林尼奇处上架农具与全部 11 种种子，并支持生成不污染存档的临时可耕农田与自定义加速倍率。",
                },
                storyInference: "家园系统最初配套完整的开垦、播种、浇水与成熟采收循环，与被删减的农民商人威廉（Willem）一脉相承。",
                whyCutOrPlaceholder: "原版地图未放置任何可耕地块，也缺少可装备的农锄/水壶物品定义；现已在「农耕与家园」页补齐闭环。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.SpawnFarmPlot, "脚前生成农田地块", "spawn_plot"),
                secondaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往农耕与家园", "farming")),

            new ArchaeologicalFragment(
                id: "ARC-SYS-04",
                category: FragmentCategory.DismantledSystems,
                status: RestorationStatus.Live,
                title: "潜行刺客：0x40 贴墙敲墙与隐身",
                subtitle: "InvisibilitySystem + spectre 符文 + Sidling(0x40) + 167 AI 听觉",
                linkedTicket: "T-046",
                linkedHotkey: "F2 → 城镇与装备",
                verifiedEvidence: new[]
                {
                    "InvisibilitySystem 完整存在但未注册；spectre 隐身符文（1.5 倍背刺、1 秒破隐窗口）缺少 Timeline/VFX 绑定。",
                    "SneakingPlayerControllerPlugin（13.4 KB，含贴墙移动 Sidling 与敲墙引怪）受能力位 0x40 门控；167/183 名敌人具备听觉，171/183 的 GroupAlertRadius 为 0；处决/反击 Riposte 原仅映射 8/29 武器类。",
                },
                storyInference: "游戏曾设计了一整套偏暗杀潜行的流派循环：贴墙隐蔽、敲墙声诱、隐身切入并打出高额背刺/反击。",
                whyCutOrPlaceholder: "四环开关在发售前被逐项关闭；NRFWStealth 已全部重连并在 HeroView 上补挂隐身视觉组件。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往潜行刺客页", "stealth")),

            new ArchaeologicalFragment(
                id: "ARC-SYS-05",
                category: FragmentCategory.DismantledSystems,
                status: RestorationStatus.Live,
                title: "11 枚战盾符文乌龙与三大武器类",
                subtitle: "Shields WeaponClass=0 错标 [20,21]；双节棍 / 弩 / 太刀",
                linkedTicket: "T-047 / T-049",
                linkedHotkey: "F2 → 城镇与装备",
                verifiedEvidence: new[]
                {
                    "原版全部盾牌的 WeaponClass 均为 0，而 11 枚盾牌专属符文却被误标为兼容弓箭 [20, 21]，导致游戏内无法镶嵌到盾牌上。",
                    "QDB 保留未放出武器类：Nunchaku(32) 9 段攻击 + 模型、Crossbow(30) 4 段攻击 + 4 模型、Katana(34) 15 段攻击；另有 4 支元素箭袋因 LootItemFilter.Quiver 出现 0 次而无法掉落。",
                    "NRFWArsenal 与 NRFWWeapons 已修复 11 枚战盾符文镶嵌，并将 82 件原版未投放装备与 6 把自定义武器上架至圣礼城商人。",
                },
                storyInference: "盾牌曾拥有独立的攻击/防御符文生态，而双节棍、弩、太刀与元素箭袋属于后续扩展武库。",
                whyCutOrPlaceholder: "原版因配置错标与掉落表缺失而不可见；自定义武器（T-049）与烟斗（T-059）卸载前请注意存档安全提示。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往武器与装备页", "weapons"),
                secondaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "查看 82 件原版装备", "arsenal")),

            new ArchaeologicalFragment(
                id: "ARC-SYS-06",
                category: FragmentCategory.DismantledSystems,
                status: RestorationStatus.CutUnrestorable,
                title: "编死空桩排雷：41 职业、作弊与都市传说",
                subtitle: "ClassAPI (0xa6cde0: 32 c0 c3) / ExecuteCheat (0x9d7000) / EventCalendar",
                linkedTicket: "T-058 / T-060",
                linkedHotkey: "F2 → 职业与随从",
                verifiedEvidence: new[]
                {
                    "官方 ClassAPI 全部 9 个方法均编译为空 ret，IsClassSystemEnabled（0xa6cde0）写死 xor al, al; ret，且 0 条 QDB 职业天赋资产——因此 T-058（NRFWClasses）改用自研后端接管 20 职业 / 60 特质。",
                    "ExecuteCheatPlayerCommand（0x9d7000）与 OpenCheatItemsMenu 已编成 ret 空桩；EventCalendarDatabase（resources.assets PathID 3362）仅 60 字节、Events.Count == 0。",
                    "TreasureGoblinActivitySystem 在 OnInit（0x5e6b7e0）自禁用且 0 模型；坐骑 / 幻化 / 染色 / 理发店均为 0 资产；另有 13 枚占位空符文与 13 条 NYI/POC 空回声。",
                },
                storyInference: "社区常传言的「隐藏职业树直接解锁」「盗宝哥布林」「坐骑与幻化」在公测 22928553 中均无可用后端或模型。",
                whyCutOrPlaceholder: "属于已被编译器彻底剔除或从未提交资产的「假宝藏」；本档案专门留证排雷，避免误以为可一键开启。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "打开自研 20 职业系统", "classes")),

            // ===================== Category 3: 未放出剧情与人物线索 (6) =====================
            new ArchaeologicalFragment(
                id: "ARC-LOR-01",
                category: FragmentCategory.CutLoreAndNpcs,
                status: RestorationStatus.Placeholder,
                title: "农民威廉与「腐烂丰收」",
                subtitle: "npcWillem + npcWillemSewers + foulHarvestQuest + 935x1006 立绘",
                linkedTicket: "T-061",
                linkedHotkey: "F2 → 战斗与试炼",
                verifiedEvidence: new[]
                {
                    "QDB 保留 npcWillem（3714152329710136714）、npcWillemSewers（4145681555758573294）、圣城主低语台旁专属摊位 willem/default/art/art.unity（2.86 MB，215 GO，X[232.9..266.9] Z~160）。",
                    "存在任务包 foulHarvestQuest.nugget（2144097357044266297）、18+ 条本地化对话键、willemChoppingActionData 砍菜动作与 935×1006 手绘 2D 头像 uiDialoguePortraitWillem。",
                    "其 L1–L3 商店交互活动已被列进 StrippedAssetGuidsSet，L4–L6 货架 Groups=[] 为空，故 T-061 仅以安全展示模式召唤（移除交互控制器防止崩溃）。",
                },
                storyInference: "威廉原本是圣礼城主低语台旁的专职农产商人（与种田系统配套），支线「腐烂丰收」讲述枯萎作物污染圣城粮仓后，威廉深入（或受困于）黑沟下水道等待营救的故事。",
                whyCutOrPlaceholder: "商店交互数据在构建期被剥离，因此仅支持安全非交互展示；点击下方可直接召唤威廉近距离观察模型。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.SummonWillem, "召唤威廉安全展示", "summon_willem"),
                secondaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往悬赏与威廉页", "bounties_willem")),

            new ArchaeologicalFragment(
                id: "ARC-LOR-02",
                category: FragmentCategory.CutLoreAndNpcs,
                status: RestorationStatus.Experimental,
                title: "圣城竞技场大师与绞刑架混战",
                subtitle: "arenaMasterData + 1024x971 立绘 + sacramentAGallowsFFAZoneStrategy",
                linkedTicket: "T-053",
                linkedHotkey: "F2 → 战斗与试炼",
                verifiedEvidence: new[]
                {
                    "保留两位 NPC 变体（npcArenaMasterSacrament / npcArenaMasterArena）、2 套 3D 模型、10 条对话、1024×971 头像 uiDialoguePortraitArenaMaster 与独占护甲 heroArenaMasterArmorSetData（1214747862514311865）。",
                    "引擎完整包含 DuelArenaDirector（45.7 KB）、2v2 DuelUIHUD（41.8 KB）、sacramentAGallowsFFAZoneStrategy、RoundBasedArenaDirector（26.8 KB）及世界事件 weSacramentArenaIsOpen。",
                    "但独立竞技场地图未打包（仅留 spatialRoomSacramentArena.asset），且 arenaPickupData / arenaDangerZoneData 的 ViewData 为 0。",
                },
                storyInference: "圣礼城原本拥有由竞技场大师主持的官方决斗角斗场，随世界事件动态开放，连接圣城 PvE 与有组织的 1v1/2v2 对决。",
                whyCutOrPlaceholder: "竞技场大师护甲与 NPC 召唤在单人下完全可用；决斗与绞刑架 FFA 属于联机玩法，本地测试场缺少独立出生点地图。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往竞技场与决斗页", "pvp_arena")),

            new ArchaeologicalFragment(
                id: "ARC-LOR-03",
                category: FragmentCategory.CutLoreAndNpcs,
                status: RestorationStatus.Live,
                title: "背誓人谱系：比沃里克更早的元老 Boss",
                subtitle: "CharacterType.Executioner = 1 / Darak 继承 ExecutionerView",
                linkedTicket: "CrucibleUnlock",
                linkedHotkey: "F2 → 战斗与试炼",
                verifiedEvidence: new[]
                {
                    "CharacterType 枚举中 Executioner=1、ExecutionerShield=2 排在野狼与撕裂者沃里克之前；达拉克（Darak）的双形态反而继承自 ExecutionerView 及其受击/移动配置。",
                    "保留独立配音开关 VoiceCharacter/TheExecutioner 与 3 个孤立盾击动作（executionerShieldBeingThrownData 等），但原版配置中 IsBoss=false、BossBattleType=0 且阵营词缀错配。",
                    "CrucibleUnlock 已修复其第二试炼关底与第五试炼第 6 波 Boss 血条、名称与接线。",
                },
                storyInference: "背誓人（刽子手）是 Moon Studios 最早一批原型 Boss——达拉克是在他基础上衍生出来的；后期他被移入被禁用的第二试炼，但身上仍留着早期复生者阵营标签。",
                whyCutOrPlaceholder: "原版第二试炼与 Boss 接线未收尾；现已在塞利姆试炼中完整恢复可战。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "查看试炼与 Boss 状态", "crucible")),

            new ArchaeologicalFragment(
                id: "ARC-LOR-04",
                category: FragmentCategory.CutLoreAndNpcs,
                status: RestorationStatus.Live,
                title: "守誓者三人议会与第五试炼车轮战",
                subtitle: "AiCoordinatorSystem::UpdateKeepers (0x05B12E30) + 7 bossRush*",
                linkedTicket: "T-050",
                linkedHotkey: "F2 → 战斗与试炼",
                verifiedEvidence: new[]
                {
                    "已编译的 AiCoordinatorSystem::UpdateKeepers（0x05B12E30，BossBattleType=110）用于协同指挥两名剑盾守誓者与一名大剑守誓者：含闪现闪避（keeperBlinkDodgeLeft/Right）、双剑盾抓取（2830999542154224409）衔接大剑处决（1484833376915808628）。",
                    "客户端还保留 3 份未使用的 Boss ViewData、头像 uiDialoguePortraitKeeper、7 套 bossRush* 导演与被标记为 Unknown 的完整试炼房 infiniteDungeonArenaF1FloorData（379 GO，含火球灾害）。",
                },
                storyInference: "教会守誓者原本是一场精心编排的三人协同 Boss 战（双盾控场压制，大剑完成处决），后来拆分为常规精英怪。",
                whyCutOrPlaceholder: "第五试炼车轮战与隐藏 ArenaF1 房已由 T-050 恢复；三人议会协调器因缺独立遭遇编排在 UI 中标注为考古说明。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往试炼状态页", "crucible"),
                secondaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往 Boss 重战页", "boss_rematch")),

            new ArchaeologicalFragment(
                id: "ARC-LOR-05",
                category: FragmentCategory.CutLoreAndNpcs,
                status: RestorationStatus.CutUnrestorable,
                title: "凯伦大教堂的「肉王」与拟态怪",
                subtitle: "UpdateMeatKing (0x05B13C60) + launcherCaylenCathedralMeatKingBoss",
                linkedTicket: "Lore-Only",
                linkedHotkey: "-",
                verifiedEvidence: new[]
                {
                    "GameAssembly.dll 编译保留三阶段 Boss 协同器 AiCoordinatorSystem::UpdateMeatKing（0x05B13C60）。",
                    "QDB 保留 WorldSpawnPointDataAsset launcherCaylenCathedralMeatKingBoss（GUID 1418306979846481625，坐标 (2002, 95.5, -763)）以及词缀 enemyAffixCaylenMimic。",
                    "全包内 0 个 MeatKing NPC 定义、0 个 3D 模型、0 段动画资产。",
                },
                storyInference: "尚未开放的凯伦章节核心关底 Boss 是一尊盘踞在凯伦大教堂中的三阶段瘟疫血肉君王，周围由凯伦拟态怪守卫。",
                whyCutOrPlaceholder: "只有 C++ 协同逻辑与一个空坐标点，完全没有模型与动作资产，属于纯代码考古证据，不可在当前版本生成。",
                primaryAction: FragmentActionSpec.None),

            new ArchaeologicalFragment(
                id: "ARC-LOR-06",
                category: FragmentCategory.CutLoreAndNpcs,
                status: RestorationStatus.Live,
                title: "兰道夫失落的悬赏：冥使、血红与盲眼洞鱼",
                subtitle: "ReaperHammer / TheRedKnife / BruteFemale / rawCod / 176 头像",
                linkedTicket: "T-061",
                linkedHotkey: "F2 → 战斗与试炼",
                verifiedEvidence: new[]
                {
                    "5 名零投放原生精英/Boss：冥使 npcBountyReaperHammer（闪现+幽灵尖刺+魔法投掷）、血红 npcBountyTheRedKnife（匕首+副手弩+炸弹陷阱）、三阶段囚犯巨人 npcRivenTwinsBounty、女性蛮兽旧预设 DONT_USE_npcBruteFemale（9 招）、洞窟临时巨锤 npcTempEnemyCaves（6 招）。",
                    "未放出物品文本：rawCod（「来自无光深潭、血肉半透明的盲眼鱼」）、3 种禽蛋（capercaillieEgg / chickenEgg / turkeyEgg）以及 176 张含序章船员/4 位演说家/提尔商人的 2D 头像。",
                },
                storyInference: "兰道夫的悬赏榜最初拥有多位定制招式的命名刺客与收割者；同时圣岛生态还规划过地下盲鱼垂钓、家禽养殖以及更庞大的教会演说家议会。",
                whyCutOrPlaceholder: "4 项核心未放出悬赏已由 NRFWBountiesWillem 恢复，可随时在「战斗与试炼」页接取狩猎并领取赏金。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往隐藏悬赏狩猎", "bounties_willem")),

            // ===================== Category 4: 待深挖遗珠 (6) =====================
            new ArchaeologicalFragment(
                id: "ARC-EXC-01",
                category: FragmentCategory.ExcavationLeads,
                status: RestorationStatus.Live,
                title: "遗珠①：「丘陵洞穴 C」与「建造师室内」补齐",
                subtitle: "hillsCaveC (2,252 GO) + sacramentBuilderInterior (810 GO)",
                linkedTicket: "T-056 Wave 1",
                linkedHotkey: "F2 → 沙盒与世界",
                verifiedEvidence: new[]
                {
                    "公测 22928553 中两处成品美术场景均已验证有效 Chunk GUID 与安全落点坐标。",
                    "建造师室内使用官方 SpawnPoint 1787915878912904302（(1584, 52.86, 1074)）；丘陵洞穴 C 使用实测平面碰撞网格坐标 (2045.66, 11.13, -1299.06)。",
                },
                storyInference: "这两处是最接近正式发售品质却被临时切断入口的遗留场景，探索观感远超普通白模洞窟。",
                whyCutOrPlaceholder: "已纳入本轮 Wave 1 挖掘更新并同步对接 SandboxTools 传送表，点击下方可直接尝试传送。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.TeleportSpot, "传送 · 建造师室内", "sacrament_builder_interior|builder_interior|sacramentBuilderInterior"),
                secondaryAction: new FragmentActionSpec(FragmentActionKind.TeleportSpot, "传送 · 丘陵洞穴 C", "hills_cave_c|unreleased_hills_cave_c|hillsCaveC")),

            new ArchaeologicalFragment(
                id: "ARC-EXC-02",
                category: FragmentCategory.ExcavationLeads,
                status: RestorationStatus.Live,
                title: "遗珠②：三档「家园炼金台」蓝图（纯原版 GUID）",
                subtitle: "apprentice / adept / grandmasterAlchemyTable（14 条 QDB 资产）",
                linkedTicket: "T-073",
                linkedHotkey: "F2 → 城镇与装备",
                verifiedEvidence: new[]
                {
                    "公测 22928553 完整保留 14 条 QDB 资产：3 套 HouseInventoryItemDataAsset、3 张蓝图、3 套 HouseGenericItemDataAsset、3 套带 3D 模型的 EntityViewDataAsset，以及 alchemyTableCraftingActionData（GUID 2754191261426142888，CraftingStation=4）。",
                    "全部使用纯原版 GUID（卸载零污染风险），T-073 已通过 NRFWTownEconomy 在马克奥斯商店上架并支持单机 L1-L6 旧档补货。",
                },
                storyInference: "原本玩家可以在自家房屋中摆放学徒/熟手/宗师三档炼金台直接配药，无需每次跑回马科斯摊位。",
                whyCutOrPlaceholder: "已通过 T-073 纳入 NRFWTownEconomy 实装（马克奥斯全档位图纸上架），可直接购买并在家园建造使用。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "查看城镇经济与商店", "town_economy")),

            new ArchaeologicalFragment(
                id: "ARC-EXC-03",
                category: FragmentCategory.ExcavationLeads,
                status: RestorationStatus.Live,
                title: "遗珠③：「女性蛮兽旧预设」与「洞窟巨锤」悬赏扩展",
                subtitle: "DONT_USE_npcBruteFemale (9 招) & npcTempEnemyCaves (6 招)",
                linkedTicket: "T-073",
                linkedHotkey: "F2 → 战斗与试炼",
                verifiedEvidence: new[]
                {
                    "DONT_USE_npcBruteFemale（GUID 3849849111957931604）拥有 9 个与现役母兽 0 重叠的独立动作；npcTempEnemyCaves（GUID 2560689218566558532）拥有 6 个独立巨锤招式。",
                    "二者在公测 22928553 中均自带完整模型与动作配置，T-073 已作为第 5、第 6 号悬赏接入 NRFWBountiesWillem。",
                },
                storyInference: "这两名敌人保留了早期版本中截然不同的近战压迫节奏，是现役图鉴里完全遇不到的隐藏变体。",
                whyCutOrPlaceholder: "已通过 T-073 扩展为第 5/6 号可接取悬赏，前往「战斗与试炼 → 悬赏·舒适度·Willem」即可直接召唤交战。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往悬赏与狩猎页", "bounties_willem")),

            new ArchaeologicalFragment(
                id: "ARC-EXC-04",
                category: FragmentCategory.ExcavationLeads,
                status: RestorationStatus.Live,
                title: "遗珠④：官方预告片精选 12 处快传机位",
                subtitle: "Assets/trailers/**/*.launcher（world_assets_all）",
                linkedTicket: "T-073",
                linkedHotkey: "F2 → 沙盒与世界",
                verifiedEvidence: new[]
                {
                    "公测 22928553 的 world_assets_all 仍完整保留官方预告片与实机演示专用快传点（Assets/trailers/**/*.launcher & ignDemoStart）。",
                    "T-073 已精选 12 处最具代表性的预告片/演示机位接入 NRFWSandboxTools，可配合 Debug 相机、时间缩放与 F11 纯净拍照模式一键巡礼。",
                },
                storyInference: "这些机位记录了 Moon Studios 历次预告片与演示实录中最具戏剧张力的取景构图。",
                whyCutOrPlaceholder: "已通过 T-073 纳入 NRFWSandboxTools「[预告片]」机位清单，打开沙盒录片与传送页即可一键传送。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "打开沙盒拍照工具", "sandbox_tools")),

            new ArchaeologicalFragment(
                id: "ARC-EXC-05",
                category: FragmentCategory.ExcavationLeads,
                status: RestorationStatus.Live,
                title: "遗珠⑤：宠物狗「卡斯珀」狗窝拉扯互动与圣诞老人彩蛋",
                subtitle: "npcDogPetC_Casper + 4 组宠物互动 Action + npcSanta (1319142097715390244)",
                linkedTicket: "T-073",
                linkedHotkey: "F2 → 职业与随从",
                verifiedEvidence: new[]
                {
                    "NRFWAllies 可召唤卡斯珀并触发 180 秒 PetDogStatusModifierA，同时 T-073 已接线 4 个原生互动 Action（进狗窝/狗窝休憩/拉扯互动/求关注：1742406893802305024 等）。",
                    "此外还将公测隐藏彩蛋 npcSanta（1319142097715390244）接入同页按钮，且全程拦截存档序列化以防污染源档。",
                },
                storyInference: "卡斯珀原本不仅是跟随宠物，还支持在家园狗窝休息并与玩家产生更自然的物理拉扯互动。",
                whyCutOrPlaceholder: "已通过 T-073 实装到「职业与随从 → 佣兵与宠物狗」页面，召唤宠物后即可直接触发全部互动或召唤圣诞老人。",
                primaryAction: new FragmentActionSpec(FragmentActionKind.OpenHubTab, "前往友军与宠物狗页", "allies")),

            new ArchaeologicalFragment(
                id: "ARC-EXC-06",
                category: FragmentCategory.ExcavationLeads,
                status: RestorationStatus.CutUnrestorable,
                title: "遗珠⑥：被隐藏的符文工坊台与 96 件无模家具档案",
                subtitle: "apprenticeRuneTable + 96 条无 3D 预制体家园物品记录",
                linkedTicket: "Lore-Only",
                linkedHotkey: "-",
                verifiedEvidence: new[]
                {
                    "QDB 保留英文描述的 apprenticeRuneTable（\"Used to craft basic runes\"，用于制作基础符文）与共计 96 件未汉化家园装饰/家具条目。",
                    "逐项核验 ViewPrefabRef 确认这 96 件物品在公测 22928553 中均无 3D 模型与贴图预制体，仅存文本与数据表定义。",
                },
                storyInference: "早期的家园系统曾规划过室内自行锻造基础符文的「符文台」以及规模大得多的家具装潢目录。",
                whyCutOrPlaceholder: "因缺少 3D 预制体，若强行生成只会出现空气占位，故作为纯文字考古档案收录于此。",
                primaryAction: FragmentActionSpec.None),
        };

        public static List<ArchaeologicalFragment> Filter(int categoryFilter, string query)
        {
            var list = new List<ArchaeologicalFragment>(All.Length);
            string q = string.IsNullOrWhiteSpace(query) ? "" : query.Trim();

            for (int i = 0; i < All.Length; i++)
            {
                var frag = All[i];
                if (categoryFilter >= 0 && (int)frag.Category != categoryFilter)
                    continue;

                if (q.Length > 0 && !MatchesQuery(frag, q))
                    continue;

                list.Add(frag);
            }

            return list;
        }

        public static int CountByCategory(FragmentCategory category)
        {
            int count = 0;
            for (int i = 0; i < All.Length; i++)
            {
                if (All[i].Category == category) count++;
            }
            return count;
        }

        private static bool MatchesQuery(ArchaeologicalFragment frag, string q)
        {
            if (ContainsCI(frag.Id, q) ||
                ContainsCI(frag.Title, q) ||
                ContainsCI(frag.Subtitle, q) ||
                ContainsCI(frag.LinkedTicket, q) ||
                ContainsCI(frag.StoryInference, q) ||
                ContainsCI(frag.WhyCutOrPlaceholder, q))
            {
                return true;
            }

            for (int i = 0; i < frag.VerifiedEvidence.Length; i++)
            {
                if (ContainsCI(frag.VerifiedEvidence[i], q))
                    return true;
            }
            return false;
        }

        private static bool ContainsCI(string text, string query) =>
            !string.IsNullOrEmpty(text) && text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
    }
}
