# Second Crucible（第二试炼）Mod｜快速安装

[English](INSTALL-QUICK.md)

## 1 · 下载前先确认 Steam Build ID

只支持 Steam 公测分支（`public`）的《恶意不息》**Build 22928553**，其他版本不保证能用。如果 Build ID 不同，请先不要安装，等兼容的版本发布。

在 Steam 库中右键游戏 → **属性 → 已安装文件**，查看 **Build ID**（构建 ID）。如果 Steam 没显示，就在该游戏所在的 Steam 库中找到 `steamapps/appmanifest_1371980.acf`，用文本编辑器打开，查看 `buildid` 的值。找不到 `steamapps` 时，可用 **管理 → 浏览本地文件** 打开游戏目录，再向上返回两级。不要修改清单文件。

## 2 · 安装 MelonLoader

已验证的加载器版本是 [MelonLoader 0.7.3](https://github.com/LavaGang/MelonLoader/releases/tag/v0.7.3)。打开官方 Windows 安装器，选择 **No Rest for the Wicked／恶意不息**，版本选 **0.7.3**，点击 **Install**。如果列表里没有游戏，点击 **Add Game Manually**，选择游戏安装目录中的 `NoRestForTheWicked.exe`。

## 3 · 选择要下载的文件

打开 [GitHub Releases](https://github.com/Venompool888/nrfw-second-crucible-unlock/releases)，展开最新发布版（目前为 `v0.11.0`）的 **Assets**，从同一发布版下载所需文件：

| 文件 | 用途 |
|---|---|
| `CrucibleUnlock.dll` | 核心，解锁并修复试炼。 |
| `NRFWBowgunAudioSync.dll` | 独立的弩枪音效／输入组件；和核心一起装，获得完整的强化重弩支持。 |
| `NRFWNecromancy.dll` | 独立死灵法师插件，不装前两个 DLL 也能用。 |
| `NRFWNecromancyBossRunes-icons.zip` | 可选的死灵符文与法典图标包；不装则使用原版图标。 |
| `NRFWArsenal.dll` *（未发布主干插件）* | 可选军械库（82 件未放出物品、15 枚符文图标、盾牌打磨）与瘟疫之鞭。**与 `NRFWNecromancy.dll` 同装时必须配套更新至含 `NativeDetourCoordinator` 的版本（`NRFWNecromancy > 0.27.6`）；混装旧版死灵插件（`<= 0.27.6`）可能引发 `0xc00000fd` 栈溢出闪退。** |

## 4 · 放好文件并启动游戏

1. 退出游戏后，在 Steam 库中右键游戏 → **管理 → 浏览本地文件**。在游戏可执行文件所在目录打开 `Mods` 文件夹；没有就新建。
2. 把选好的 DLL 直接复制到 `Mods`。如果下载了图标包，解压到 `UserData`（没有就新建），确保图片位于 `UserData/NRFWNecromancyBossRunes/`。不要把 ZIP 放进 `Mods`。
3. 装了死灵法师的话，首次启动前先[备份存档](#卸载或回退)。然后从 Steam 启动游戏。装了核心就可以去试炼大厅的第二个献祭盆。装了死灵法师的话，请先在主菜单等几秒再进世界（见[死灵法师说明](src/Necromancy/README.md#游玩前须知)）。

## 设置与联机

全新安装不用改配置。想调整设置时，先启动一次游戏再退出，然后编辑 `UserData/MelonPreferences.cfg` 中已有的区块。不要覆盖这份共享文件，也不要照抄旧教程中的区块。

- `[CrucibleUnlock]`：`boss_trace_drop_amount` 默认 `300`（整数 `0`–`1000`；`0` 表示符合条件的 Boss 不掉痕迹）。在尚未发布的主干核心 **0.11.8** 中，此覆盖仅离线生效；强化重弩的 LB 特殊连段覆盖也仅对离线本机角色生效，联机沿用原版掉落数量与特殊连段。可下载的 `v0.11.0` 不含这两项限制。版本角标见[核心设置](README.zh-CN.md#核心设置)。
- `[NRFWNecromancy]`：设置及符文、法典获取方式见[死灵法师说明](src/Necromancy/README.md)。推荐单机；联机安全模式 `coop_sync` 可用，但尚未实机验证。
- `[NRFWArsenal]` *（未发布主干插件）*：初版在所有联机房间默认关闭（`allow_online_coop = false`），联机保持原版状态。若与 `NRFWNecromancy.dll` 同装，务必配套使用同一发布版的新版死灵插件（`> 0.27.6`）。
- 联机时所有玩家必须使用同版本的 Mod；使用死灵法师时配置也必须相同。第三、第四试炼的联机玩法尚未实机验证。

## 卸载或回退

1. **先退出游戏。** 在文件资源管理器打开 `%USERPROFILE%\AppData\LocalLow\Moon Studios\NoRestForTheWicked`，把整个 `DataStore` 文件夹复制到游戏目录和存档目录之外的安全位置。建议首次用死灵法师之前也备份一份，以便恢复到存档里没有自制物品的状态。
2. 在 `Mods` 中删除已装的 `CrucibleUnlock.dll`、`NRFWBowgunAudioSync.dll`、`NRFWNecromancy.dll`、`NRFWArsenal.dll`。要回退就换成旧发布版对应的 DLL，不要并存两套。可另行删除可选的图标文件夹，别动其他 Mod 的文件。
3. **如果埃莉诺曾进货自制 Boss 符文，卸载或回退死灵法师可能导致读档报错。** 未加载插件时，自制符文和法典也可能消失。如果读档失败，退出游戏，恢复兼容的插件和符文配置后再试，或恢复一份加入自制物品之前的备份。回退 DLL 不会回退存档。

[返回项目首页](README.zh-CN.md)
