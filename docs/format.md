# CUWE 导出格式（schema 版本 1）

创建于 2026-11-28。

一份导出记录《Casualties Unknown》某一层在一个时刻的状态。游戏没有世界种子，即使层号相同，每次生成的地图也可能不同。

默认导出为 `<UTC time>-L<layer>-<biome title>.cuwe.zip`，所有文件都在 ZIP 根目录。设置 `PackZip = false` 后，插件把同一组文件写入名为 `<UTC time>-L<layer>-<biome title>` 的目录。读取器须支持这两种形式。

文件名便于辨认，读取层信息以 `world.json` 为准。`<UTC time>` 采用 `yyyyMMddTHHmmssZ` 格式。`<layer>` 为从 0 起算的 `biomeDepth`。插件将 `<biome title>` 中除 ASCII 字母和数字以外的字符替换为 `_`，去掉首尾的 `_`，再截取前 40 个字符。结果为空时使用 `layer`。

文本采用无 BOM 的 UTF-8 编码，格式为 JSON 或 JSON Lines（每行一个 JSON 对象）。二进制网格是小端序数组，没有文件头。浮点数写出的精度足以读回原值，非有限值写成字符串 `"NaN"`、`"Infinity"` 或 `"-Infinity"`。哈希值采用小写十六进制。

## 通用约定

### 坐标

- 一个地块边长为一个 Unity 单位，y 轴向上。
- 地块坐标 `(x, y)` 的范围分别为 `0` 至 `width - 1`、`0` 至 `height - 1`。
- 地块 `(x, y)` 的中心在世界坐标 `(x - halfWidth + 0.5, y - halfHeight + 0.5)`，对应游戏的 `WorldGeneration.BlockToWorldPos`。
- 每个区块含 `CHUNKSIZE × CHUNKSIZE` 个地块，游戏 1.0.2 的区块边长为 64。区块 `(cx, cy)` 的横向范围为 `cx*64 … cx*64+63`，纵向按 cy 同样计算。在区块 Tilemap 中，局部地块 `(i, j)` 对应单元格 `(i - 32, j - 32)`。

### 网格布局

每个网格存储 `width × height` 个单元格。坐标 `(x, y)` 对应数组下标 `x * height + y`。使用 NumPy 时先执行 `np.frombuffer(data, dtype).reshape(width, height)`，再用 `grid[x, y]` 取值。

### 引用

- `sprite` 是指向 `sprites.json` 的字符串键。`null` 表示没有精灵。
- `material` 是指向 `materials.json` 的字符串键。
- 组件字段中的对象引用写作 `{"$ref": <instance id>, "name": "...", "type": "..."}`。若 Unity 对象已销毁，则写作 `{"$ref": null, "destroyed": true, "type": "..."}`。
- 精灵、材质和瓦片资源均使用 Unity 实例 ID 的字符串形式作键。
- `$ref` 可以指向 GameObject、组件或资源。`objects.jsonl` 只逐行记录 GameObject。组件与所属 GameObject 各有自己的实例 ID。
- 实例 ID 只在本次导出中有效。

### 颜色

`[r, g, b, a]` 的各分量均为 0 到 1 的浮点数，沿用 Unity 的存储值。精灵着色使用 sRGB 值。

### 绘制顺序

排序信息写作 `{"layer": "<name>", "layer_id": <int>, "layer_value": <int>, "order": <int>}`。先按 `layer_value` 排序，同层再按 `order` 排序。所有排序层列在 `world.json`。

## 文件清单

| 文件 | 是否必需 | 内容 |
|---|---|---|
| `manifest.json` | 是 | 格式、导出器、游戏、插件、配置，以及附有哈希值的文件清单 |
| `world.json` | 是 | 当前层、本局游戏及世界状态 |
| `blocks.u16le.bin` | 是 | 地块 ID 网格（`uint16`） |
| `fluid.u8.bin` | 是 | 液体网格（`uint8`） |
| `tile_xform.u8.bin` | 是 | 世界瓦片朝向网格（`uint8`） |
| `tile_xform_extra.jsonl` | 是 | `tile_xform.u8.bin` 无法表示的瓦片变换矩阵，文件可以为空 |
| `chunks.json` | 是 | 各区块的状态和背景 |
| `palette.json` | 是 | 地块类型表和瓦片资源 |
| `liquids.json` | 是 | 液体渲染信息 |
| `liquids/<n>.png` | 否 | 液体色样 |
| `sync.json` | 自 0.3.0 起，仅联机客户端 | 客户端已确认与房主一致的区域和对象 |
| `mods.json` | 自 0.3.0 起 | CUCoreLib、Custom Structures 等模组注册的内容 |
| `materials.json` | 是 | 材质表 |
| `objects.jsonl` | 是 | 当前场景中的所有 GameObject |
| `tilemaps.jsonl` | 是 | 世界区块以外的 Tilemap，文件可以为空 |
| `placements.jsonl` | 是 | 生成地图时记录的放置事件，文件可以为空 |
| `overlays/block_damage.json` | 是 | 地块受损记录 |
| `overlays/fungal_rain.png` | 否 | `WorldGeneration.fungalRainMap` |
| `sprites.json` | 是 | 精灵表 |
| `sprites/<sha1>.png` | 否 | 精灵像素，文件名取自 PNG 字节的 SHA-1 |
| `textures.json`、`textures/<sha1>.png` | 自 0.1.4 起 | LineRenderer 材质的整张纹理。自 0.2.0 起，还包括材质属性引用的纹理和 `world.json` 中 `render` 引用的纹理 |
| `skipped.json` | 是 | 跳过的项目和已捕获的错误 |

### manifest.json

```json
{
  "format": "cuwe",
  "schema_version": 1,
  "exporter": {"name": "CuWorldExport", "version": "0.1.0"},
  "game": {"product": "...", "version": "...", "unity": "2022.3.62f3"},
  "plugins": [{"guid": "...", "name": "...", "version": "...", "active": true}],
  "config": {"force_tile_randomize": true, "include_sprites": true, "...": "..."},
  "created_utc": "2026-11-28T12:00:00Z",
  "duration_ms": 1234,
  "timings_ms": {"force_randomize": 900, "object_walk": 300, "sprites": 200},
  "stats": {"sprites_total": 196, "sprites_cache_hits": 190, "textures_to_read": 6, "readback_async_ok": 6},
  "placements_complete": true,
  "warnings": ["..."],
  "files": [{"path": "blocks.u16le.bin", "bytes": 2097152, "sha256": "...", "count": 1048576}]
}
```

