# IL2CPP、原生钩子与稳定性避坑专题

[← 知识库总索引](README.md) · [协调工作流红旗](../WORKFLOW-TOOLS.md)

本页面向所有在 Build **22928553**（Windows x64，Unity 6000.1.15f1，IL2CPP 元数据 v31）上新增 Harmony / Dobby 钩子、修改 IL2CPP 互操作调用或排查原生崩溃的改动。

<a id="dobby-shared"></a>
## 1. Dobby 与 Harmony：共享原生钩子与递归崩溃

- **原生 / 项目（T-080、T-163）**：`version.dll` 内置 Dobby 的 `FunctionInlineReplace` 在对同一 RVA 挂载第二个 `NativeHook<T>` 时，会复用同一个 `±2GB` 近跳转槽位并覆写 `*slot`，同时把第一条 `FF 25 [slot]` 重定位进第二个跳板，导致首次调用立即无限递归，触发 `0xc00000fd`（`STATUS_STACK_OVERFLOW`）。
- **项目约定**：
  1. 跨插件可能复用的原生目标（如 `DamageResolverSystem.ResolveDamage`、`ProjectileData.OnCollisionWithDamageReceiver`、`WwiseWeaponCompanion.OnWeaponStrikeConnected` 等），统一通过 [NativeDetourCoordinator](../../src/Shared/NativeDetourCoordinator.cs) 获取与释放钩子。
  2. `NativeDetourCoordinator` 仅使用 BCL 类型在 `AppDomain.CurrentDomain` 下以 `NRFW.NativeDetourCoordinator.v1` 维护进程级共享槽位表，无需插件程序集之间存在编译期耦合。
  3. 同一插件内若需观察同一方法，合并为单一钩子分发；新增任何钩子前，先全仓搜索目标类型与方法名是否已被其他插件挂钩。

<a id="icf"></a>
## 2. MSVC `/OPT:ICF` 折叠与 IL2CPP 安全门禁

- **原生**：游戏原生 `GameAssembly.dll` 启用了 MSVC `/OPT:ICF`（相同代码折叠）。多个看似不同的方法（常见如空方法、简单 getter/setter、只返回常量的虚函数）在机器码层共享同一个 RVA。
- **风险**：对被 ICF 折叠的方法挂原生钩子会同时拦截所有折叠到同一 RVA 的无关方法；或者调用了未区分实际目标的折叠 setter（例如 `T-192` 已确认 `PhysicsFlagsComponent.set_Enabled` 存在 ICF 折叠风险，改用直接初始化路径并禁止调用它）。
- **项目工具与规范**：
  - 挖掘线由 `verify-excavation.ps1` 自动运行 `ExcavationIcfAudit`（校验 ICF RVA 唯一性、被剥离桩调用、禁用 IMGUI 与禁用泛型调用）；公开线插件也可通过离线副本的 `MethodAddressToToken.db` 跑只读 ICF 审计（见 `T-192` 验收记录）。
  - 所有插件必须通过各自的 `*HookAudit`（PE 元数据签名、偏移与零剥离桩扫描）。
  - 离线 `MethodAddressToToken.db` 按 `NRFW_METHOD_DB` → `%LOCALAPPDATA%/NRFW/offline-db/` → `vendor/generated/` 顺序解析，**严禁验证脚本从 Steam 游戏目录直接读取或计算哈希**。

<a id="stripped-apis"></a>
## 3. IL2CPP 裁剪接口（Unstripping Stubs）

**项目实证**：当前构建对部分 Unity 引擎方法做了剥离（调用会在运行期报空/桩异常或直接失效）。已确认不可用及合规替代如下：

| 已剥离或失效接口 | 发现工单 | 替代方案（项目已验证） |
|---|---|---|
| `Transform.SetParent(parent, worldPositionStays)` 两参重载 | T-172 | 使用三参/合规变换挂接，或按骨骼世界坐标直写 |
| `AudioClip.Create` / `SetData` | T-172 | 优先复用原生 Wwise 事件（私有子物体 `SoundHost`）；纯自定义短音频可用纯 .NET `WinMmAudioOut`（`winmm.dll` `waveOut` 流式混音） |
| `AssetBundle.LoadFromMemory` / 同步 `LoadFromFile` | T-172 | 外部纯托管资产协议（如 `.jmesh`/`.jmotion` + 外部资产包目录） |
| 运行时对非 Legacy `AnimationClip` 调用 `SetCurve`（且 `AnimationClipPlayable` 拒绝 Legacy 剪辑） | T-172 | 挂钩 `MoonAnimator.OnAfterPlayableGraphEvaluated(float)` 直接写真实 `*_JNT` 骨骼变换 |

