# 《恶意不息》Second Crucible（第二试炼）Mod

[![Read in English](media/language-en.svg)](README.md)

[![简体中文快速安装](media/install-quick-zh-CN.svg)](INSTALL-QUICK.zh-CN.md)
[![English Quick Install](media/install-quick-en.svg)](INSTALL-QUICK.md)

解锁《恶意不息》（No Rest for the Wicked）的**第二试炼（Second Crucible）**，修复遭遇战流程，支持联机游玩；补上第三试炼和第四试炼的背誓人专场；另附独立插件**死灵法师**，恢复游戏里没放出的起尸玩法。

![第二试炼：解锁与遭遇战修复，Build 22928553](media/header.png)

**[下载 0.10.0 核心 DLL](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases/download/v0.10.0/CrucibleUnlock.dll)** · **[下载弩箭音效／输入组件（0.3.3）](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases/download/v0.10.0/NRFWBowgunAudioSync.dll)** · **[下载死灵法师（0.25.0）](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases/download/necromancy-0.25.0/NRFWNecromancy.dll)** · [0.10.0 快速安装](INSTALL-QUICK.zh-CN.md) · [Nexus Mods](https://www.nexusmods.com/norestforthewicked/mods/108)

最新正式版：核心 **`0.10.0`**（[发布说明](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases/tag/v0.10.0)）、死灵法师 **`0.25.0`**（[发布说明](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases/tag/necromancy-0.25.0)） · 支持 **Steam public Build 22928553** · 非官方社区 Mod

**死灵法师正式上线。** 起尸、复活、治疗随从，21 枚 Boss 召唤符文，死灵法典，以及会跟着你打的随从，详见[死灵法师](#死灵法师)。

## 章节索引

- [功能介绍](#功能介绍)
- [联机与复活](#联机与复活)
- [死灵法师](#死灵法师)
- [实机演示](#实机演示)
- [下载与安装](#下载与安装)
- [兼容性与安全说明](#兼容性与安全说明)
- [技术说明与源码构建](#技术说明与源码构建)
- [许可说明](#许可说明)

## 功能介绍

- **进入第二试炼。** 解锁仅在 Mod 加载期间生效，不会永久完成任务，也不会直接修改存档。
- **体验游戏原有的遭遇战流程。** 复用游戏已有的遭遇战序列，修复第二献祭盆、地面血路、房间推进、Boss 内容选择以及 Warrick 的第二阶段。
- **支持联机游玩。** 存活队员击败本层 Boss 后，本场 Boss 战中阵亡的队友可以复活并重新加入。
- **获得 Boss 痕迹并选择更多回声。** 第二试炼符合条件的 Boss 默认掉落 300 痕迹；当前角色的回声上限提高至 2000。
- **修正 Boss 界面。** 背誓人与堕落外壳的血条和名称按场景修正；堕落外壳名称覆盖游戏现有的 12 种语言。
- **第三试炼（0.10.0 起；0.11.0 改版为 7 房双怪搭配，共 14 种恢复敌人）。** 用到第一试炼的竞技场与第二试炼的推进与奖励流程，共 7 个双怪战斗房 + 1 个原版奖励房；已补正 14 种敌人的衣装（移除误带的 `FactionRisen` 与火焰附魔词条）、弹反/格挡反应、`MoonSoundHost` 空武器音效宿主及第 3 房巨锤喷火粒子特效，并新增**法杖审判者**、**刺剑决斗者**、**洞窟双手重锤手**与非人形 **未放出女巨汉** 4 种未放出敌人：

| 房间 | 双怪搭配 | 战斗组合思路 |
|---|---|---|
| 第 1 房 | 长戟审判者 + 双匕首审判者 | 审判者前锋：中距横扫 + 近身快刃 |
| 第 2 房 | 大剑审判者 + **法杖审判者**（新） | 审判者精锐：黑衣重剑压迫 + 瞬移法师弹幕 |
| 第 3 房 | 巨锤审判者 + 剑盾守卫 | 圣地重装：喷火巨锤 + 盾牌防反守卫 |
| 第 4 房 | 巨剑守卫 + **刺剑决斗者**（新） | 骑士剑术：金色重剑 + 灵巧刺剑突刺 |
| 第 5 房 | 弯刀死潮 + 匕首+弩死潮 | 死潮轻装：近战弯刀纠缠 + 远程连弩点射 |
| 第 6 房 | 大弯刀死潮 + **洞窟双手重锤手**（新） | 重武压制：大弯刀连段 + 旋风重锤多段砸 |
| 第 7 房 | 巨斧死潮 + **未放出女巨汉**（新） | 终局双巨汉：狂暴旋风巨斧 + 喷吐投掷女巨汉 |
- **背誓人完整化（0.10.0 起）。** 按 Boss 身份正确初始化（镜头距离、锁定、招架和伤害判定），显示自己的本地化名字；血量 ×1.75，伤害 +15%；补回远程反击、惩罚治疗、无盾二阶段的传送与连招等 AI。
- **第四试炼直通（0.10.0 起）。** 第四座雕像在运行时改为一层背誓人专场，打完进原版奖励房，不改存档和游戏文件。这部分还没有实机试玩。

- **使用已装备的强化弩枪。** 副手装备后，用游戏当前的举盾动作发射：Xbox 手柄 LB，或键鼠当前举盾绑定。额外的音效／输入 DLL 接通键鼠，并将弩枪发射音效绑定到箭矢释放。本版不会直接发放武器。

## 联机与复活

支持联机。在某一层的 Boss 战中，如果有队友阵亡，只要存活成员击败本层 Boss，**本场 Boss 战中阵亡的队友**就会复活，生命值恢复为**各自最大生命值的 50%**。死灵法师插件只支持单机，见下一节。

## 死灵法师

独立插件 `NRFWNecromancy.dll`（0.25.0），不依赖第二试炼核心，可以单独安装。游戏数据里留着一套没放出的死灵玩法：起尸、复活、治疗随从三枚符文，加上随从系统本身。原版没有注册这套系统，所以它一直用不了。这个插件把它补全，并在此基础上做成了一个完整的召唤流派。

- **起尸、复活、治疗随从。** 起尸会在 8 米内的尸体上召出随从，复活让尸体原本的敌人站起来为你作战，治疗随从给随从回血。这三枚符文可以镶在长杖、魔杖和治疗宝典上。
- **21 枚 Boss 召唤符文。** 在 8 米内的尸体上召出一位 Boss 为你作战，包括沃里克、回声骑士（步战和骑马）、背誓人、黄金泰坦、看守人、凶牙、失落女猎手等，每枚都有自己的名字、描述和图标。埃莉诺的附魔商店每种卖 1 枚，买走后下次进入世界会补货。Boss 符文可以镶在任何武器上（盾牌、提灯、火把除外），也能镶进治疗宝典和死灵法典。
- **死灵法典。** 一件新的副手装备，有自己的图标和名字，预装沃里克与回声骑士两枚召唤符文，另外留了两个空槽。右手持书的弹反挥击动作也修好了。
- **随从会跟着你打。** 随从不会误伤你，彼此之间也不会，打完架不会自己回满血，默认在场 600 秒。离你超过 60 米才会传回身边，跟随和卡住的处理按 Boss、巨型、精英、普通分档。随从按各自体型拉开间距，不挤成一团。你开打而身边没有随从时，最近一个空闲的随从会立刻传过来；随从都在打、你的血量又低于 50% 时，也会拉一个过来帮你。
- **出场演出。** 召唤回声骑士时，你先摆出凶残之力的起手，随后它从天而降砸地，再嘲讽一声加入战斗；出场期间它无敌，AI 暂停。
- **用表情指挥随从。** 做「凶残之力」表情时，你的沃里克会放延迟范围攻击。反应表可以自己改：`UserData/NRFWNecromancyReactions.json`。
- **幽魂外观。** 随从变成暗灰苍白的尸身，带骨骼上的黑绿烟雾和零星幽绿鬼火，也不再积血。可在 `UserData/NRFWNecromancyLook.cfg` 里调整，或退回原版外观。

**怎么拿到符文和法典。** 先启动一次游戏再退出，然后在 `UserData/MelonPreferences.cfg` 的 `[NRFWNecromancy]` 区块里填角色名（不区分大小写）：`grant_character = "角色名"` 发一本治疗宝典和三枚起尸符文，每个角色只发一次；默认是空的，也就是不发放。**死灵法典**（0.25.0 起）在第四试炼的奖励箱里：在第四座雕像献祭，打败背誓人，打开奖励房里出独特武器的那只大箱，每个角色能拿一次；这条路线需要同时装核心。只装死灵法师的话，把 `codex_auto_grant` 设为 `true` 并填 `boss_tome_character = "角色名"`，进入世界时直接发一本。其余 Boss 符文到埃莉诺的附魔商店购买。自定义图标在 [`NRFWNecromancyBossRunes-icons.zip`](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases/download/v0.10.0/NRFWNecromancyBossRunes-icons.zip) 里，解压到 `UserData`；不放图标时符文显示原版图标。完整配置见[插件说明](src/Necromancy/README.md)。

**使用前请注意。** 只支持单机，联机可能失步。卸载前先备份存档：自制的 Boss 符文和死灵法典只有插件在时游戏才认得，卸载后镶在武器上的 Boss 符文会变成空槽，埃莉诺货架上没卖掉的 Boss 符文也存在世界档里，插件不在时读档可能出错（尚未验证）。启动游戏后 8 秒内就进入世界的话，这一次 Boss 名字、法典弹反和宝典／法典镶嵌都不会生效，重开游戏即可。

## 实机演示

观看 Mod 的实际游玩效果：

**[▶ 在 YouTube 观看](https://www.youtube.com/watch?v=Rw-hCcjvWss)** · **[▶ 在哔哩哔哩观看](https://www.bilibili.com/video/BV1zbHH6EEGx)**

## 下载与安装

下载并安装 MelonLoader 0.7.3，再把 `CrucibleUnlock.dll` 和 `NRFWBowgunAudioSync.dll` 放进 `Mods`；想用死灵法师，再放入 `NRFWNecromancy.dll`。核心会默认启用已验收的运行行为，无需设置偏好文件。只有想修改 Boss 痕迹数量时，才编辑现有 `[CrucibleUnlock]` 区块中的 `boss_trace_drop_amount`。该设置允许 0–1000，默认 300；0 表示目标 Boss 不掉落痕迹。

[![简体中文快速安装](media/install-quick-zh-CN.svg)](INSTALL-QUICK.zh-CN.md)
[![English Quick Install](media/install-quick-en.svg)](INSTALL-QUICK.md)

**[截图教程（0.9.17，安装步骤相同）](https://venompool888.github.io/nrfw-second-crucible-unlock/)** · [English screenshot guide (0.9.17, same steps)](https://venompool888.github.io/nrfw-second-crucible-unlock/en.html)

## 兼容性与安全说明

- **死灵法师 0.25.0：**第四试炼奖励箱出死灵法典、起尸左手抬手动作只通过了离线构建、测试和元数据审计，还没有实机试玩。
- **0.10.0 正式版：**三个插件离线构建、纯托管测试和 PE 元数据审计已通过。死灵法师的主要功能在各自的测试版里经过实机试玩和日志确认；0.24.0 这个合并版本，以及随从间距和助战传送，还没有实机试玩。第四试炼直通还没有实机试玩。
- **此前基线的实机验证：** 2026-10-05 在 Steam public **Build 22928553** 上完成过一次第二试炼九层完整流程，包含预期的七场 Boss 遭遇战、检查点、奖励房，以及返回第二献祭盆。用户于 2026-10-10 实机试用 0.9.17 后反馈没有问题。这些都不代表每场战斗、所有控制器、联机路径或其他游戏版本均已验收。详见[版本记录](CHANGELOG.md)。
- **0.9.16 弩枪验证：**本地记录了 24 发弩箭（键鼠阶段 18 发、Gamepad 阶段 6 发），无输入线程异常，前 16 发有独立音效 ID 与释放同帧对照。PS 具体型号、可听起点尚未验证。
- **存档行为：** 试炼解锁只在 Mod 运行期间存在。正常游玩仍可能保存进度；本 Mod 不会把对应任务永久写成完成。死灵法师的自制物品会进存档，卸载前请先备份（见上文）。
- **更新与卸载：** 不要在游戏运行时替换 DLL。卸载时先退出游戏，再移除 `Mods/CrucibleUnlock.dll`、`Mods/NRFWBowgunAudioSync.dll` 和 `Mods/NRFWNecromancy.dll`；如需卸载 MelonLoader，请单独处理。
- **旧版提醒：** 不要使用旧的 `0.4.0` 压缩包，也不要沿用研究工作区中旧版的永久解锁说明。

## 技术说明与源码构建

[`src/`](src/) 下包含第二／第三／第四试炼核心 **`CrucibleUnlock` 0.11.0**（开发主线，含第三试炼 7 房双怪 14 敌人改版与 T-038/T-039/T-040 修复；最新稳定发布为 `0.10.0`）、音效／输入组件 **`NRFWBowgunAudioSync` 0.3.3**，以及独立的单机死灵法师插件 **`NRFWNecromancy` 0.26.4**。

- 第二试炼核心在安装运行时钩子之前，会检查**精确匹配的受支持游戏版本**（`22928553`）。
- 构建需要 MelonLoader 引用，以及从受支持游戏版本生成的 IL2CPP 互操作程序集；仓库通过 `NRFWMods.sln` 与 `Directory.Build.props` 统一管理 `src/`、`tests/`、`tools/` 的编译配置。
- `verify-local.ps1` 负责构建全部 3 个插件并运行快速纯托管测试与 3 项 PE 元数据审计；`.github/workflows/ci.yml` 在无 `vendor/` 环境下运行 `tests/` 下的全部 24 个纯托管测试项目。
- 本仓库**不包含**游戏、MelonLoader 二进制文件或生成的互操作程序集。

本地环境要求、构建命令、测试和打包流程见 **[BUILD.md](BUILD.md)**。

## 许可说明

代码采用 **[MIT 许可](LICENSE-CODE.md)**。`src/CrucibleUnlock/Assets/SecondBowlBlood/` 与 `src/CrucibleUnlock/Assets/ThirdBowlBlood/` 下的图像数据文件不在该代码许可范围内；完整适用范围以许可文件为准。

这是一个**非官方社区项目**。