- `files` 列出清单以外的所有文件。`count` 的含义取决于文件类型。

  | 文件 | `count` 的含义 |
  |---|---|
  | `*.bin` 网格 | 单元格数（`width × height`） |
  | `*.jsonl` | 非空行数 |
  | 顶层为数组的 JSON 文件 | 数组长度 |
  | `chunks.json`、`palette.json`、`liquids.json` | 分别取 `chunks`、`tiles`、`liquids` 的长度 |
  | `sprites.json`、`materials.json`、`mods.json`、`textures.json` | 顶层键的数量 |
  | 其他文件 | 省略 `count` |
- `plugins` 列出 BepInEx 找到的所有插件。自 0.3.0 起，插件对象已不存在时 `active` 为 false。例如，玩家从菜单关闭 Casualties Together 后，该插件会销毁自身对象。
- `placements_complete` 为 true 需要同时满足三个条件。插件在当前层生成前已加载，所有放置事件钩子均已安装，且导出并非来自联机客户端。
- `warnings` 记录不妨碍导出完成的问题，例如 Tilemap 与地块数据不一致。
- `stats` 自 0.1.6 起统计精灵总数、缓存命中数、从 GPU 读取的纹理数、成功、失败或未完成的异步读回次数、回退到 ReadPixels 的次数和耗时，以及等待帧数。启用 `UseSpriteCache` 后，插件把精灵 PNG 保存在 `<OutputDir>/.sprite-cache/<game version>-<plugin set hash>/`，供后续导出复用。缓存不改变导出内容。

带 F9 帧计时的版本在 `stats` 中记录 `snapshot_frame`、`deferred_start_frame` 和 `sprites_start_frame`。`timings_ms` 中的 `snapshot` 是主线程采集世界状态的耗时。`object_header`、`object_lookup`、`object_fields`、`object_tilemaps` 均计入 `object_walk`。`force_leg_ik` 包含联机状态采集（`multiplayer_capture`）和配置所启用的姿势更新（`leg_settle`）。相加时请避免把子项重复计入。

插件在采集快照的同一帧读回材质纹理（`textures_read`），并将第 0 级纹理复制到独立的 RGBA 缓冲区（`textures_copy`）。后台写入线程依次编码 PNG（`textures_encode`）、计算哈希并写入文件（`textures_pack`）。没有 `textures_copy` 的早期诊断版本在快照帧内编码材质纹理。

BepInEx 日志记录导出协程两次回调之间的最长间隔、该间隔的起始帧、Unity 报告的最长未缩放帧间隔、第 0 代垃圾回收次数，以及从请求到完成的总耗时。采样从请求开始，覆盖 70 个准备帧和关闭归档的最后一帧。清单中的 `duration_ms` 从准备完成后开始计时，到写清单前结束。

### world.json

| 字段 | 内容 |
|---|---|
| `layer` | `{"index": biomeDepth, "title": biomeTitles[biomeDepth], "override": "None" \| "Tutorial" \| "Debug", "title_ref"}`。自 0.3.3 起，当 `title` 与该语言键对应的文本一致时，`title_ref` 为 `{"ns": "other", "key": "layertitle<index + 1>"}`。如果模组替换了层名等导致键与文本不对应，其值为 `null`。教程在屏幕上显示 `layertitletutorial`，`title` 与 `title_ref` 仍取自 `biomeTitles` |
| `run` | `isMercRun`、`unchippedMode`、`lineOfSight`、`totalTraveled`、`endlessLoops`、`runSettings`（对象） |
| `size` | `width`, `height`, `chunk_width`, `chunk_height`, `chunk_size`, `half_width`, `half_height` |
| `modifiers` | 当前层启用的修饰项，格式为 `[{"index", "type", "fields"}]` |
| `environment` | `ambientTemperature`, `temperatureOffset`, `fogAmount`, `forceRain`, `specialLightEnable`, `allowEarthquakes`, `gravity` `[x, y]`, `background_color`, `sky_material` |
| `time` | `timeSinceFinishedGeneration`, `layerTimeSpent`, `earthquakeTime`, `realTimeElapsed`, `radiation_line` `{"active", "y"}` |
| `player` | `{"object": <id>, "char_type": <int>, "position": [x, y]}` 或 `null` |
| `chip` | `{"object": <id>, "position": [x, y]}` 或 `null` |
| `camera` | `{"position": [x, y, z], "orthographic_size": <float>}` |
| `sorting_layers` | `[{"id", "name", "value"}]` |
| `world_tilemap` | 世界区块 Tilemap 的 `renderer`（`sorting`、`sort_order`、`mode`、`material`）、`tile_anchor`、`orientation` 和 `cell_size` |
| `fluid_ids` | `FluidManager.WorldFluidToLiquidID`，以网格中的液体值为键 |
| `liquid_registry` | 自 0.1.2 起记录 `Liquids.Registry`。用液体 ID 查找对应 `LiquidType` 的字段，其中包括 `color` |
| `fields` | `{"WorldGeneration": {...}, "FluidManager": {...}}`，字段按通用规则导出，见 objects.jsonl |
| `render` | 自 0.2.0 起记录渲染状态，见下文 |
| `multiplayer` | 自 0.3.0 起记录联机会话状态。未安装或已关闭 Casualties Together 时为 `null` |
| `names` | 自 0.3.3 起记录游戏显示的实体名和世界液体名。游戏尚未加载语言时为 `null` |

#### render

渲染器可用这组数据还原画面，无需读取游戏资源。某一项读取失败时，该项为 `null`，错误写入 `skipped.json`。

