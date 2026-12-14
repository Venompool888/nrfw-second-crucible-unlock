# 塞利姆骨骼演播室

在本机把单人视频或轨迹转成适配 playerRig 的动作，校正姿势，试听音效，再交给表情插件作者。独立运行，不会启动游戏、安装插件或写入存档。与 T-172 铁山靠插件可以分别合入。

## 先看一段动作

安装 Node.js 24 和 npm，进入 `tools/CerimStudio`，双击 `open.cmd`。也可以在该目录执行以下命令。

```powershell
npm ci
npm run studio
```

打开终端打印的本机链接（端口 5218）。首次会生成一个带关节的示范人偶和「挥手致意」。演播室只监听本机。按 Ctrl+C 停止，已有本机角色会保留。下面所有命令均在本目录运行。

## 制作新动作

1. **导入**。首次用视频时运行 `npm run studio:prepare`，准备 MediaPipe 模型和 WASM。缺少模型时会从 Google 下载，已有的有效模型可复用。之后在「动作」中拖入清晰的全身单人 MP4 或 WebM，识别在浏览器本地完成。也可以打开演播室导出的 JSON，或同时选择一份 3D 运动路径和一份对应的篮球轨迹。人体文件已带球路时可以只选人体文件。
2. **适配**。用骨架叠图检查左右方向、脚底和手腕。视频可以调平滑、镜像等参数。单目视频里的遮挡和出画会影响识别，篮球运动需要另给轨迹。
3. **校正**。暂停并定位到发力帧，在「校正」选择关节、调整局部旋转。改动会写入当前片段，前后各约 0.35 秒过渡。可删除单个关键帧。
4. **定速试听**。速度范围 0.10× 到 4.00×，步长 0.01×。在链接后加 `?speed=1.25` 可直接按 1.25× 预览。点击页面启用音频。有人声或球声的片段可以分轨调音量。
5. **保存**。刷新前从「导出」保存 JSON。它保留校正结果和时间轴，再打开可继续叠加校正。浏览器里的 JSON 和 GLB 保留原时间，WebM 按预览速度实时录制。GLB 包含当前角色和动画。要在文件中固定速度，使用下面的交付命令。

### 把动作交给插件作者

安装本机 Chrome，先把导出的 JSON 存到 `work`。可替换文件名和倍速。不传输入会使用挥手示范。两条命令也都接受一个视频或两份轨迹 JSON。

```powershell
npm run studio:deliver -- --speed=1.25 work/action.json
npm run studio:render -- --speed=1.25 work/action.json
```

每次写入单独的 `work/renders/<时间>/`。导出前会把速度同步应用到所有骨骼、道具、分段和触地时间。15 秒的原动作按 1.25× 得到 12 秒，游戏端按 **1×** 播放。重复导入已变速的文件时不要再次乘同一倍速。

| 输出 | 用法 |
| --- | --- |
| `cerim.json` | 动作母版，格式为 `cerim.motion/1`。轨道名形如 `关节名.quaternion`，四元数按 xyzw 排列，位移为米，时间为秒。 |
| `cerim.glb` | 供本机检查蒙皮、姿势和道具。 |
| `cues.json` | 交付命令生成。按秒排序，记录声音通道、样本、增益、声像、音高和默认混音音量。 |
| `cerim.wav`、`voice.wav`、`ball.wav`、`samples/` | 有音效时交付混音、存在的分轨和引用的本机样本。混音和逐事件播放选一种，避免叠音。 |
| `cerim.mp4` | 渲染命令用 FFmpeg 逐帧生成 1080p 成片，另存动作、GLB 和可用的混音。 |

有声音事件但缺少本机样本时可以加 `--motion-only` 跳过声音文件，交付命令仍会列出事件。导出使用默认混音，网页滑块只影响试听和实时录制。动作文件需要由插件负责接入、打断及结束时的清理。

## 接入已有工作资料

**迁移旧演播室**。已有运行包时，用下面的命令指定包含 `bindings.json` 和 `runtime/` 的旧目录。只复制白名单中的运行文件，来源目录保持原样。目标已有自定义角色或预载动作时会中止，先把现有 `work/` 移到安全位置备份。不要把整个旧项目放到网页目录。

```powershell
node scripts/import.mjs "<原演播室工作目录>"
```

**从本机角色重新装配**。复制 `studio.example.json` 为 `studio.local.json`，填写游戏根目录、图鉴的 `game-assets` 目录和本机角色名。路径可用正斜杠。图鉴需包含同一版本的 `data/items.json`、装备模型及图标，以及 `models/enemies/` 中的 `npcTutorialBosunFightData.glb` 和 `npcAlliedSoldierHammer.glb`。

```powershell
npm run studio:actor
npm run studio:sound
```

- 装配使用 .NET SDK 和 .NET 6 运行时。读取本机最新版本目录中唯一匹配的角色预览、游戏资源和图鉴。当前支持穿齐头、身、手、腿四件服饰的男性体型。游戏版本、骨架或图鉴变动后需重新核对。共用骨架的待机和移动片段供预览，`node scripts/graph.mjs speed=1.5` 可查看移动图的估算权重。
- 配音单独准备。需要本机游戏、FFmpeg 和 `vgmstream-cli`，后者可以在本机配置中指定。人声只在本机裁剪，篮球录音的许可见 [素材说明](scripts/sounds/README.md)。
- 放入 `work/runtime/performance.json` 的演播室动作会在打开时优先展示。该目录中的文件可被本机浏览器访问，只放运行所需资源。私有路径、存档、游戏资产、生成物和调试记录请留在本机。`work/` 和本地配置已忽略，构建也不复制运行包。

### 扩展和验证

- `web/capture.ts` 识别视频，`web/motion.ts` 适配比例，`web/paths.ts` 处理双轨迹，`web/clips.ts` 负责校正、变速和导出。
- `web/weapon.ts` 与 `mk11/` 支持「武器工坊」模式：先在 `studio.local.json` 配置本地资源目录，再运行 `npm run studio:mk11 -- --char <角色代码>` 导出武器 GLB 与重定向到 `playerRig` 的动作包（只写入被忽略的 `work/runtime/mk11/`，不入库）。在前端切换「武器工坊」即可切换俯视角/战斗网格、调试武器挂点/6DoF 伴随轨、裁剪命中与取消帧、配置分段变速、串播连段并导出 `cerim.weapon-blueprint/1` 蓝图。
- `web/score.ts` 按触地事件和分段编排音效。铁山靠专用的四次右肩发力与人声共用拍点。新增动作请按自己的片段匹配和编排。普通动作不会自动套用铁山靠人声。
- `node scripts/tieshankao.mjs work/original.json work/accent.json` 只对未校正的 15 秒、60 fps 铁山靠母版使用一次。预载动作若已加强右肩，无需再执行。

```powershell
npm run studio:check
npm run build
npm run studio:smoke
```

基础检查覆盖类型、骨架、脚底、镜像、遮挡、关键帧、变速、回读和声音事件。构建仅检查前端。浏览器测试需 Chrome，会主动验证本机配置和中间文件无法从网页读取，出现相应的 Vite 拒绝访问提示属于预期行为。可再用本地资料扩展检查。

```powershell
node scripts/test.mjs "work/3D运动路径.json" "work/篮球轨迹.json"
node scripts/smoke.mjs "work/video.mp4"
```
