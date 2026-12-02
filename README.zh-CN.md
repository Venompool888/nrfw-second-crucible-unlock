# 《恶意不息》Second Crucible（第二试炼）Mod

[English](README.md) · [快速安装](INSTALL-QUICK.zh-CN.md) · [Nexus Mods](https://www.nexusmods.com/norestforthewicked/mods/108)

解锁第二试炼并修复遭遇战，挑战第三试炼和第四试炼的背誓人专场，也可以单独安装死灵法师插件，体验起尸召唤。

![第二试炼：解锁与遭遇战修复，Build 22928553](media/header.png)

## 下载与安装

**[GitHub Releases](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases)** · **[分步安装指南](INSTALL-QUICK.zh-CN.md)**

| 版本 | 试炼核心 | 死灵法师 | 弩枪音效同步 |
|---|---|---|---|
| 最新可下载发布版（`v0.11.0`） | 0.11.0 | 0.26.4 | 0.3.3 |
| 主干开发版（尚未发布） | 0.11.8 | 0.27.1 | 0.3.4 |

只支持 **Steam 公测分支（`public`）Build 22928553**。下载前先查 Build ID。已验证的加载器版本为 **MelonLoader 0.7.3**。快装指南会教你查版本、选 DLL、放文件；装好即可玩，不用先改配置。

## 能玩什么

- **第二试炼：**只在 Mod 加载时解锁，不会把任务标记为已完成。修复献祭盆、地面血路、房间推进和 Boss 遭遇战，包括沃里克的第二阶段。当前角色的回声上限提高到 2000。
- **第三试炼：**七个双怪战斗房加一个奖励房，可挑战法杖审判者、刺剑决斗者、洞窟重锤手、女巨汉等恢复的敌人。
- **第四试炼：**在第四座雕像献祭，进入一层背誓人专场，打完进入奖励房。这条路线尚未实机验证。
- **强化重弩：**装备后按举盾键（Xbox 手柄 LB 或键鼠举盾绑定）。完整的输入支持和随箭矢释放同步的音效需要弩枪组件。Mod 不直接发放武器。尚未发布的核心 **0.11.8** 仅对离线本机角色覆盖 LB 特殊连段，联机沿用原版连段。

## 联机

所有玩家必须安装**同版本的 Mod**。第三、第四试炼**尚未实机验证联机玩法**。联机入口修复、在线沿用原版 Boss 痕迹掉落和弩枪特殊连段的修复，都在尚未发布的主干核心里，下载版 `v0.11.0` 不含这些修复。不保证队友复活，也不保证复活时的血量。

## 死灵法师

`NRFWNecromancy.dll` 不依赖试炼核心。可以用附近的尸体起尸召唤、复活原来的敌人为你作战、治疗随从，也可用 21 枚自制符文召唤 Boss。死灵法典预装沃里克与回声骑士符文。怎么拿符文和法典、有哪些设置，请看[死灵法师说明](src/Necromancy/README.md)。

**推荐单机。** 联机安全模式 `coop_sync` 可用，但**尚未实机验证**。所有玩家必须使用同一版本、同一配置。[联机安全模式说明](src/Necromancy/README.md#联机)列出了保留与停用的功能，包括停用商店补货和法典发放。如要联机试用，请设 `roar_enabled = false`；开发版也请设 `minion_rise_pause_ai = false`，让升起只剩视觉表现。安全模式不会自动关闭这两项。

尚未发布的死灵开发版中，没有专属出场的随从可以从地底升起，由四个 `minion_rise_*` 设置控制。`minion_sink_correction` 只在离线生效；**0.27.1** 还会救回站在主人下方至少 8 米且水平距离不超过 20 米的随从，等待升起或正在升起时跳过。

## 核心设置

启动一次游戏再退出，编辑 `UserData/MelonPreferences.cfg` 中已有的 `[CrucibleUnlock]` 区块。重启游戏后生效。

| 键名 | 默认值 | 可选值 | 说明 |
|---|---|---|---|
| `boss_trace_drop_amount` | `300` | 整数 `0`–`1000` | 第二试炼符合条件的 Boss 痕迹掉落基数；`0` 关闭这些掉落。主干 **0.11.8** 中只覆盖离线掉落，联机用原版数量。 |
| `show_version_label` | `true` | `true` / `false` | 在屏幕角落显示版本。仅主干开发版有，下载版 `v0.11.0` 不含。 |

## 卸载或回退

**先退出游戏，再备份存档。** 如果埃莉诺曾进货自制 Boss 符文，缺少兼容的死灵插件时读档可能报错；是否会导致整档无法读取尚未验证。请按[备份、卸载和回退步骤](INSTALL-QUICK.zh-CN.md#卸载或回退)操作。

## 更多

[YouTube 实机演示](https://www.youtube.com/watch?v=Rw-hCcjvWss) · [哔哩哔哩实机演示](https://www.bilibili.com/video/BV1zbHH6EEGx) · [版本记录](CHANGELOG.md) · [构建指南](BUILD.md)

这是一个**非官方社区项目**。代码采用 [MIT 许可](LICENSE-CODE.md)；`src/CrucibleUnlock/Assets/SecondBowlBlood/` 和 `src/CrucibleUnlock/Assets/ThirdBowlBlood/` 下的图像数据不在该代码许可范围内。
