# 工单看板：GitHub 实时视图

<!-- nrfw:github-board public -->
<!-- nrfw:legacy-board 0fe1617d0756c6e0d58fd69d97dd063dd498df54 -->

本页是 public 与 tooling 的实时工单入口。GitHub 的归属线、唯一阶段标签与 open/closed 状态是当前阶段来源。工单文件保留决定与证据；[切换前的手工看板](https://github.com/Venompool888/nrfw-second-crucible-unlock/blob/0fe1617d0756c6e0d58fd69d97dd063dd498df54/docs/tickets/BOARD.md)只供追溯。

## 本线总览

[全部开放](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aopen) · [全部已关闭](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aclosed)

## 按阶段查看

| 阶段 | 实时筛选 |
|---|---|
| 待审批 | [当前](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aopen%20label%3A%22%E5%BE%85%E5%AE%A1%E6%89%B9%22) |
| 待做 | [当前](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aopen%20label%3A%22%E5%BE%85%E5%81%9A%22) |
| 进行中 | [当前](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aopen%20label%3A%22%E8%BF%9B%E8%A1%8C%E4%B8%AD%22) |
| 待合入 | [当前](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aopen%20label%3A%22%E5%BE%85%E5%90%88%E5%85%A5%22) |
| 待试玩验证 | [当前](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aopen%20label%3A%22%E5%BE%85%E8%AF%95%E7%8E%A9%E9%AA%8C%E8%AF%81%22) · [历史已关闭](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aclosed%20label%3A%22%E5%BE%85%E8%AF%95%E7%8E%A9%E9%AA%8C%E8%AF%81%22) |
| 已验证 | [当前](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aclosed%20label%3A%22%E5%B7%B2%E9%AA%8C%E8%AF%81%22%20-label%3A%22%E5%BE%85%E5%AE%A1%E6%89%B9%22%20-label%3A%22%E5%BE%85%E5%81%9A%22%20-label%3A%22%E8%BF%9B%E8%A1%8C%E4%B8%AD%22%20-label%3A%22%E5%BE%85%E5%90%88%E5%85%A5%22%20-label%3A%22%E5%BE%85%E8%AF%95%E7%8E%A9%E9%AA%8C%E8%AF%81%22%20-label%3A%22%E6%90%81%E7%BD%AE%22%20-label%3A%22%E5%BE%85%E6%A0%B8%E5%AF%B9%22) |
| 搁置 | [当前](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aopen%20label%3A%22%E6%90%81%E7%BD%AE%22) |

`待决定` 是可叠加的辅助标签，[查看本线待决定](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aopen%20label%3A%22%E5%BE%85%E5%86%B3%E5%AE%9A%22)；它不能代替阶段标签。阶段标签每单只保留一个。`待试玩验证` 表示已合入本线、仍需按判据核对；`已验证` 对应已关闭。工具线无实机试玩时按工单验收结论处理。

## 待核对与历史补标

阶段标签缺失或冲突的工单均待核对。已验证视图排除所有其它阶段标签；发现冲突时，核对实际记录并改为唯一阶段，尚不能确定时只保留 `待核对`，让工单进入下方显式视图。

- [显式待核对](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aopen%20label%3A%22%E5%BE%85%E6%A0%B8%E5%AF%B9%22) · [已关闭待核对](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aclosed%20label%3A%22%E5%BE%85%E6%A0%B8%E5%AF%B9%22)：包括已关闭但尚无验收证据的历史工单。
- [缺少全部阶段标签](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aopen%20-label%3A%22%E5%BE%85%E5%AE%A1%E6%89%B9%22%20-label%3A%22%E5%BE%85%E5%81%9A%22%20-label%3A%22%E8%BF%9B%E8%A1%8C%E4%B8%AD%22%20-label%3A%22%E5%BE%85%E5%90%88%E5%85%A5%22%20-label%3A%22%E5%BE%85%E8%AF%95%E7%8E%A9%E9%AA%8C%E8%AF%81%22%20-label%3A%22%E5%B7%B2%E9%AA%8C%E8%AF%81%22%20-label%3A%22%E6%90%81%E7%BD%AE%22%20-label%3A%22%E5%BE%85%E6%A0%B8%E5%AF%B9%22)：尚未补阶段的开放工单；先核对 issue、工单文件与合入记录，再补唯一阶段标签。
- [已关闭但未标已验证](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues?q=repo%3AVenompool888%2Fnrfw-second-crucible-unlock%20is%3Aissue%20label%3A%22line%3Apublic%22%2C%22line%3Atooling%22%20is%3Aclosed%20-label%3A%22%E5%B7%B2%E9%AA%8C%E8%AF%81%22)：历史状态不一致，逐单核对，不能只因 closed 就推定试玩通过。

缺归属线标签的历史单不会进入本线筛选，应先按工单事实补 `line:*`，不凭旧看板猜测。两个视图按归属线分开，工具线只归公开视图。

从主检出运行 `./tools/sync-ticket-snapshot.ps1` 默认只刷新本机缓存。仓库内置种子须由维护者显式指定 `-SnapshotDirectory ./tools/ticket-snapshots`，经 tooling PR 审查后更新。状态页注明生成时间，显示游戏活动、世界进入证据，并提示工单验收以 GitHub 记录为准；本页不手工维护工单行。安装仍按本线提交历史和工单依赖核验，阶段标签不能证明代码已包含。

完整规则见[开发流程](../DEVELOPMENT-PROCESS.md)与[工单写法](README.md)。