| 字段 | 内容 |
|---|---|
| `falloff_lookup` | URP 2D 光照衰减查找纹理在 `textures.json` 中的键 |
| `post_processing` | 全局后处理 Volume（`ProcessVolume`）的 `{"volume", "weight", "profile", "shared_profile", "components"}`。`profile` 表示实际生效的配置，通常是游戏赋给 `volume.profile` 的地层配置。如无实例配置，则取 `sharedProfile` |
| `view` | `settings` 记录影响画面的游戏设置（`pixelate`、`darkerbackground`、`bloom`、`fullscreen`、`filmgrain`、`brightness`、`reswidth`、`resheight`）。`screen` 记录像素尺寸 `[width, height]`。`pixel_perfect` 记录相机 PixelPerfectCamera 的 `{"enabled", "pixel_ratio", "assets_ppu"}` 或 `null` |
| `screen_passes` | `PlayerCamera` 的全屏处理材质包括 `mainScreenPass`、`blurPass`、`damagePass`、`bonusPass`。每项为 `{"material", "shader", "floats": {"_Name": value}}` 或 `null`。`mainScreenPass` 包含 `_PosterizeSteps` 和 `_Brightness` |
| `extra_sprites` | 游戏运行时生成的精灵在 `sprites.json` 中的键，包括 `crystalring`（重力水晶环，预制体 `Special/crystalring`）和 `crystalringmessy`（`Sprites/crystalringmessy`） |

`components` 以 Volume 组件类型名为键，如 `Bloom`、`ColorAdjustments`、`Tonemapping`。每个组件写作 `{"active", "parameters": {"<field>": {"override", "value"}}}`。值可以是数字、布尔值、以数组表示的颜色或向量、以字符串表示的枚举名，或写作 `{"name", "key"}` 的纹理。参数标记为 `override: false` 时，渲染器采用 URP 默认值。

#### multiplayer

```json
{
  "mod": "casualties_together", "version": "5.5.8", "role": "host", "anonymized": false,
  "players": [{"index": 1, "name": "...", "local": true, "host": true, "object": 1000, "body": 1002,
               "char_type": 0, "position": [x, y], "alive": true, "body_frozen": false}],
  "chunk_sleep_objects": 0,
  "inactive_by_counts": {"casualties_together:cull_world": 1234, "casualties_together:wallhole_zones": 98},
  "net_synced_objects": 2345,
  "lookups_missing": []
}
```

- `role` 可取 `offline`（Together 已启用，但未建立会话）、`host`、`dedicated_server` 或 `client`。读取失败时为 `null`。
- `players` 按 Together 网络 ID 排序。`index` 从 1 起算，在同一份导出内固定。`object` 指向 `objects.jsonl` 中的角色根对象，`body` 指向带 `Body` 组件的对象。没有身体的玩家（如旁观者）这两项均为 `null`。
- `name` 是 Together 显示的玩家名。开启 `AnonymizePlayers` 后，名字改为 `Player <index>`，`anonymized` 为 true。插件也会替换对象名、路径、TextMeshPro 文本和 `skipped.json` 中出现的玩家名，见 objects.jsonl。
- 自 0.3.1 起，Together 在本客户端冻结远端玩家身体时，`body_frozen` 为 true。自 Together 5.5.6 起，离开客户端视野的远端玩家保留当时的姿势，物理模拟暂停，灯光等组件关闭，`objects.jsonl` 中的 `enabled` 因而为 false。实测根对象的 `position` 仍随玩家移动。本地玩家和房主导出中该标记为 false，读取失败时为 `null`。早于 5.5.6 的 Together 没有冻结身体的机制。
- 地图截图可能会被分享。显示名牌或玩家列表的工具应允许用户改为显示 `Player <index>`，以保护玩家姓名。
- `chunk_sleep_objects` 是带 `casualties_together:chunk_sleep` 标记的对象数，即 Together 为节省运行时间而通过区块休眠关闭的对象，见对象的 `inactive_by`。自 Together 5.5.7 起，区块休眠不再关闭对象，该值为 0。自 0.3.1 起，`inactive_by_counts` 按 `inactive_by` 标记分别计数，统计被关闭的对象应以它为准。
- `net_synced_objects` 是 Together 通过网络同步的对象数，见 `net_synced`。
- Together 会调整生成后的地图。例如，5.5.6 会清除最上排区块的液体、间歇泉、锯片、线圈、枪雷、钟乳石、捕兽夹和尖刺陷阱。`placements.jsonl` 仍记录生成时最初放置的内容。
- 导出省略了 Together 在地图生成前发给客户端的随机状态，以及聊天、PvP、复活、名牌等规则。测试中，即使随机状态相同，客户端和房主放置的结构也有差异，游戏也没有输入种子的入口。这些规则只影响游玩过程。后续读取工具如有需要，可扩展这两项。

#### names

```json
{
  "language": "zh-CN", "language_name": "简体中文", "language_version": "1.0.2",
  "entries": {
    "main": {"bandage": {"text": "绷带"}, "mymoditem": {"text": "My mod item", "from": "mod"}},
    "buildings": {"lifepodbuttonheat": {"text": "温度开关"}, "KMPSR_Lifepod": {"text": "KMPSR_Lifepod", "missing": true}},
    "other": {"redsludge": {"text": "猩红垢泥"}, "layertitle1": {"text": "砾石荒原"}}
  },
  "fluids": {
    "7": {"ns": "other", "key": "redsludge"},
    "8": {"ns": null, "key": null, "text": "Glowing goo", "mod": "mylake"}
  }
}
```

游戏通过 `Locale.GetString(key, type)` 查找名称。命名空间有 `main`（物品）、`buildings`（建筑和生物）、`moodles` 和 `other`。`objects.jsonl` 中的 `name_ref`，以及层的 `layer.title_ref`、液体的 `fluids`，均用命名空间和键指向 `entries`。两个值必须精确匹配。键区分大小写，可含 `/`。同一个键可以在不同命名空间对应不同文本。

