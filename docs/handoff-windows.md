# Windows 侧交接：首次导出

创建日期：2026-11-28。

本文件交给 Windows 侧代理执行。目标：在干净的插件环境下，用 CuWorldExport 导出第 0 层和水晶层各一份，并把结果和日志交回。

- 游戏目录（下文记作 `<GAME>`）：游戏的安装目录，例如 `C:\Program Files (x86)\Steam\steamapps\common\Casualties Unknown`
- 交付目录（下文记作 `<DROP>`）：WSL 侧与 Windows 侧共用的交换目录，由维护者指定
- 插件 DLL：`<DROP>\dist\CuWorldExport.dll`（已在 WSL 编译好，目标为 netstandard2.1）

## 规则

- 只移动文件，不删除文件。
- 不修改游戏本体文件，也不修改 `Assembly-CSharp.dll`。
- 每一步的结果写进 `<DROP>\report.md`；遇到失败先停下，在报告里写明，不要自行改代码。
- 不要上传任何文件到网络。

## 第 0 步：移除联机 mod 并备份

从 0.3.0 起不再需要这一步，见下文“其他 mod”。

1. 关闭游戏。
2. 新建 `<GAME>\_backup_multiplayer_2026-11-28\`，按原相对路径移入以下内容：

   | 原位置 | 备份位置 |
   |---|---|
   | `<GAME>\BepInEx\plugins\Together\` | `<GAME>\_backup_multiplayer_2026-11-28\BepInEx\plugins\Together\` |
   | `<GAME>\BepInEx\plugins\CUCoreLib.dll` | `...\BepInEx\plugins\CUCoreLib.dll` |
   | `<GAME>\BepInEx\plugins\CustomSprites\` | `...\BepInEx\plugins\CustomSprites\` |
   | `<GAME>\BepInEx\config\CasualtiesMP.cfg` | `...\BepInEx\config\CasualtiesMP.cfg` |
   | `<GAME>\BepInEx\config\CUCoreLib.cfg` | `...\BepInEx\config\CUCoreLib.cfg` |
   | `<GAME>\BepInEx\config\com.yourname.spritereplacer.cfg` | `...\BepInEx\config\com.yourname.spritereplacer.cfg` |

   说明：贴图替换功能（`com.yourname.spritereplacer`）就在 `Together\CasualtiesMP.dll` 里，`CustomSprites\` 是它的皮肤数据，`CUCoreLib.dll` 只有 Together 引用。
3. 在备份目录中写 `RESTORE.md`，内容为：关闭游戏后，把 `BepInEx\` 下的内容按相同路径移回 `<GAME>\BepInEx\`；移回前先检查目标位置没有同名的新文件。
4. 保留以下插件：`HotRepl\`、`RuntimeUnityEditor\`、`CuProf\`。根目录的 `KrokMpBombPoc.dll` 和 MP 压缩包不会被 BepInEx 加载，不用动。
5. 启动游戏到主菜单，再关闭。检查 `<GAME>\BepInEx\LogOutput.log`：不能出现 `Together`、`CasualtiesMP`、`CUCoreLib`。

## 第 1 步：HotRepl 探针（安装 mod 前）

开一局新游戏，等第 0 层生成完成（能操作角色）。依次执行以下命令，把输出原样写进报告：

```sh
npx -y @hotrepl/cli eval 'var w = WorldGeneration.world; $"{UnityEngine.Application.version} size={w.width}x{w.height} chunks={w.chunkWidth}x{w.chunkHeight} depth={w.biomeDepth} tiles={w.tiles.Length} titles={string.Join(",", w.biomeTitles)}"'
npx -y @hotrepl/cli eval 'string.Join(" | ", UnityEngine.SceneManagement.SceneManager.GetActiveScene().GetRootGameObjects().Select(g => g.name + (g.activeSelf ? "" : "(off)")))'
npx -y @hotrepl/cli eval 'typeof(UnityEngine.Rendering.Universal.Light2D).AssemblyQualifiedName + " count=" + UnityEngine.Object.FindObjectsOfType<UnityEngine.Rendering.Universal.Light2D>().Length'
npx -y @hotrepl/cli eval 'var f = typeof(ChunkScript).GetField("hasRandomized", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic); var all = UnityEngine.Object.FindObjectsOfType<ChunkScript>(); $"chunks={all.Length} randomized={all.Count(c => (bool)f.GetValue(c))}"'
```

如果某条命令语法不被 HotRepl 接受，可以改写成等价写法，并在报告里注明改了什么。

## 第 2 步：安装

1. 关闭游戏。
2. 把 `<DROP>\dist\CuWorldExport.dll` 复制到 `<GAME>\BepInEx\plugins\CuWorldExport\CuWorldExport.dll`。
3. 启动游戏到主菜单。确认 `LogOutput.log` 里有 `CuWorldExport 0.1.0 loaded`（0.1.0 首版用 Info 级别输出，可能只出现在 `%USERPROFILE%\AppData\LocalLow\Orsoniks\CasualtiesUnknown\Player.log`），并且没有 CuWorldExport 的错误（例如 Harmony 补丁失败）。
4. 首次启动后会生成 `<GAME>\BepInEx\config\cu.worldexport.cfg`，保持默认值即可。

## 第 3 步：导出

mod 必须在生成该层**之前**就已加载，否则 `placements.jsonl` 为空。所以要在安装后开新局，不能继续安装前的存档。

1. 开一局新游戏，等第 0 层生成完成，角色站稳，不要移动。
2. 按 F9。屏幕左上角依次显示 `Preparing export…` 和 `Exported to ...`（约 1 秒的准备时间加上导出耗时）。导出期间不要移动，不要换层。
3. 打开控制台，用 `skiplayer <n>` 跳到水晶层（层号从 0 开始，对应第 1 步探针输出的 `titles` 顺序；`skiplayer` 也会打印目标层名，可据此确认）。等生成完成后再按 F9。`skiplayer` 属于作弊命令：本次游戏进程内会禁用成就，重启游戏后恢复。
4. 也可以不用热键，改用 HotRepl：

   ```sh
   npx -y @hotrepl/cli eval 'CuWorldExport.WorldExporter.RequestExport()'
   npx -y @hotrepl/cli eval 'CuWorldExport.WorldExporter.LastResult + " | " + CuWorldExport.WorldExporter.LastPath'
   ```

5. 导出文件在 `<GAME>\CUWorldExport\`，扩展名为 `.cuwe.zip`。如果出现 `.partial` 文件，说明导出中途失败。

## 第 4 步：回传

把以下文件复制到 `<DROP>`：

- 两个 `.cuwe.zip`
- `<GAME>\BepInEx\LogOutput.log`
- 每层 2 张游戏内截图：一张在出生点附近，一张在任意建筑或水晶旁边。截图文件名写明层号，并在报告里记下截图时角色的大致位置（可用 HotRepl 读取 `PlayerCamera.main.body.transform.position`）。
- `report.md`：每一步的结果、探针输出、导出耗时（`Exported ... in N ms`）、zip 大小，以及屏幕上或日志里出现的错误。

## 失败时

- 写下完整的异常栈（在 `LogOutput.log` 里搜索 `CuWorldExport`）。
- 如果有 `.partial` 文件，不要删，一并交回。
- 不要重复尝试超过 2 次；交回结果，等 WSL 侧修复。

## 第二轮：0.1.2 验证（2026-11-28 追加）

0.1.2 新增：远处生物的腿按游戏自己的 IK 展开（`ForceLegIk`）、液体容器的颜色与液面（`derived`）、液体颜色表（`world.json` 的 `liquid_registry`）、着色器的光照信息（`materials[].shader_info`）、Light2D 的体积光等属性，以及 manifest 中的分阶段耗时 `timings_ms`。

1. 关闭游戏，用 `<DROP>\dist\CuWorldExport.dll` 覆盖 `<GAME>\BepInEx\plugins\CuWorldExport\CuWorldExport.dll`，记录 SHA-256。启动后 `LogOutput.log` 应出现 `CuWorldExport 0.1.2 loaded`（0.1.1 起为 Message 级别）。
2. 开新局，开局前把 `layermodifierchance` 设为 0（同第一轮）。依次导出第 0 层、第 4 层（深林丛渊）、第 7 层（晶蚀空穴）。每层生成完成后立即导出，避免地震计时器到点。
3. 每层导出后，在报告里记下屏幕或日志中的 `Phases: ...` 一行（各阶段耗时）。
4. 实地核对（每项一张截图，注明层号和角色坐标）：
   - **第 4 层的远处生物**：导出完成后，用 noclip 或 `tp` 走到一只离出生点较远的 thornbackelder 旁，截图它的腿。
   - **迷你桶**：任意一层，找一个 minibarrel，截图桶内液体的颜色和液面高度。
   - **边界里的水**：在第 0 层用下面的 HotRepl 命令找一格位于左边界无限岩里的水，`tp` 到那里截图，看游戏是否把水画在无限岩上：

     ```sh
     npx -y @hotrepl/cli eval 'var w = WorldGeneration.world; var f = FluidManager.main.fluid; string r = "none"; for (int x = 1; x < 8 && r == "none"; x++) for (int y = 40; y < (int)w.height - 40; y++) if (f[x, y] > 0 && w.GetBlock(new UnityEngine.Vector2Int(x, y)) == 14) { r = w.BlockToWorldPos(new UnityEngine.Vector2Int(x, y)).ToString(); break; } r'
     ```

5. 把三个 `.cuwe.zip`、截图、`LogOutput.log` 和报告放进 `<DROP>`。

## 画面对照轮的通用做法（2026-11-29 追加）

渲染器靠游戏内截图校准。第七、八轮总结出的做法，之后的对照轮沿用。游戏画面是怎么生成的，见 [game-rendering.md](game-rendering.md)。

### 任务说明怎么写

- 执行代理可能不带之前的上下文。每轮写一份独立的任务说明：背景、位置、规则、工具、命令、步骤、回传清单、交回前自查，不依赖前几轮的文字。
- 写明哪些运行时改动允许、怎样恢复、恢复后怎样确认；其余游戏状态一律不改。

### 截图

- 用 HotRepl 调用 `UnityEngine.ScreenCapture.CaptureScreenshot(@"<DROP>\<文件名>.png")`，得到不含窗口边框的帧缓冲。每张记下 `Camera.main.transform.position`。
- 不开 `fullbright`（只用于人工辨认颜色，不能作为光照对照）；关掉控制台（`ConsoleScript.instance.active = false`）和性能插件的 HUD；角色停下后等 3 秒再拍。第 0 层开局约 7.5 秒内画面会渐亮，至少等 10 秒。
- 截图和导出必须来自同一次生成的地层。

### 像素化

游戏默认开着 `pixelate`（像素化），此时画面按每单位 8 像素渲染再整数倍放大，和地图的分辨率一致。对照轮开始前确认它是开的；若玩家把它关了，由交接代理在游戏设置里手动打开（改动和原值写进报告），结束后保持打开，玩家需要时再自己关。

### 每轮记录画面设置与状态

截图前用只读的 HotRepl 命令记录：游戏设置（`pixelate`、`darkerbackground`、`bloom`、`fullscreen`、`filmgrain`、`brightness`、分辨率）、`PixelPerfectCamera` 的状态和放大倍数、角色类型、雾、全屏滤镜材质的参数（`PlayerCamera.main.mainScreenPass`、`blurPass`、`damagePass`、`bonusPass`）、渲染器特性是否启用、后处理 Volume 的组件。完整命令见交换目录里该轮的任务说明。

### 干净的对照图

同一位置拍三张：正常；关掉 4 个全屏滤镜特性和胶片颗粒；再关掉泛光。

- 渲染器特性：通过 `UniversalRenderPipelineAsset` 的私有字段 `m_RendererDataList` 取得渲染器数据，对 `rendererFeatures` 逐个 `SetActive(false/true)`。
- 胶片颗粒与泛光：对全局 Volume 的 `profile`（实际生效的实例；`sharedProfile` 一直是教程配置）的 `components` 中的 `FilmGrain`、`Bloom` 设置 `active`。
- 这些改动只在内存里，切层时游戏会重设后处理；每组在同一层拍完并恢复，恢复后再读一次确认。

### 教训

- 切层时可以先关闭 noclip，让角色落在新层的出生点；世界生成完成后（`WorldGeneration.world.generatingWorld` 从 true 变为 false，并读回角色位置）**立即**打开 noclip，必要时用 `heal`。生成完成后迟迟不开 noclip，角色可能被出生点附近激活的抓取草抓住。保持 noclip 切层时，角色不会被移到新层出生点。
- 游戏沿 x = 0 自上而下找落点；找不到时角色可能留在 (0, 0)，不能只凭坐标判断生成未完成。
- **蓝心（第 9 → 10 层）**：正常流程里，角色在第 9 层站在蓝心 10 格以内（`body.standing` 为真）时触发过场（`BlueHeart.Cutscene`）：约 5 秒后蓝心被销毁，`body.EmbedCargo()` 把它嵌入角色，之后角色带有专门的贴图效果。蓝心在 `DOSPAWN` 下，重新生成地层时不会被清除；跳过这一步直接 `skiplayer` 到第 10 层及以后，导出里会多出一颗正常流程看不到的蓝心。这由导出方处理，渲染器按导出原样画。做法：先导出第 9 层（此时蓝心应在）；再开 noclip，把 `noClipPos` 设到 `BlueHeart.main.transform.position` 附近的空地上方（10 格以内，远离抓取草），关 noclip 让角色落地站稳（noclip 下可能不触发）；等过场和随后的致盲结束、`BlueHeart.main == null`，再 `heal`，重新开 noclip，然后切层。备选：导出后面的地层前，用 HotRepl 执行 `Object.Destroy(BlueHeart.main.gameObject)`，但角色没有嵌入后的外观。**无尽模式**（跑局设置 `endless` 为真）下，过场会把世界重置回第 0 层；先确认不是无尽模式。
- 从覆冰断崖切到下一层后，覆冰的屏幕滤镜可能残留；拍对照前读全屏滤镜参数，确认是中性值。
- 游戏界面显示的层号是 `biomeDepth + 1`；导出包文件名按 `biomeDepth`。
- 不要改写没有写进任务说明的游戏状态（例如地震计时器）；确需改动时先问用户，并在报告里写明原值、新值和时间。
- 截图用 `WaitForEndOfFrame` 回调里的 `ScreenCapture.CaptureScreenshotAsTexture()` 同步取帧，再编码保存。`CaptureScreenshot()` 会排队，即使写在 `RequestExport()` 之前，也可能拍到之后几帧（例如导出提示）。
- CuProf 的 HUD 在新游戏进程里默认打开。拍摄前读 `CuProf.UI.Hud._visible`，为 `True` 时请用户按 F3 关掉；不要改 CuProf 配置。
- 游戏启动时才重写 `LogOutput.log`。判断启动完成前，先确认文件的修改时间晚于本次启动，否则读到的是上一轮的旧日志。
- 找液体等目标位置时，先排除离抓取草、荆背兽 60 格以内的候选。每次拍摄前重新枚举场景对象，不要跨帧持有对象列表（对象可能已被销毁）。
- `PixelPerfectCamera` 在 URP 14 中不在 `UnityEngine.Rendering.Universal` 命名空间里，按类型名在相机组件中查找更稳妥。
- 全屏滤镜材质和渲染器特性的对应：`mainScreenPass` → `EffectsPass`，`blurPass` → `BonusScreenPass`，`damagePass` → `DamagePass`，`bonusPass` → `AberPass`。
- 一组对照图要在一次 HotRepl 调用里、相邻几帧内拍完（第八轮第 0 层三张相隔 0.66 秒）；分多次调用可能超时，组内间隔也会变长。导出完成的提示会出现在画面上，等它消失后再拍。
- 截图时角色若已离开导出时的位置，角色自己的灯也跟着移动，报告里要写明截图时角色的位置。

## 其他 mod（0.3.0 起，2026-11-30 追加）

0.3.0 起导出前不再需要移走其他 mod。下面是第十二轮实测的结论。在一台机器上开主机和客户端测试联机导出，见 [multiplayer-testing.md](multiplayer-testing.md)。

- 支持三种环境：原版；只装 CUCoreLib（可能还有基于它的内容 mod，例如 Custom Structures）；CUCoreLib 加 Casualties Together。只装 Together 不装 CUCoreLib 的情况不支持，因为 Together 硬依赖 CUCoreLib。
- Together 启用时不能进入单人游戏。要单人导出，请用户在 Together 的菜单里停用它（MP Mod Menu > Settings > General > Deactivate Multiplayer Mod）。停用后游戏会自行退出，需要重新启动。停用状态保存在 PlayerPrefs 里，之后一直有效，直到用户在主菜单的启用按钮里重新打开；交还前要在报告里提醒用户。
- 判断 Together 是否停用：读 `BepInEx.Bootstrap.Chainloader.PluginInfos["CasualtiesMP"].Instance != null`，停用后为 false。导出包 `manifest.json` 的 `plugins` 里对应项的 `active` 也是 false。
- `Multiplayer Mod Self-Destruct activated.` 是 Info 级别的日志，只出现在 `Player.log`，`LogOutput.log` 里没有。
- CUCoreLib 和 Together 的更新器启动时会联网查询版本；不要点任何更新按钮。
- Custom Structures 的结构文件夹是 `<GAME>\BepInEx\plugins\Structures\`，或旧版路径 `<GAME>\BepInEx\plugins\CustomStructures\Structures\`。把发布包解压到 `plugins\CustomStructures\` 正好落在旧版路径上。
- CUCoreLib 1.1 和 Custom Structures 1.4.0 在游戏 1.0.2 上会产生 `AccessTools.Method: Could not find method ... Wearable ... CreateSprites` 和 `... PreRunScript ... OpenBindsFile` 两条 HarmonyX 警告。原因是这两个 mod 要找的方法签名和这个版本的游戏不一致，与 CuWorldExport 无关。
- CuWorldExport 自己可能输出的兼容警告：`CUCoreLib lookups not found`、`StructureRegistry.PlaceStructure(Vector2, definition) not found`、`Custom Structures members not found`。出现时说明对应 mod 的接口变了，导出仍会继续，只是缺少相应数据，`mods.json` 的 `lookups_missing` 会列出缺了什么。
- 游戏窗口最小化后主线程会暂停，HotRepl 的 eval 不再执行。经用户同意，可以用 HotRepl 设置 `UnityEngine.Application.runInBackground = true`。这个改动只在本次进程内有效，不写配置；报告里要写明原值。
