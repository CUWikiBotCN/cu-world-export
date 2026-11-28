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