- `language` 取自 `Locale.currentLangName`，即游戏 `Lang` 目录中的语言文件名，如 `EN`、`zh-CN`。`language_name` 和 `language_version` 也取自该文件。当前语言缺少翻译时，游戏直接显示键名。
- `entries` 只收录本次导出引用的键。`text` 是游戏实际显示的文本，保留换行和富文本标签。物品取 `ItemInfo.fullName`，该值可能由 CUCoreLib 等模组设置。其他名称取 `Locale.GetString` 的返回值，包括模组补丁对它的修改。
- `from: "mod"` 表示模组提供了显示文本，当前语言文件中没有该键的文本，或文件中的文本与实际显示不同。无法确定这段文字的语言。如果模组已把翻译合并进游戏语言文件（CUCoreLib 支持此操作），导出器无法区分其来源。
- `missing: true` 表示没有来源提供文本，游戏显示键名，`text` 等于键名。只有该标记表示缺失，`???` 等文本可以是实际翻译。
- `fluids` 只列出本层出现的液体，以 `fluid.u8.bin` 中的液体值为键。对每种值，插件选取一个该液体所在的格子，调用 `FluidManager.LiquidName` 取得名称。原版游戏只在这个方法内部使用七个语言键，由插件补录其对应关系。它们都属于 `other`。1 为 `water`，2 为 `lumalgae`，3 为 `oil`，4 为 `sap`，5 为 `dirtywater`，6 为 `magma`，7 为 `redsludge`。
  - 其他值，以及显示文本与原版键不一致的液体，`ns` 和 `key` 均为 `null`，名称写入 `text`。CUCoreLib 液体另含 `mod`，引用 `mods.json` 的 `liquid_tiles` 中的 ID。这些名称属于地图上的液体。采集后所得液体的 ID 见 `fluid_ids`，两者的名称可能不同。
- 部分地层修饰项会在玩家抵达时给层名加橙色前缀。显示完毕后游戏会将其清除，导出中不包含此前缀。
- 目前未导出采集所得液体的名称、玩家是否辨认出物品、地块名称和描述。未辨认物品在游戏中可能显示通用名，如 `unknownmedical`。

### blocks.u16le.bin

取自 `WorldGeneration.worldBlocks`，单元格的值是 `palette.json` 中 `tiles` 的索引。0 代表空气。

### fluid.u8.bin

取自 `FluidManager.fluid`。0 表示空格。值 `v > 0` 对应粒子系统 `v - 1`，也就是 `liquids.json` 中的 `liquids[v - 1]`。`world.json` 中的 `fluid_ids` 直接以 `v` 为键，给出采集这种液体时游戏使用的液体物品 ID。例如，1 对应 `groundwater`，6（岩浆）的物品 ID 为空。

### tile_xform.u8.bin

插件通过 `GetTransformMatrix` 从区块 Tilemap 读取每个世界瓦片的朝向。矩阵的线性部分为 `R(q) · diag(f, 1)`。`R(q)` 表示逆时针旋转 `q × 90°`，镜像时 `f` 等于 −1。

| 位 | 含义 |
|---|---|
| 0–1 | `q`，即逆时针旋转的四分之一圈数 |
| 2 | 镜像标记，先将 x 取反，再旋转 |
| 3–6 | 保留位，始终为 0 |
| 7 | 普通编码要求矩阵的线性部分为 `R(q) · diag(f, 1)`、平移为零、z/w 部分为单位矩阵。任一条件不满足时，置位 7，位 0–6 清零。完整矩阵见 `tile_xform_extra.jsonl` |

同时沿 x、y 镜像等价于旋转 180°，所以游戏中的双轴翻转写成 `q + 2`，位 2 不置位。

`tile_xform_extra.jsonl` 每行格式为 `{"x": <block x>, "y": <block y>, "m": [16 floats, column-major]}`。

区块的 `randomize` 为 `none` 时仍使用单位矩阵，见 `chunks.json`。

### chunks.json

```json
{
  "chunk_width": 16, "chunk_height": 16,
  "chunks": [{
    "cx": 0, "cy": 0,
    "randomize": "natural",
    "renderer_enabled": false,
    "tilemap_object": 123,
    "tile_mismatches": 0,
    "background": {"object": 456, "sprite": "...", "color": [...], "sorting": {...}, "material": "...", "draw_mode": "Tiled", "size": [64, 64], "position": [x, y, z]}
  }]
}
```

- `randomize` 表示区块的瓦片朝向如何生成。
  - `natural` 表示区块曾进入视野，游戏已经随机设置朝向。插件直接从 Tilemap 读取编码。
  - `computed` 自 0.1.7 起用于从未进入视野的区块。插件按 `ChunkScript.RandomizeTiles` 的算法计算朝向，每个区块各取随机初值，结果只写入导出文件。区块首次显示时，游戏会自行随机取值。两次服从同一分布，具体朝向可能不同。
  - `forced` 是 0.1.2–0.1.6 的做法。插件在读取前对游戏中的 Tilemap 调用 `RandomizeTiles`，导致碰撞体长时间重建。后续版本改用 `computed`。
  - `none` 表示禁用了随机朝向且该区块从未随机化，使用单位矩阵。
- `tile_mismatches` 统计 Tilemap 中的瓦片与 `palette.tiles[block]` 不一致的单元格数。
- `background` 记录 `ChunkBack` 的 SpriteRenderer，没有时为 `null`。

### palette.json

```json
{
  "tiles": [{"index": 0, "asset": null, "block_info": {...}}, {"index": 1, "asset": "789", "block_info": {"name": "...", "health": 1.0, "noVariation": false, "...": "..."}}],
  "tile_assets": {"789": {"name": "...", "type": "Tile", "sprite": "...", "color": [...], "flags": "...", "collider_type": "...", "transform": [16 floats]}},
  "biome_titles": ["..."],
  "tile_colors_unused": [[...]],
  "special_null_tile": "790"
}
```

- `tiles[i]` 描述 ID 为 `i` 的地块。`asset` 是 `tile_assets` 中的键。
- `block_info` 取自 `WorldGeneration.GetBlockInfo(i)`，该查询只读取数据。
- 自 0.3.0 起，模组库注册的瓦片带有 `mod` 字段，如 `{"source": "cucorelib", "id": "mytile", "owner": "<plugin guid>"}`。CUCoreLib 在游戏启动时分配地块数字 ID，同一数字在另一份导出中可能指向不同瓦片。模组提供的字符串 `id` 保持稳定。
- `tile_assets` 包含地块类型表和 `tilemaps.jsonl` 中出现的所有瓦片资源。
- `tile_colors_unused` 取自 `WorldGeneration.tileColors`。游戏不读取这组值，渲染时应使用实际材质和精灵的颜色。

### liquids.json

```json
{
  "liquids": [{
    "type": 0, "fluid_value": 1, "id": "groundwater",
    "particle_object": "<prefab name>", "material": "...", "sorting": {...},
    "swatch": "liquids/0.png",
    "start_color": [...], "start_size": 1.25
  }],
  "surface_rule": {"cell_size": 1.25, "surface_height": 0.625, "surface_offset_y": -0.3125}
}
```

