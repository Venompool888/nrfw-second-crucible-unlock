# 《恶意不息》NRFW 恢复 Mod：第二试炼、死灵法师与挖掘版

[English](README.md) · [快速安装](INSTALL-QUICK.zh-CN.md) · [下载（Releases）](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases) · [Nexus Mods](https://www.nexusmods.com/norestforthewicked/mods/108) · [版本记录](CHANGELOG.md)

《No Rest for the Wicked》（恶意不息）的非官方 MelonLoader Mod 合集：解锁第二试炼并修好遭遇战，加上第三、第四试炼，恢复游戏里没放出的死灵法师玩法、回声骑士连招和幽灵术隐身；另有一条只给维护者试验用的「挖掘版」，把更多未放出的武器、物品和系统挖出来。

![第二试炼：解锁与遭遇战修复，Build 22928553](media/header.png)

> 只支持 **Steam 公测分支（`public`）Build 22928553**，已验证的加载器是 **MelonLoader 0.7.3**。本页说的「官方公测版」都指这个版本、不装任何 Mod。

## 目录

仓库不用 GitHub Wiki，这一页就当 Wiki 首页，下面每一项都链到详细说明。

1. [下载与安装](#下载与安装)
2. [两条线：公开版和挖掘版](#两条线公开版和挖掘版)
3. [公开版相对官方公测版的改动](#公开版相对官方公测版的改动) → [详表](docs/wiki/public-line.md)
4. [挖掘版相对官方公测版的改动](#挖掘版相对官方公测版的改动) → [详表](docs/wiki/excavation-line.md)
5. [插件版本一览](#插件版本一览)
6. [联机](#联机)
7. [设置](#设置)
8. [卸载、回退与存档风险](#卸载回退与存档风险)
9. [文档目录](#文档目录)
10. [许可](#许可)

## 下载与安装

**[GitHub Releases](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases)** · **[分步安装指南](INSTALL-QUICK.zh-CN.md)**

最新可下载版是 **[`v0.11.0`](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases/tag/v0.11.0)**：试炼核心 0.11.0、死灵法师 0.26.4、弩枪组件 0.3.3。快装指南教你查 Build ID、装 MelonLoader、选 DLL、放进 `Mods` 文件夹；装好即可玩，不用先改配置。

主干上更新的版本（试炼核心 0.12.4、死灵 0.27.7 等）以及回声骑士连招、幽灵术、军械库与瘟疫之鞭、铁山靠、达拉克残肢双 Boss 等插件**还没有发布到打包下载版**，见[插件版本一览](#插件版本一览)。挖掘版没有下载包。

## 两条线：公开版和挖掘版

| | 公开版（公开线） | 挖掘版（挖掘线） |
|---|---|---|
| 是什么 | 给大家玩的版本：可联机、打磨后发布 | 维护者的沙盒：恢复和试验游戏里没放出的内容 |
| 主干分支 | [`main`](https://github.com/Venompool888/nrfw-second-crucible-unlock/tree/main) | [`excavation`](https://github.com/Venompool888/nrfw-second-crucible-unlock/tree/excavation) |
| 怎么拿到 | [Releases](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases) 下载 | 无下载包，只能用仓库工具从源码装进一份独立游戏副本 |
| 联机 | 可以（须同版本） | 强制离线 |
| 存档 | 游戏默认存档（Steam 云） | 独立存档，第一次从公开版复制，之后互不同步 |
| 插件数 | 8 | 22 |

两条线**完全独立**：主干互不合并，三个核心插件（试炼核心、死灵法师、弩枪组件）各自维护一份、各自编版本号，所以版本号只在同一条线里比较。一边的修复要带到另一边，会另开「移植」工单重做。详见[开发流程](docs/DEVELOPMENT-PROCESS.md)。

## 公开版相对官方公测版的改动

逐条细节、状态和设置见 **[公开版详表](docs/wiki/public-line.md)**。「未发布」表示只在主干、下载版里还没有。

- **第二试炼**（[详](docs/wiki/public-line.md#第二试炼)）：只在 Mod 加载时解锁，不写存档；修好献祭盆、地面血路、房间推进和沃里克二阶段等 Boss 战；在第二、第四试炼里回声上限 16 → 2000；Boss 痕迹掉落基数 300。未发布：先后献祭不同雕像的闪退修复、献祭限制、联机第 6 层改回裂魂双子、痕迹掉落和重弩连段联机时回到原版。
- **背誓人补完**（[详](docs/wiki/public-line.md#背誓人补完)）：按真 Boss 处理，血量和伤害提高，恢复未用的远程报复、喝药、徒手招和盾招。
- **第三试炼**（[详](docs/wiki/public-line.md#第三试炼)）：7 个双怪战斗房加奖励房，14 种恢复的敌人，其中法杖审判者、刺剑决斗者、洞窟重锤手、女巨汉官方没放出。
- **第四试炼**（[详](docs/wiki/public-line.md#第四试炼)）：在第四座雕像献祭。未发布的 0.12.0 起离线是「守誓者三人议会 → 背誓人 → 奖励房」，联机保持「背誓人 → 奖励房」。
- **强化重弩**（[详](docs/wiki/public-line.md#强化重弩)）：恢复射击动作和举盾键射击（手柄 LB、键鼠格挡键），随箭矢同步的开火音效（需弩枪组件）。Mod 不发武器。
- **版本角标**（[详](docs/wiki/public-line.md#版本角标与版本守卫)）：未发布。左下角显示版本；游戏版本不对时核心停用并显示红字（这一项待试玩验证）。
- **死灵法师**（[详](docs/wiki/public-line.md#死灵法师-necromancy) · [完整说明](src/Necromancy/README.md)）：恢复未放出的起尸、复活、治疗随从三枚符文和随从系统；21 枚 Boss 召唤符文由埃莉诺出售；死灵法典；幽魂外观、地底升起（未发布）、回声骑士专属出场。
- **回声骑士连招**（[详](docs/wiki/public-line.md#回声骑士连招-echocombo)）：未发布的新插件。离线时敌对回声骑士会闪现到你背后接三连横扫，连招表可自己编。
- **幽灵术**（[详](docs/wiki/public-line.md#幽灵术-spectre)）：未发布的新插件。官方本体里已有但没放出的隐身符文，埃莉诺出售；离线持续隐身、耗专注，可以移动。
- **军械库与瘟疫之鞭**（`NRFWArsenal.dll`，[详](docs/wiki/public-line.md#军械库与瘟疫之鞭-arsenal)）：未发布的新插件（待实机试玩）。移植挖掘版 82 件未放出物品（11 枚盾牌符文与专属图标、9 枚通用符文、高阶盾牌/拳套/巨斧/弓/箭袋/照明副手、6 套防具+2散件、2 爆弹、7 颗 Lv41 宝石与流血系统）、小盾回旋弹射，以及**瘟疫之鞭**（第 83 件物品，32 骨 GPU 软鞭物理、自带瘟疫特效、鞭梢甜区增伤、瘟疫符文与处决兼容）。公开初版联机房间默认关闭（`allow_online_coop = false`）。
- **铁山靠**（`TieShanKao.dll`，[详](docs/wiki/public-line.md#铁山靠-tieshankao)）：未发布的新插件（**已验证**）。`F8` 或表情轮盘空槽触发 12 秒原生骨架动作与同步拍球混音，护甲与布料物理同步跟随，纯本地视觉效果。
- **达拉克残肢双 Boss**（`NRFWDarakDualBoss.dll`，[详](docs/wiki/public-line.md#达拉克残肢双-boss-darakdualboss)）：未发布的新插件（待试玩验证）。离线单人模式恢复下水道、试炼第 4 层与大世界瘟疫爆发达拉克二阶段残肢 9 招式 AI、双血条 HUD 与 3D 音效，联机自动旁路。

## 挖掘版相对官方公测版的改动

逐条细节见 **[挖掘版详表](docs/wiki/excavation-line.md)**（`excavation` 提交 `2336fa9` 时的快照）。挖掘版不发布，下面只说明它挖出了什么。

- **挖掘模式**（[详](docs/wiki/excavation-line.md#挖掘模式强制离线--独立存档)）：游戏副本强制离线、独立存档；自检失败时所有叠加插件自动停用。
- **试炼扩展**（[详](docs/wiki/excavation-line.md#核心插件挖掘线自己的一份)）：隐藏竞技场房、13 个隐藏回声和 5 个跳层回声、**第五试炼**（七个 Boss 连战）。
- **军械库**（[详](docs/wiki/excavation-line.md#arsenal-军械库)）：82 件未放出物品进商店（已移植到公开线 `NRFWArsenal.dll`）：11 枚盾牌符文、9 枚符文、整套护甲、弓、盾、拳套、炸弹、宝石、出血系统。
- **未实装武器类**（[详](docs/wiki/excavation-line.md#weapons-未实装武器类)）：双节棍、双手重弩、太刀，共 6 把。
- **异种武器**（[详](docs/wiki/excavation-line.md#exotics-异种武器与烟斗)）：下颌钩、寒冰头骨、瘟疫之鞭（已移植进公开线 `NRFWArsenal.dll`）、4 只烟斗、捕兽夹、3 个原型火焰法术。
- **潜行**（[详](docs/wiki/excavation-line.md#stealth-潜行与幽灵术)）：幽灵术隐身、贴墙潜行和敲墙引怪、群体警觉、全近战武器处决。
- **城镇经济**（[详](docs/wiki/excavation-line.md#towneconomy-城镇经济)）：商人第 4 级、17 种未用附魔、8 枚未放出的戒指和护符、恢复符文的图标。
- **篝火与图鉴**（[详](docs/wiki/excavation-line.md#worldextras-篝火与图鉴)）：低语篝火 2–4 级、隐藏的物品图鉴页。
- **家园种田**（[详](docs/wiki/excavation-line.md#farming-家园种田)）：锄头、浇水壶、11 种种子，`F9` 开一块地。
- **生存模式**（[详](docs/wiki/excavation-line.md#survival-生存模式)）：游戏内置但锁住的硬核生存模式，默认关。
- **Boss 重战、达拉克双 Boss 与飞翼母虫**（[Boss 重战](docs/wiki/excavation-line.md#bossrematch-boss-重战与恢复招式) · [达拉克双 Boss](docs/wiki/excavation-line.md#darakdualboss-达拉克残肢双-boss) · [飞翼母虫](docs/wiki/excavation-line.md#wingedmother-飞翼母虫-boss-战)）：野外 Boss 可重战（默认关）、12 个 Boss 招式和 3 个抓投、达拉克二阶段残肢真双 Boss 战、飞翼母虫 Boss 战（及第四试炼默认开局）。
- **捷德翡翠长棍**（[详](docs/wiki/excavation-line.md#jadestaff-捷德翡翠长棍)）：自定义长棍武器（0.1.1：默认三段普攻、蓄力握持交接、双飞镖顺坡索敌与招架手感打磨）。
- **世界参数、竞技场、拍照**（[世界参数](docs/wiki/excavation-line.md#worldevents-世界参数) · [竞技场](docs/wiki/excavation-line.md#pvparena-竞技场参数) · [拍照](docs/wiki/excavation-line.md#sandboxtools-拍照模式)）：难度、经验、天气、时间倍率；决斗参数和竞技场大师护甲；`F11` 拍照模式。

> 召唤友军、悬赏与威廉、职业选择、景点传送和刷怪器等功能的代码还在，但 2026-12-05 删掉面板后**没有入口可用**，见[已装但目前没有入口的功能](docs/wiki/excavation-line.md#已装但目前没有入口的功能)。

## 插件版本一览

| 插件 | DLL | 下载版 `v0.11.0` | 公开线主干 | 挖掘线主干 |
|---|---|---|---|---|
| 试炼核心 | `CrucibleUnlock.dll` | 0.11.0 | 0.12.4 | 0.11.6 |
| 死灵法师 | `NRFWNecromancy.dll` | 0.26.4 | 0.27.7 | 0.26.8 |
| 弩枪组件（需试炼核心） | `NRFWBowgunAudioSync.dll` | 0.3.3 | 0.3.6 | 0.3.3 |
| 回声骑士连招 | `NRFWEchoCombo.dll` | — | 0.1.1 | — |
| 幽灵术 | `NRFWSpectre.dll` | — | 0.1.2 | — |
| 军械库与瘟疫之鞭 | `NRFWArsenal.dll` | — | 0.1.0（T-163） | `NRFWArsenal` 0.1.5 + `NRFWExotics` 0.1.3 |
| 铁山靠 | `TieShanKao.dll` | — | 1.2.0 | — |
| 达拉克残肢双 Boss | `NRFWDarakDualBoss.dll` | — | 0.1.0 | 0.1.1 |
| 挖掘模式与其余叠加插件 | 见[挖掘版详表](docs/wiki/excavation-line.md#插件与版本) | — | — | 各自版本（共 22 个 DLL） |

## 联机

所有玩家必须装**同版本的 Mod**，不支持没装 Mod 的访客。下载版 `v0.11.0` 联机时**第三、第四座雕像无法献祭**，修复在未发布的主干核心里（0.11.3 起）。第三、第四试炼和死灵的联机安全模式**都还没实机验证联机**；回声骑士连招联机时不运行；幽灵术的持续隐身只在离线。不保证队友复活，也不保证复活血量。各项情况见[联机总表](docs/wiki/public-line.md#联机总表)。

下载版 `v0.11.0` 的死灵 0.26.4 联机试用请设 `roar_enabled = false`。挖掘版强制离线，不能联机。

## 设置

启动一次游戏再退出，编辑 `UserData/MelonPreferences.cfg` 里已有的区块，重启游戏生效。

- 试炼核心 `[CrucibleUnlock]`：[核心设置](docs/wiki/public-line.md#核心设置)
- 死灵法师 `[NRFWNecromancy]`：[死灵设置](src/Necromancy/README.md)
- 回声骑士连招 `[NRFWEchoCombo]`、幽灵术 `[NRFWSpectre]`：见各自小节（[连招](docs/wiki/public-line.md#回声骑士连招-echocombo) · [幽灵术](docs/wiki/public-line.md#幽灵术-spectre)）
- 军械库 `[NRFWArsenal]`：离线启用，联机房间默认关闭（`allow_online_coop = false`），见[军械库与瘟疫之鞭](docs/wiki/public-line.md#军械库与瘟疫之鞭-arsenal)
- 弩枪组件没有设置项。

## 卸载、回退与存档风险

**先退出游戏，再备份存档。** 埃莉诺曾进货自制 Boss 符文的世界，缺少兼容的死灵插件时读档可能报错；是否会导致整档无法读取尚未验证。按[备份、卸载和回退步骤](INSTALL-QUICK.zh-CN.md#卸载或回退)操作。挖掘版的卸载注意见[这里](docs/wiki/excavation-line.md#卸载注意)。

## 文档目录

**玩家**

| 文档 | 内容 |
|---|---|
| [快速安装](INSTALL-QUICK.zh-CN.md)（[English](INSTALL-QUICK.md)） | 查 Build ID、装 MelonLoader、选 DLL、卸载和回退 |
| [公开版详表](docs/wiki/public-line.md) | 公开线每个插件相对官方版的改动、状态、设置、联机 |
| [挖掘版详表](docs/wiki/excavation-line.md) | 挖掘线 22 个插件挖出了什么、哪些现在没有入口 |
| [死灵法师说明](src/Necromancy/README.md)（[English](docs/necromancy.md)） | 获取方式、全部设置、联机安全模式、高级文件 |
| [版本记录](CHANGELOG.md) | 公开线每个版本的改动 |
| [挖掘线说明](https://github.com/Venompool888/nrfw-second-crucible-unlock/blob/excavation/docs/EXCAVATION-BRANCH.md) · [挖掘线版本记录](https://github.com/Venompool888/nrfw-second-crucible-unlock/blob/excavation/CHANGELOG.md) | 在 `excavation` 主干上 |
| 实机演示 | [YouTube](https://www.youtube.com/watch?v=Rw-hCcjvWss) · [哔哩哔哩](https://www.bilibili.com/video/BV1zbHH6EEGx) |

**开发者**

| 文档 | 内容 |
|---|---|
| [开发流程](docs/DEVELOPMENT-PROCESS.md) | 两条线的规则、工单、分支与版本、测试分层、合入、试玩核对 |
| [AGENTS.md](AGENTS.md) | 在本仓库工作的 AI 先读的摘要 |
| [工单说明](docs/tickets/README.md) · [看板](docs/tickets/BOARD.md) | 工单写法和 GitHub 实时筛选入口 |
| [构建指南](BUILD.md) | 构建、本机测试安装、挖掘副本、回滚 |
| [技术知识库](docs/kb/README.md) | 跨线底层机制与避坑：IL2CPP/钩子、Quantum/资产、联机存档、多 Boss/试炼、武器/投射物与版本漂移 |
| [玩家动作知识库（`excavation`）](https://github.com/Venompool888/nrfw-second-crucible-unlock/blob/excavation/docs/actions/README.md) | 挖掘线原生玩家动作、输入排队、蓄力、手感验收与设计单 |
| [协调工作流工具](docs/WORKFLOW-TOOLS.md) | 协调会话常用工具和审查红旗清单 |

## 许可

这是一个**非官方社区项目**，与游戏开发商无关。代码采用 [MIT 许可](LICENSE-CODE.md)；`src/CrucibleUnlock/Assets/SecondBowlBlood/` 和 `src/CrucibleUnlock/Assets/ThirdBowlBlood/` 下的图像数据不在该代码许可范围内。