> **建议**：编写新互操作代码前，先用 `tools/MetaQuery`（`dotnet run --project tools/MetaQuery -c Release -- vendor/generated <类型正则> [成员正则]`）查清目标类型、字段偏移和可用签名，再用对应 `*HookAudit` 验证零桩调用。

<a id="coreclr-preload"></a>
## 4. CoreCLR 延迟元数据与虚槽崩溃

- **项目（T-162）**：若在 MelonLoader 首帧/早期向父类（例如 `EntityView`）虚槽挂载 Harmony 补丁时，其某个子类（如 `Il2CppMoon.Forsaken.PlayerControllerView`）的 `MethodTable` 尚未被 CoreCLR 加载，后续延迟解析会在 `coreclr.dll` 的 `GetMethodDescForSlot` 触发空指针读取 `0xc0000005`（约启动 7–8 秒闪退）。
- **项目（T-183 / T-192）**：切换双 Boss HUD 策略（`MultipleHealthBarsForMultipleBossesStrategy`）时，同样需要预加载 23 个 `NpcEntityData` 子类的 `MethodTable`。
- **建议**：挂钩高频多态基类或启用多子类视图策略前，在初始化阶段显式触发相关子类的 `MethodTable` 预加载（如遍历 `typeof(T).GetMethods(DeclaredOnly)`）；并将非启动必需的帧循环辅助方法标注 `[MethodImpl(MethodImplOptions.NoInlining)]` 与条件守卫，避免冷启动首帧触发无效 JIT。

<a id="enum-map-abi"></a>
## 5. Il2CppInterop 值类型字典与集合 ABI 陷阱

- **项目（T-074，[SelectionMapWriter.cs](../../src/Shared/SelectionMapWriter.cs)）**：`ArmamentActionSelectionSetNew`（`EnumMap<TKey, TValue>`）生成的托管 `set_Item` 代理把结构体 `TValue` 当作装箱对象指针传入而未做 `il2cpp_object_unbox`，原生 `set_Item` 直接把装箱头前 8 字节（`Il2CppClass*`）当作 `ActionSelectionData2.Actions` 数组指针写进槽位，导致 `RuntimeArmamentActionSelection` 构造时读取垃圾长度并报 `OverflowException`。
  - **规则**：禁止直接调用该类型映射的托管索引器、`Add` 或 `Fill`，统一通过 `SelectionMapWriter` 手动传入 8 字节载荷指针并立即回读校验（类指针 `+0`、长度 `+0x18`）。
- **项目（T-093）**：写入 `CompendiumCollectionViewData` 等值类型字典同理，需通过 `IL2CPP.il2cpp_object_unbox` 解箱后调用原生 `Dictionary.Add` 并由 HookAudit 静态禁止高危托管 `set_Item`/`Add` 调用。

<a id="watchdog"></a>
## 6. 异常隔离、热路径约束与看门狗

- **原生**：每帧执行的原生模拟或视图路径若持续逃逸未捕获异常，约 **15–20 秒**后会触发原生看门狗强制退出进程（`0xc0000409`）。常见诱因包括：在循环钩子内调用 `Dictionary.Add` 触发重复键异常、强转失败、读取未判空的 Il2Cpp 字段（如 `T-182` 中 `CachedActivityIdx = null` 导致 `VendorUpgradeActivityDirector.Update` 每帧 NRE）、或在 `NpcSpawnerData.DestroyAllSpawnedMinions` 对无效实体缺少 `!IsValid || !Has(NpcSpawnerComponent)` 守卫（`T-139`）。
- **硬性编码规范**：
  1. **最外层保护**：所有 Harmony / Dobby 回调外层必须 `try/catch`，日志做限速或去重计数，异常不得逃回原生栈；关键故障站点建议接入熔断计数（如 `5` 次异常后自动停用该非核心模块并打印一次性错误，而不是每帧刷屏到看门狗崩溃）。
  2. **集合与遍历**：字典写入用索引器 `dict[k] = v` 或 `TryAdd`；遍历集合时如要 `Clear` 或 `Add`，先收集待删列表再修改；跨线程禁止访问 Il2Cpp 或 Unity 对象。
  3. **禁用热路径全表扫描**：禁止在每帧或每次随从死亡时调用 `Resources.FindObjectsOfTypeAll`、`FindObjectsOfType` 或每帧 `GetComponentsInChildren`。优先使用视图追踪缓存（`EntityViewTracker`）或只维护自己创建的对象集合，兜底重扫必须节流（如 30 帧或 ≥1000–1500 ms 一次）。
  4. **界面渲染规范**：严禁在运行时钩子中使用 IMGUI（`OnGUI`），统一使用 uGUI `ScreenSpaceOverlay` Canvas；在 `excavation` 上可通过 `UguiCanvasHelper` / `UguiReflectionGuard` 校验代理具体类型后再通过反射写入属性，防止 `TargetException`。
