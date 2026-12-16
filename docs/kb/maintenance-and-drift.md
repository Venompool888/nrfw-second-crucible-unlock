# 知识库维护、版本漂移复核与待验回填清单

[← 知识库总索引](README.md) · [开发流程](../DEVELOPMENT-PROCESS.md)

知识库只有和代码、版本、实机验收保持同步才有效。本页规定文档何时更新、游戏构建升级时如何重验，并集中跟踪当前尚未实机收口的高价值「待验」项。

## 1. 跨线文档同步规则

| 变动类型 | 必须同步更新的文档 | 自动化检查 |
|---|---|---|
| `main` 合入新插件、主干定版或联机策略变更 | [公开版详表](../wiki/public-line.md)、[README](../../README.md) / [中文 README](../../README.zh-CN.md) | `tests/NrfwKnowledgeBase.Tests.ps1` 校验 `main` 每个插件均被 `public-line.md` 覆盖 |
| `excavation` 新增插件、定版或改动入口/热键 | 挖掘线 `docs/EXCAVATION-BRANCH.md`；随后在 `main` 刷新 [挖掘版详表](../wiki/excavation-line.md) 的快照提交号与版本表 | 核对表内版本与 `src/*/*.csproj` 一致 |
| 新增公共机制、绕过原生陷阱或调整红旗规则 | 对应 `docs/kb/*.md` 专题 + [审查红旗](../WORKFLOW-TOOLS.md) | `NrfwKnowledgeBase.Tests.ps1` 检查链接、锚点与隐私零命中 |
| 修改玩家动作系统、长棍基准或补齐实机证据 | 挖掘线 `docs/actions/*.md`（更新 `e9caf6f` 等基线标注与 `待验` 标记） | `verify-excavation.ps1` 全量门禁 |

## 2. 游戏构建升级复核顺序（超出 Build 22928553 时）

当游戏 Steam 公测版本更新、不再是 `Build 22928553` 时，**严禁直接绕过版本守卫**，应按以下顺序离线复核所有技术知识库结论：

1. **提取并比对离线元数据**：获取新构建的只读托管引用、`MethodAddressToToken.db`（放 `%LOCALAPPDATA%/NRFW/offline-db/`，不从游戏目录直读计算哈希）与 Quantum 包路径。
2. **重新扫描全仓 PE 钩子与 ICF 折叠**：跑通全部 `*HookAudit`；挖掘线（或从 `excavation` 工具运行只读 `ExcavationIcfAudit`）需一并复查 `ExcavationIcfAudit`。若原 RVA 发生变化或新增 ICF 折叠，核对是否误命中无关虚函数或 setter。
3. **刷新 `ActionTable` 对照表**：在主检出运行 [build_action_table.py](../../tools/ActionTable/build_action_table.py) 导出新构建的 `assets.tsv`、`enemies.json`、`gestures.tsv`，并核查新构建是否补充或新剥离了特定 `ActionData` / `SpawnEntity` 原型（更新 `research/enemy-restoration/bindings.json`）。
4. **重审 `excavation:docs/actions/evidence.md`**：按名称与调用关系重新定位 `R01–R13` 原生代码路径、`Quantum` 枚举下标与 `Q1–Q3` 统计口径；未重验的旧结论保留原适用版本号，不混用新旧构建的数字。

## 3. 重点待验与待回填总表（截至 2026-12-16）

以下事项均已合并进对应主干或正在专项分支推进，但在公开/挖掘档案中仍标为「待实机验证 / 待回填」；维护者完成对应实机试玩后，在工单关单时同步更新对应知识库状态：

### 公开线（`main`）待实机核对
- **第三 / 第四试炼联机路线与 `NRFWSpectre` / `NRFWNecromancy` 联机安全模式**：第三试炼与第四试炼（联机经典单层路线）、死灵 `coop_sync = auto`（0.27.2+）、幽灵术攻击/受伤/耗尽解除及联机场景均未实机覆盖。
- **近期合入 `main` 待收口项目**：
  - `T-163`（`NRFWArsenal 0.1.0` 公开线 82 件物品 + 瘟疫之鞭 + 联机默认关闭）；
  - `T-192`（`NRFWDarakDualBoss 0.1.0` 公开线离线双 Boss 战、296F 飞出延迟晋升碰撞体与联机旁路）；
  - `T-187`（`CrucibleUnlock 0.12.4` 守誓者议会已离线验证第 1–3 层并关单，仅死亡重进、第 2/3 试炼回归与联机路线待覆盖）。
- **版本守卫与细节悬念**：`T-119` 版本不符停用红字表现；背誓人共享 AI 补完对试炼外背誓人的影响；`T-139` 召出背誓人盾敌对回归验证。

### 挖掘线（`excavation`）与在途演进回填
- **动作知识库 `T-198` 内待验项**：原生起手模型支付时点 / 恢复冻结 / 透支行为；真实相机、斜坡地形与网络/输入延迟下的手感；长棍非普攻招式验收。
- **近期合入与在途演进跟踪**：
  - `T-197` / `T-199` / `T-201` / `T-202`（已合入并定版 `NRFWJadeStaff 0.1.1`；其中 `T-199` 满蓄 `D2` 仍待实机覆盖，第三段 `B2124_Kicks` 命中问题由新 P1 工单 `T-207` `#383` 跟进）；
  - `T-200`（未合入：公开线将 6 个稳定插件整合进 `CrucibleUnlock.dll`，合入后须同步精简 `docs/wiki/public-line.md` 与 `README*.md` 的插件表）。
- **早期挖掘插件实机覆盖**：最初 `T-045`–`T-061` 及 `T-135` 删面板后无入口项（`WorldEvents` 天气/难度配置效力、`SandboxTools` 刷怪器替代入口、`T-126` 装备掉落等级上限截断等）。