自 0.3.0 起，模组库注册的液体带有 `mod` 字段，如 `{"source": "cucorelib", "id": "mylake"}`。CUCoreLib 自行绘制这些液体。要获得游戏内颜色，请使用 `mods.json` 中的 `display_color`，而非色样。

游戏只在相机附近绘制液体。每个有液体的格子绘制一个粒子，默认是边长为 `cell_size` 的正方形，中心与地块中心重合。格子 `(x, y)` 满足 `fluid[x, y+1] == 0 && (fluid[x+1, y] == 0 || fluid[x-1, y] == 0)` 时视为液面。这个判定只读取液体网格，越界视为 0，游戏也不会绘制最外圈。液面格的高度为 `surface_height`，中心沿 y 轴移动 `surface_offset_y`。平坦水面中间的格子仍是全高，只有侧面临空的顶部格子减半。

`FluidManager.liquidColors` 的 alpha 接近 0，不宜直接用作渲染颜色。色样是把粒子材质渲染到 32×32 纹理所得的近似值，可与 `materials.json` 对照。

### sync.json

仅联机客户端写入此文件，即 `world.json` 中 `multiplayer.role` 为 `client` 时。客户端先用房主的随机状态自行生成地图，再接收房主的对象，以及玩家附近的地块和液体数据。其他区域保留客户端自己的结果。实测中，在生成前已连接的客户端与房主有相同的洞穴轮廓，但结构位置不同，整层有 7% 的地块不同。地图生成后才加入的客户端连基础地形也不同，差异占 38%。

```json
{
  "role": "client",
  "sync_chunk_tiles": 32,
  "grid": [32, 32],
  "tiles": {
    "log": "installed",
    "region_now": {"x": 4, "y": 10, "w": 8, "h": 8},
    "checked_seconds_ago": [[null, 12.3, ...], ...],
    "map_sync": {"version": "0.1.0", "state": "running", "regions_requested": 40, "chunks_received": 380,
                 "confirmed_seconds_ago": [[null, 30.4, ...], ...], "lookups_missing": []}
  },
  "fluid": {"regions": [{"player": 2, "chunks": {"x": 5, "y": 12, "w": 3, "h": 3}}]}
}
```

- 世界按 `grid` 划分为同步区块，每块含 `sync_chunk_tiles` × `sync_chunk_tiles` 个地块。同步区块 `(cx, cy)` 的 x 范围为 `cx * 32` 到 `cx * 32 + 31`，y 的算法相同。区域范围以同步区块为单位。
- 客户端约每秒向房主发送玩家附近各同步区块的哈希值。房主发回哈希不符的区块。`checked_seconds_ago[cx][cy]` 记录上次核对距导出的秒数，在当前层未核对过时为 `null`。核对后房主所做的更改不在这次确认范围内。
- 自 0.3.2 起，安装 `CuWorldExport.MapSync` 后才有 `map_sync` 数据，否则为 `null`。助手在后台向房主核对远处的区域，每个区域请求两次。每次请求特意让一个区块的哈希不匹配，房主发回这个区块，即可确认请求已送达。第二轮结束后，助手把区块记为已确认，表示房主已发回副本或判断哈希一致。如果两轮都丢失修正数据，仍可能误判为一致。自 Together 5.5.7 起，房主在 2 秒内不会把同一区块重发给同一玩家。助手 0.1.0 的第二轮可能落在这段时间内：探针收不到回应时，助手会稍后重试；第一轮丢失的修正数据也无法由第二轮补回，误判为一致的可能性因此增加。助手 0.1.1 只选 2.5 秒内没有收到过的区块作为探针，并在区域内 2.5 秒没有收到区块后才发第二轮。
  - `confirmed_seconds_ago` 和 `checked_seconds_ago` 的布局相同，关闭助手时前者为 `null`。`state` 可取 `off`、`waiting`、`running`、`idle`（近期已全部确认）、`stopped: <reason>` 或 `failed: <error>`。`checked_seconds_ago` 对每个区块取助手确认与常规核对中较近的一次。
- `log` 为 `installed` 表示导出器已记录核对。若为 `missing`（找不到 Together 方法）或 `failed: ...`（出错后停止记录），`checked_seconds_ago` 只包含助手确认。没有助手确认时为 `null`。此时仍可得到 `region_now`。
- `region_now` 是导出时客户端正在核对的区域，计算方法与 Together 一致。
- 房主逐个同步区块，将各客户端玩家身边的液体发给所有客户端。房主自己的角色不在此范围。`fluid.regions` 列出导出时的这些区域，其余区域由客户端自行模拟。玩家站在液体外时，房主还会发送其下方区块，此额外区块不列入清单。

### mods.json

按模组分别记录注册内容。如果没有加载受支持的模组，文件内容是空对象。

```json
{"cucorelib": {
  "version": "1.2",
  "tiles": [{"index": 43, "id": "mytile", "owner": "<plugin guid>"}],
  "liquid_tiles": [{"fluid_value": 8, "id": "mylake", "display_color": [...], "display_name": "...",
                    "display_description": "...", "visual_sprite": "<sprite key>", "visual_material": "<material key>",
                    "info": {...}}],
  "buildings": [{"id": "mycrate", "owner": "<plugin guid>"}],
  "structures": ["myhut"],
  "lookups_missing": []
}}
```

- 插件通过反射调用 CUCoreLib 的公共注册表查询。如果当前版本缺少某个查询，`lookups_missing` 会列出其名称，相应数据以空列表或 `null` 表示。如果读取某一节失败，该节为 `null`，错误写入 `skipped.json`。
- `owner` 是注册该条目的插件 GUID。CUCoreLib 无法确定时为 `null`。
- `info` 是 CUCoreLib 的 `CustomLiquidTileInfo` 字段记录。

