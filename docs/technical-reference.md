# CuWorldExport 技术参考

每个导出文件记录一层。结构的放置位置在地图生成时记录，因此应先加载插件，再开始新游戏或继续存档。游戏只在换层时保存，从存档继续时也会重新生成当前层。其他数据可直接从已经生成的地图读取。

查字段和数据布局，请看[导出格式](format.md)。要从导出文件还原画面，可对照[游戏渲染说明](game-rendering.md)，也可以先运行[最小示例](../examples/minimal/README.md)。

## 模组兼容

CuWorldExport 可以单独使用。安装 CUCoreLib 后，`mods.json` 列出模组注册的地块、液体地块、建筑、结构，以及可查到的稳定 ID 和所属插件。`placements.jsonl` 也记录 CUCoreLib 结构。安装 Custom Structures 后，`mods.json` 列出结构定义，以及替换当前层的世界项目（如有），`placements.jsonl` 记录结构的放置位置。插件以反射读取两个模组。如果更新改变了某个字段或查询，导出器会标明缺项，其余部分仍可导出。[CUCoreLib](https://github.com/jimmyking9999999/CUCoreLib) · [Custom Structures](https://github.com/jimmyking9999999/CU-Custom-Structures)

Together 启用时会阻止单人游戏。从其菜单关闭后，单人导出照常工作。房主导出时，`world.json` 的 `multiplayer` 列出玩家。插件标记各玩家的角色，并以 `inactive_by` 标记被 Together 临时关闭、在原版游戏中本应激活的对象。默认保留玩家名。分享含有其他玩家姓名的导出或渲染图前，应征得本人同意，也可先启用 `AnonymizePlayers` 再导出。[Casualties Together](https://github.com/creaturefeaturelarry/casualties-together)

客户端的 `sync.json` 记录与房主核对过的范围。客户端约每秒核对本机玩家附近的地块，接收玩家周围的液体，并标记房主同步的对象（`net_synced`）。Together 因远端玩家离开视野而冻结身体时，导出带有 `body_frozen` 标记。其余区域由客户端自行生成，可能与房主不同。要完整记录房主的地图，请从房主端导出。

安装包附带可选的客户端助手 `CuWorldExport.MapSync.dll`。默认关闭，启动时读取 `BepInEx/config/cu.worldexport.mapsync.cfg` 中的 `Enabled`。助手在后台使用 Together 原有的消息向房主核对远处区域，每次核对 256 × 256 个地块，通常要运行几分钟。`sync.json` 标记已核对的区块。助手优先处理玩家前方的区域，通常是下方，上升层则是上方。帧耗时较长时会等待，如果房主停止应答，会记录一条警告并停止。它只同步地块，液体和对象仍按 Together 原有机制处理。房主无需安装，房主端或未使用 Together 时该助手不工作。不需要时可移除这个 DLL。

## 导出设置

主插件的配置文件为 `BepInEx/config/cu.worldexport.cfg`。

| 设置 | 默认值 | 用途 |
|---|---|---|
| `Hotkey` | F9 | 开始导出 |
| `OutputDir` | 空 | 输出目录。留空时使用 `<game folder>/CUWorldExport` |
| `PackZip` | true | 写成单个 `.cuwe.zip` 文件。设为 false 时写入普通目录 |
| `ForceTileRandomize` | true | 为未显示过的区块计算瓦片朝向，只写入导出文件 |
| `ForceLegIk` | true | 计算未显示过的区块中的生物腿部和抓取植物触手的姿势 |
| `UseSpriteCache` | true | 复用 `<OutputDir>/.sprite-cache` 中的精灵 PNG |
| `AnonymizePlayers` | false | 联机导出时将玩家名替换为 `Player 1`、`Player 2` 等编号 |
| `IncludeSprites` | true | 将精灵像素写成 PNG |
| `IncludeComponentFields` | true | 导出游戏组件的字段 |
| `MaxCollectionItems` | 4096 | 字段中的数组或列表最多保留多少项 |
| `MaxFieldDepth` | 3 | 普通 C# 对象的字段最多向下展开几层 |

也可以在控制台调用 `CuWorldExport.WorldExporter.RequestExport()` 发起导出。`WorldExporter.LastResult` 和 `WorldExporter.LastPath` 分别给出结果消息和文件路径。[HotRepl](https://github.com/glockyco/HotRepl)

## 导出期间的游戏状态

通用字段读取只通过反射取值，不调用游戏组件的属性 getter 或方法，因此不会提前触发密码锁或 ePDA 笔记等延迟生成的内容。部分数据需要单独处理。

- 启用 `ForceTileRandomize` 后，插件用游戏的算法为未显示过的区块计算瓦片朝向，只写到导出文件。游戏中的 Tilemap 保留原状，`chunks.json` 将这些区块标为 `computed`。
- 启用 `ForceLegIk` 后，插件在未显示过的区块运行游戏的腿部逆向运动学（IK），让生物的腿自然展开。对于抓取植物，插件先模拟触手尖端移动 15 秒，以免触手叠在根部。这两项操作只会更新腿部状态和植物尖端。
- 游戏的 `WorldGeneration.GetBlockInfo`、`WorldGeneration.GetBackgroundColor`，以及液体容器的 `AverageColor`、`CurrentTotal`、`Capacity` 均为只读查询。
- 写入 `world.json` 的 `names` 时，每个语言键在相应的 `Locale.GetItem`、`GetBuilding` 或 `GetOther` 中查询一次。本层出现的每种液体各调用一次 `FluidManager.LiquidName`。这些方法读取已加载的语言，模组对它们的补丁也会生效。插件在 `BuildingEntity.Start` 开头记录建筑首次查名时的 ID，以免后续模组改写 ID 后无法追溯。
- 安装 CUCoreLib 后，插件会调用其只读字典查询 `TryGetDefinition`、`TryGetOwnerModGuid`、`TryGetTileId`、`TryGetDisplayColor`、`TryGetDisplayName`、`TryGet`、`GetRegisteredIds` 和 `GetRegisteredIndices`。对 Custom Structures 只读取字段。
- 对 Casualties Together，插件读取会话标记 `Net.IsRunning`、`IsClient`、`IsHost`，玩家列表中的 `playerName`、`playerId`、`IsLocal`、`IsHost`、`body`，`ChunkSleep`、`CullWorld`、`WallholeZones` 和 `FarBody` 记录的关闭或冻结状态，以及 `NetObjectRegistry.SyncRegistry` 的键。这些值来自字段或简单属性 getter。在客户端，插件通过后置补丁记录 `WorldChunkSync.TilemapSyncUpdate` 的运行时间。若已安装 `CuWorldExport.MapSync`，还会读取助手的状态字段。
- 采集 `world.json` 的 `render` 时，插件通过 `Settings.Get` 查询设置字典，再以 `Resources.Load` 加载水晶环预制体和精灵。该调用只返回资源。

导出不会推进物理模拟，也不会打开容器。相机远处的对象保留生成时的位置，每个对象还注明其区块当时是否活动。

游戏没有世界种子，每次生成都是该层的一份随机样本。

## 从源码构建

需要能构建 `netstandard2.1` 的 .NET SDK，以及安装了 BepInEx 的本地游戏。

```sh
cp Local.props.example Local.props   # then set GameDir
dotnet build src/CuWorldExport/CuWorldExport.csproj -c Release
dotnet build src/CuWorldExport.MapSync/CuWorldExport.MapSync.csproj -c Release   # optional client helper
```

构建时从 `GameDir` 引用游戏程序集，仓库不包含游戏文件。

打包时，将双语说明放在安装 ZIP 根目录。把两个 DLL 和 `LICENSE.txt` 放在 `BepInEx/plugins/CuWorldExport/` 下。[安装包使用说明](CuWorldExport使用说明_README.txt)

维护者在本机构建并发布，因为游戏程序集无法放入仓库或公共 CI。每个发行版注明构建所用的提交、测试使用的游戏和 BepInEx 版本，以及 DLL 的 SHA-256。Release 构建采用确定性编译，映射掉本机路径，不生成 PDB。使用相同游戏版本和 .NET SDK，可以从标签重建并比对哈希。每个 DLL 的信息版本都包含提交 ID，如 `0.2.0+<commit>`。
