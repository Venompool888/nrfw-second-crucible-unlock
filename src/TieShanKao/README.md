# 铁山靠 · T-172

[工单 #316](https://github.com/Venompool888/nrfw-second-crucible-unlock/issues/316) 跟踪触发后角色身体、装备、衣物与同步音效的完整表现。`TieShanKao` 已纳入仓库解决方案（`NRFWMods.sln`）与公开线第 2 层门禁（`verify-local.ps1`、`TieShanKaoHookAudit`）。安装和试玩遵循仓库根目录的开发流程。

## 工作管线

1. `TieMod.cs` 接收快捷键（默认 `F8`）或 `Wheel.cs` 里普通表情轮盘空槽的请求，等待菜单关闭后定位本地主角。再次按 `F8`、`Esc`、失焦、移动、死亡、切换装备或开启新动作时立即停止并清理；轮盘不写入原生表情数据，也不发送网络指令。
2. `AnimatorHook.cs` 挂钩 `MoonAnimator.OnAfterPlayableGraphEvaluated(float)`（并附带 `UpdateAnimations.Tick(ViewFrame)` Postfix 兜底），在 `PlayableGraph.Evaluate` 写入原生待机姿态之后、`RunPostprocessChain` / `MoonClothUpdate` / 蒙皮之前执行 `Performance.OnAnimatorEvaluated`。
3. `NativeRig.cs` 直接将 `Motion.cs`（901 帧、时长 12 秒、已烘焙 1.25×）姿态混合写入主角真实骨架 `Skeleton_GRP/root_JNT/...` 的 21 个关节，让缝合护甲与布料物理原生跟随；同时临时隐藏双手武器/盾牌与 4 个手部挂点下原先启用的渲染器（不含护甲），清理时恢复其原先显示状态。
4. `Sound.cs` + `WinMmAudioOut.cs` 按动作 `clock` 同步触发 `cues.json`（28 个事件：16 段闭口发力 + 2 次呼吸 + 10 次拍球），经 `winmm.dll` `waveOut` 48 kHz 立体声流式混音输出；暂停同步暂停，结束或打断时经 `waveOutReset` 立即截断。

MelonPreferences 中的配置节为 `[CerimTieShanKao]`：
- `Shortcut = "F8"`：启停快捷键（`None` 禁用）
- `UseWheel = true`：是否在普通表情轮盘空槽显示「铁山靠」
- `HideHeldItems = true`：表演期间隐藏手持武器/盾牌并恢复原先可见性
- `EnableAudio = true`：启用同步音效
- `AudioVolume = 1.0`：音效主音量（`0.0` 到 `1.5`）
- `AudioDir = ""`：本机人声样本目录覆写；留空时默认读取 `<游戏目录>/UserData/TieShanKao/Audio/samples/`

## 离线复查

在主检出根目录运行第 2 层全量验证（覆盖构建、`TieShanKaoTests`、`TieShanKaoRigTests`、`NrfwBuildInfoTests`、`TieShanKaoHookAudit`）：

```powershell
pwsh -NoProfile -File ./tools/nrfw-verify-full.ps1 -Root <worktree>
```

或仅针对 `TieShanKao` 跑第 1 层快速验证：

```powershell
pwsh -NoProfile -File ./tools/nrfw-verify-plugin.ps1 -Root <worktree> -Plugin TieShanKao -Tests tests/TieShanKaoTests/TieShanKaoTests.csproj,tests/TieShanKaoRigTests/TieShanKaoRigTests.csproj
```

两个测试项目默认使用内嵌关键帧与合成骨架（存在本机 `.tmp/T-172/audio-v2/` 时也会额外核对 `mix.wav` 离线混音一致度）。`TieShanKaoHookAudit` 与 `src/TieShanKao/check-interop.ps1` 会检查 `GestureScreen`（4 个）和原生动画管线（2 个）共 6 个 Harmony 钩子签名、全部 Unity/IL2CPP 调用及 `TieShanKao.dll` 嵌入资源白名单。

## 资源与版权边界

`Assets/` 中随 `TieShanKao.dll` 嵌入的音频仅限 CC0 1.0 的 4 个篮球触地样本（`ball1.wav`–`ball4.wav`，署名见 `Assets/SOURCES.md`）和 `cues.json`；图片与动作数据为 `TieShanKaoGestureIcon.png`、`Basketball.png`、`TieShanKao.motion`。游戏原声/衍生人声 WAV 仅保存在玩家本机 `UserData/TieShanKao/Audio/samples/`，不随源码提交或嵌入 DLL；缺少本机人声时自动保留篮球拍地音效与全部动作。