[Custom Structures](https://github.com/jimmyking9999999/CU-Custom-Structures)（`com.Jimmyking.morestructures`）

```json
{"custom_structures": {
  "version": "1.4.0",
  "structures": [{"id": "BrickFactory", "width": 40, "height": 22, "spawn_counts": [0, 1, 1, ...]}],
  "world_layer": {"title": "...", "source_file": "MyLayer.ms2.json"},
  "lookups_missing": []
}}
```

- `structures` 列出全部已加载的结构定义。`width` 和 `height` 以地块为单位，结构没有编译好的形状时为 `null`。`spawn_counts[i]` 是定义文件为第 `i` 层指定的放置次数，玩家的 Custom Structures 设置可改变实际次数。
- Custom Structures 世界项目替换本层地形时，`world_layer` 记录该项目，否则为 `null`。替换后的层没有原版结构和液体。
- 各结构的实际放置位置见 `placements.jsonl`。
- 插件通过反射读取 `Custom_Structures.WorldGenerationPatcher` 的静态字段 `StructureLocations`、`StructureDefinitions` 和 `WorldLayerSelectionCache`。缺失的字段列在 `lookups_missing`。

### materials.json

`{"<key>": {"name", "shader", "shader_info", "render_queue", "keywords": [...], "properties": {"_Name": {"type": "Color" | "Float" | "Range" | "Vector" | "Texture" | "Int", "value": ...}}}}`

自 0.1.1 起，`shader_info` 描述第一个子着色器。`light_modes` 列出每个绘制阶段的 `LightMode` 标签，`light_keywords` 列出含 `LIGHT` 的着色器关键字。若存在 `USE_SHAPE_LIGHT_TYPE_*` 关键字，`lit_2d` 为 true，表示 URP 2D 光照会影响该材质。

纹理属性值为 `{"name", "width", "height"}` 或 `null`。自 0.2.0 起，属性还包含 `key`，可在 `textures.json` 中找到实际纹理。因此液体噪声、WallHole 地面等着色器纹理均可直接从导出读取。

### objects.jsonl

每行记录一个 GameObject。插件遍历当前场景的所有根对象及其子对象，包括未激活的对象。`DontDestroyOnLoad` 场景中的对象以及资源本身不在此表中。

```json
{
  "id": 1000, "parent": null, "path": "Experiment(Clone)/Body/Head",
  "name": "Head", "base_name": "Head",
  "active_self": true, "active_in_hierarchy": true,
  "tag": "Untagged", "layer": 0,
  "position": [x, y, z], "rotation": [x, y, z, w], "euler_z": 0.0, "lossy_scale": [x, y, z],
  "local": {"position": [...], "rotation": [...], "scale": [...]},
  "category": "player",
  "chunk": [cx, cy], "chunk_active": true,
  "in_container": null,
  "components": [{"type": "UnityEngine.SpriteRenderer", "...": "..."}]
}
```

- `base_name` 去掉了 `(Clone)` 后缀。Unity 读不到标签时 `tag` 可为 `null`。`euler_z` 以度为单位，范围为 0 至 360。
- `category` 提供分类建议，渲染器可按需要另行分类。

  | 分类 | 含义 |
  |---|---|
  | `terrain` | 世界区块的 Tilemap 及其 `ChunkBack` 背景，其内容也见网格文件和 `chunks.json` |
  | `world` | 地图生成的实体、物品和结构部件 |
  | `player` | 玩家角色及其所有子对象。自 0.3.0 起包括联机会话中每名玩家的角色 |
  | `camera` | 主相机下的对象 |
  | `ui` | Canvas 下的对象 |
  | `overlay` | 视野、辐射线等全屏辅助对象 |
  | `fx` | 短时特效，如受击闪光、伤害数字、尘埃、爆炸和地块裂纹 |
  | `scene` | 场景文件自带的背景、边界墙和管理器 |
- `chunk` 记录对象所在的区块。若对象在世界范围外，则为 `null`，此时 `chunk_active` 也为 `null`。区块渲染器启用时，`chunk_active` 为 true。物理、AI 和逆向运动学（IK）只在活动区块运行，其他区块中的对象可能尚未落稳。
- `in_container` 指向最近一个带 `Container` 组件的祖先对象。
- 自 0.3.0 起，联机时每个玩家角色的根对象带有 `player`，格式为 `{"index": <world.json multiplayer index>, "local": <bool>}`。
- 自 0.3.3 起，带 `Item` 或 `BuildingEntity` 组件的对象可包含 `name_ref`。其 `{"ns", "key"}` 指向 `world.json` 的 `names.entries`。物品使用物品 ID，建筑使用启动时用于取名的建筑 ID。例如对象 `HeatButton` 使用 `{"ns": "buildings", "key": "lifepodbuttonheat"}`。Casualties Together 把网络副本改名为 `SyncInfo(...)`，语言键仍相同。
  - 建筑的语言键和当前 `id` 可能不同。例如商人起初都是 `trader`（英文显示为 “Survivor”），随后 Together 把 ID 改为 `trader1`、`trader2` 或 `trader3`。这时 `name_ref` 另存当前 `id`，按类型分组时优先使用 `id`。
  - 实例显示不同文字时另有 `text`，如玩家写的物品标签或模组改写的建筑名。该值只对该实例有效。ID 为空的对象没有 `name_ref`。
- 自 0.3.0 起，`net_synced: true` 标记 Together 通过网络同步的对象，仅联机有效。客户端导出中的这些对象是房主对象的副本。没有标记的世界对象是客户端自行生成后留下的。
- 自 0.3.0 起，`inactive_by` 标明哪个模组关闭了游戏原本会保持激活的对象。要按游戏世界的完整状态绘图，请把带标记的对象当作活动对象，子对象仍使用各自的 `active_self`。未来遇到未知标记也采用相同规则。Together 的关闭范围随版本和设置变化。
  - `casualties_together:chunk_sleep` 表示远离玩家的物品和建筑，只出现在 Together 5.5.6 及更早版本中。到 5.5.5 为止，范围是每名玩家周围 3×3 区块以外。5.5.6 默认启用 `CpuAdv`，以每名玩家的相机视野再加 8 个单位为界，敌人和危险物则加 60 个单位。
  - `casualties_together:cull_world` 自导出器 0.3.1 起支持 Together 5.5.6 及以上版本，标记被视野裁剪关闭的物品、建筑、生物和墙洞。在 5.5.6 中，这些对象通常位于视野边缘。自 5.5.7 起，区块休眠只登记对象，由视野裁剪关闭所有远处对象，范围与上一项 5.5.6 的规则相同，因此远处对象都带这个标记。视野裁剪在第 11 层不运行。
  - `casualties_together:wallhole_zones` 自 0.3.1 起标记本机玩家周围 3×3 区块以外的墙洞，也就是区块 Tilemap 内的 `wallholes` 对象。0.3.0 不标记这些对象。
- Together 的对象名使用 `<prefix><name>` 或 `<prefix><name>_<suffix>`。前缀有 `Character_`、`Body_`、`CharacterNametag_`、`GenCharacter_`、`PlayerObject_`、`fingerpointercircle_`、`fingerpointerarrow_`，名牌文本就是玩家名。启用 `AnonymizePlayers` 后，导出器把这类路径片段中的姓名，以及与玩家名完全相同的字符串，替换为 `Player <index>`。其他文本中夹带的姓名会保留。
- 模组组件只列出类型，省略内部字段。

#### 组件

Transform 的数据放在对象字段中。每个组件有 `type`（完整类型名），支持启停的组件另有 `enabled`。缺失的脚本写作 `{"type": "<missing script>"}`，序列化失败的组件带 `$error`。能识别的 Unity 类型另有下表中的字段，Assembly-CSharp 类型另有 `fields`，其他类型只记录 `type`。

| 类型 | 附加字段 |
|---|---|
| `SpriteRenderer` | `sprite`, `color`, `flip_x`, `flip_y`, `draw_mode`, `size`, `tile_mode`, `mask_interaction`, `sorting`, `material`, `bounds` `{"min", "max"}` |
| `LineRenderer` | `use_world_space`、`positions`、`loop`、`start_width`、`end_width`、`width_multiplier`、`start_color`、`end_color`、`material`、`sorting`。自 0.1.2 起，若导出器运行了腿部 IK，则有 `ik_forced: true`。自 0.1.4 起增加 `texture_mode`（`Stretch`、`Tile` 等）和 `main_texture`，后者是 `textures.json` 中的键 |
| `TrailRenderer`, `MeshRenderer` | `material`, `sorting`, `bounds` |
| `ParticleSystem` | `particle_count`, `max_particles`, `is_playing`, `start_color`, `start_size`, `material`, `sorting`, `render_mode` |
| `Light2D` | `light_type`、`color`、`intensity`、`inner_radius`、`outer_radius`、`inner_angle`、`outer_angle`、`falloff_intensity`、`sorting_layers`（排序层 ID 列表或 `null`）。自 0.1.1 起增加 `overlap_operation`、`light_order`、`blend_style`、`volume_intensity`、`volume_enabled`、`cookie_sprite`、`shadows_enabled`、`shadow_intensity` |
| `TMP_Text` (TextMeshPro) | `text`, `color`, `font_size` |
| `Rigidbody2D` | `body_type`, `simulated`, `velocity`, `angular_velocity`, `sleeping`, `mass`, `gravity_scale` |
| `Collider2D` | `is_trigger`, `bounds` |
| `Tilemap` | `tilemap` 是 `tilemaps.jsonl` 中的记录 ID。世界区块为 `null` |
| `TilemapRenderer`、`ParticleSystemRenderer` | 没有额外字段，渲染数据与对应的 Tilemap 或 ParticleSystem 一起写入 |
| `Animator` | `controller`（名称或 `null`）、`speed` |
| `Camera` | `orthographic_size` |

自 0.1.2 起，`WaterContainerItem` 组件还包含 `derived`，记录 `average_color`、`current_total`、`capacity` 和 `fill_amount`。游戏在首次绘制容器时才设置子对象 `LiquidFill` 的颜色和液面高度。因此远处容器自身的字段可能仍是白色，`_FillAmount` 为 0。`derived` 给出游戏绘制时会设置的值。

`ForceLegIk` 自 0.1.2 起默认开启。导出器在未激活区块中对 IK 控制点运行 60 帧 `IKHandle.UpdateIK`，再按 `IKHandle.Update` 的方式写入 LineRenderer。自 0.3.1 起也处理被模组关闭的对象（`inactive_by`），例如 Together 关闭的远处生物。此操作更新腿部状态，自 0.1.9 起也更新 `GrabberPlant.tipPos`。这些 LineRenderer 带 `ik_forced: true`，姿势为近似值。到 0.3.0 为止，插件直接调用 `IKHandle.Update`。Together 5.5.5 会跳过本机玩家区块以外的这项调用，因此这些旧导出中强制处理过的线条会缩在一个点上。

- `SpiderHandler` 控制的生物若从未移动，腿的目标仍在腿根，肢节仍停在世界原点附近的预制体位置。直接求解 IK 会让所有腿向原点折叠。0.1.2–0.1.4 保存的就是这种姿势。自 0.1.5 起，插件先沿身体中心到腿根的方向将每条腿摆直，再把目标点设在该方向腿长的 85% 处，得到接近行走后的展开姿势。
- `GrabberPlant` 从未运行 `Update` 时，触手尖端保持在 `tipPos = (0, 1)`，直接求解 IK 会将整条触手折叠在根部（0.1.2–0.1.8）。自 0.1.9 起，导出器按 `GrabberPlant.Update` 的方式模拟空手状态下的尖端移动，时间倍率为 1，使用植物自身的噪声和随机偏移，只读查询 `Physics2D` 的地面信息，并在每一步求解 IK。最初以 1/60 秒为步长模拟 30 秒，自 0.1.11 起改为每步 0.05 秒、共 15 秒。触手会像游戏中那样弯曲，具体形状是一次模拟的结果。

#### 组件字段

`fields` 包含 Assembly-CSharp 组件公开和私有的实例字段。通用字段读取只通过反射取值，不调用属性 getter 或游戏方法，因此读取本身没有副作用。

- 基本类型和字符串按原值写入，枚举写名称。
- `Vector2/3/4`、`Vector2Int/3Int`、`Quaternion`、`Color` 写作数组。`Rect` 写作 `{"x", "y", "w", "h"}`，`Bounds` 写作 `{"center", "size"}`。
- Unity 对象写作引用，见前文的“引用”。
- 数组、列表及其他 `IList` 集合写作数组。超过配置上限时，写作 `{"$truncated": <length>, "items": [first items]}`，保留原长度及前若干项。多维数组只记录各维长度 `{"$multidim": [lengths]}`。
- 字典写作 `[[key, value], ...]`。
- 普通 C# 对象在配置深度内写作 `{"$type": "...", "fields": {...}}`，更深的对象只保留 `{"$type": "..."}`。
- 委托、事件、协程和指针写作 `{"$type": "..."}`。
- 读取字段时抛出异常，则写作 `{"$error": "..."}`。

### tilemaps.jsonl

世界区块以外的 Tilemap 每个占一行，例如结构的背景 Tilemap。

```json
{
  "id": 1, "object": 555, "path": "...",
  "cell_bounds": {"min": [x, y, z], "size": [x, y, z]},
  "tile_anchor": [...], "orientation": "XY", "color": [...],
  "position": [...], "lossy_scale": [...], "rotation": [...],
  "renderer": {"enabled": true, "sorting": {...}, "material": "...", "mode": "Chunk", "sort_order": "BottomLeft"},
  "cells": [[x, y, "<tile asset>", <xform>, [r, g, b, a] | null]]
}
```

只记录非空单元格。`<xform>` 使用与 `tile_xform.u8.bin` 相同的编码。位 7 置位时，第六个元素存放矩阵的 16 个浮点数。

### placements.jsonl

插件在地图生成方法返回时通过 Harmony 后置补丁记录每次调用。

```json
{"seq": 0, "method": "GenerateObjectAtPos", "space": "block", "pos": [x, y],
 "tilemap": {"name": "...", "root": "...", "cell_bounds": {...}}, "prefab": null,
 "args": {"blockChance": 0.75, "genMode": true}, "during_generation": true, "biome_depth": 3}
```

| 方法 | `space` | `pos` 的含义 |
|---|---|---|
| `GenerateObjectAtPos`、`GenerateObjectAtPosFast` | `block` | Tilemap 单元格 (0, 0) 落入的地块 |
| `GenerateEntityAtPos` | `world` | 传给方法的世界坐标。方法放置子对象前会减去 0.5。`prefab` 是预制体 GameObject 的名称 |
| `GenerateTree`、`GenerateBigMushroom` | `block` | 根部地块 |
| `cucorelib:StructureRegistry.PlaceStructure` | `world` | CUCoreLib 结构中心。`prefab` 是结构 ID，`args` 中的 `width` 和 `height` 分别为以地块计的宽和高 |
| `custom_structures:StructureLocations` | `world` | Custom Structures 结构中心。`prefab` 是结构 ID，`args` 中的 `width` 和 `height` 分别为以地块计的宽和高 |

插件导出时会从 Custom Structures 的当前层列表复制 `custom_structures:StructureLocations`，追加在钩子记录之后。即使 `placements_complete` 为 false，这些条目仍可能存在，其 `during_generation` 为 `null`。

`tilemap.cell_bounds` 与 `tilemaps.jsonl` 中同名字段的结构一致。游戏开始生成新世界时，日志重新计数。如果插件在生成后才加载，钩子日志为空，`placements_complete` 为 false。读取器应能处理缺少放置记录的情况。

### overlays

- `block_damage.json` 取自 `WorldGeneration.blockDamages`，格式为 `[{"pos": [x, y], "damage": <float>}]`。
- 存在 `fungalRainMap` 时，`fungal_rain.png` 按纹理原始大小写入 PNG。与其他导出 PNG 相同，图像首行对应纹理最上方（y 最大的一行）。

### sprites.json

```json
{"<key>": {"name": "...", "texture": "...", "texture_size": [w, h],
           "rect": [x, y, w, h], "texture_rect": [x, y, w, h], "texture_rect_offset": [x, y],
           "pivot": [px, py], "pixels_per_unit": 8.0, "border": [l, b, r, t],
           "packed": false, "png_rect": [x, y, w, h], "png": "sprites/<sha1>.png",
           "texture_runtime": false}}
```

- `rect` 和 `pivot` 均以像素计。`pivot` 相对于 `rect` 左下角。所有矩形写作 `[x, y, w, h]`，y 从纹理底部向上计。
- `png` 保存 `png_rect` 所包围的纹理像素。该范围取 `texture_rect`，若 `texture_rect` 为 `null`（紧密打包的精灵可能如此）则取 `rect`，再向外取整到完整像素并裁到纹理边界。关闭精灵导出或读取失败时，该值为 `null`。
- 放置 PNG 时，从 `rect` 左下角起，偏移 `texture_rect_offset + png_rect.xy − texture_rect.xy` 个像素即为 PNG 左下角。`texture_rect` 为 `null` 时改用 `png_rect.xy − rect.xy`。对于打包的精灵，也可将 PNG 视为覆盖整个 `rect`。
- 打包进图集的精灵标记为 `packed: true`。读不到 `texture_rect` 时，`uv_rect` 记录精灵 UV 在图集中的外接矩形，`png_rect` 据此计算。游戏 1.0.2 没有使用精灵图集。
- 读取失败的条目写作 `{"png": null, "$error": "..."}`。
- 多个键可以共用一份 PNG。
- 自 0.3.0 起，`texture_runtime` 为 true 表示纹理由运行中的游戏创建，例如模组纹理或联机皮肤。这些纹理不进入精灵缓存。

### textures.json

自 0.1.4 起，条目格式为 `{"<key>": {"name", "size": [w, h], "wrap_mode", "filter_mode", "png": "textures/<sha1>.png" | null}}`。键为纹理实例 ID。PNG 保存整张纹理，首行对应纹理顶部。

自 0.2.0 起，每项另有 `wrap_u` 和 `wrap_v`（各轴的寻址模式）、`srgb`（采样时是否进行 sRGB 解码）及 `graphics_format`。PNG 保留纹理中的存储值。sRGB 纹理保留 sRGB 编码颜色，线性纹理（`srgb: false`，如噪声图或查找表）保留原值。早于 0.2.0 的导出器会将线性纹理编码为 sRGB。

### skipped.json

`{"counts": {"<reason>": <int>}, "samples": {"<reason>": ["<path>", ...]}, "errors": [{"path", "component", "message"}], "error_count": <int>}`

只记录组件类型名时，原因写作 `component-type-only:<type>`。`errors` 保留前 500 个错误，`error_count` 记录错误总数。

## 版本兼容

旧读取器可以忽略的新增字段沿用 `schema_version` 版本 1。破坏兼容性的变更需要提高该版本号。
