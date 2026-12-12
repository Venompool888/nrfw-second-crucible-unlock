# 铁山靠 · T-172

[工单 #316](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/316) 跟踪触发后画面中的角色是否跟随篮球动作。这个项目单独构建，尚未加入默认解决方案或正式安装组合。安装和试玩遵循仓库根目录的开发流程。原始试玩版本为 1.1.1。此处沿用播放逻辑，接入仓库版本标记和启动横幅，诊断分支构建显示为 `1.1.1-dev`。

## 从输入追到画面

1. `TieMod.cs` 接收 F8 或 `Wheel.cs` 里的普通表情空槽请求。等菜单关闭后查找本地角色。再次按 F8、失焦或中断会停止。轮盘不写入原生表情数据。
2. `Performance.cs` 从角色骨架定位 21 个关节，在 `OnLateUpdate` 中播放。`Motion.cs` 以游戏时间采样 901 帧，时长 12 秒。速度已烘焙为 1.25 倍。篮球由独立物体绘制，轨迹结束时移除。看见球不能证明人物蒙皮正常。
3. `DisplayRig.cs` 为同一角色建立临时显示骨架，更换相关网格的骨骼引用。原动画控制器继续运行。检查日志中的 `Visual rig attached`、`Pose`、`Stopped` 和恢复警告。槽位计数包括重新绑定的网格，无法证明这些网格在该帧真正参与渲染。优先核对当前活动模型、可见网格、骨骼矩阵和实际画面。
4. 默认只临时隐藏双手物品原先启用的渲染器。清理时只还原插件仍然拥有的骨骼引用，并恢复先前显示的物品。实测应分别覆盖自然结束、移动打断、再次触发和切换装备。

MelonPreferences 中的配置节为 `[CerimTieShanKao]`。默认值为 `Shortcut = "F8"`、`UseWheel = true` 和 `HideHeldItems = true`。插件仅在本机显示，不修改存档。

## 离线复查

在主检出根目录用 PowerShell 7 运行。将 `$wt` 设为此工单的工作树根目录。脚本只读公开线 MelonLoader 和生成的互操作程序集。需要仓库的 .NET 6 SDK、公开线本机路径配置和已生成的 IL2CPP 引用。

```powershell
$config = Get-Content "$env:LOCALAPPDATA/NRFW/nrfw-lines.json" -Raw | ConvertFrom-Json
$env:GameRoot = $config.public.gameRoot
$env:NrfwLine = 'public'
$projects = @(
    'tests/TieShanKaoTests/TieShanKaoTests.csproj'
    'tests/TieShanKaoRigTests/TieShanKaoRigTests.csproj'
)
Push-Location $wt
try {
    $main = Split-Path (git rev-parse --path-format=absolute --git-common-dir)
    & "$main/tools/nrfw-verify-plugin.ps1" -Root $wt -Plugin TieShanKao -Dll TieShanKao.dll -Tests $projects
    & ./src/TieShanKao/check-interop.ps1 -GameRoot $env:GameRoot -Artifact ./src/TieShanKao/bin/Release/TieShanKao.dll
} finally {
    Pop-Location
}
```

两个测试项目默认使用内嵌关键帧和合成骨架。需要对照演播室导出时，分别将本地的 `rin2.json` 和 `bindings.json` 路径作为各项目的第一个参数，在工作树根目录运行。PE 检查单独执行，覆盖轮盘的 4 个反射目标、静态引用及 Unity 辅助调用，检查缺失方法和抛出 `Method unstripping failed` 的实现。

## 资源

`Assets` 包含动作、篮球贴图和 128 像素轮盘图标，编译时直接嵌入 DLL。重新打包动作可用 `node src/TieShanKao/Pack.mjs <导出目录>`，需安装 `@gltf-transform/core`，目录中应有同次导出的 `rin2.json` 和 `rin2.glb`。脚本只取动作通道和篮球贴图。`Design/pack-icon.mjs` 使用 `sharp` 从本机保留的透明原画生成图标。如需重打包，将原画放在脚本旁，命名为 `TieShanKaoGestureIcon-source.png`。构建插件无需 Node.js 或原始模型。
