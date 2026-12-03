# cuwe-reader

创建于 2026-11-28。

`cuwe_reader` 用于读取和校验《Casualties Unknown》的 CUWE 世界导出。CuWorldExport 每次把已生成的一层写入一个 `.cuwe.zip` 文件或普通目录。读取器遵循 schema 版本 1，字段定义以[导出格式](../docs/format.md)为准。

需要 Python 3.11 或更高版本、NumPy 和 Pillow。

## 安装

在本目录使用 uv 安装依赖，然后校验一份导出。[uv 使用说明](https://docs.astral.sh/uv/)

```sh
uv sync
uv run cuwe validate path/to/export.cuwe.zip
```

在其他目录运行时，给 `uv run` 加上 `--project path/to/python`。如果使用 pip，在仓库根目录运行 `pip install ./python`。

## 命令行

```sh
cuwe validate <path>   # check the export, print a summary; exit code 1 on problems
cuwe info <path>       # layer, size, counts, top block ids, liquids, object categories
```

`<path>` 可指向 `.cuwe.zip` 或导出目录。校验成功时退出码为 0，发现问题为 1，无法打开路径为 2。

## Python API

```python
from cuwe_reader import open_export, validate, decode_xform, block_to_world

with open_export("export.cuwe.zip") as export:
    print(export.world["layer"]["title"], export.blocks.shape)
    stone = export.blocks == 2  # grids are indexed [x, y]
    for obj in export.objects():
        if obj["category"] == "player":
            print(obj["path"], obj["position"])
    report = validate(export)
    print(report.ok, report.problems)
```

| 接口 | 返回值或用途 |
|---|---|
| `open_export(path)` | 从 `.cuwe.zip` 或目录打开 `Export`。数据文件可在归档根目录或唯一一层外部文件夹中。用 with 语句管理，或手动调用 `close()` |
| `Export.manifest`、`world`、`chunks`、`palette`、`liquids`、`materials`、`sprites`、`skipped` | 对应同名 JSON 文件解析后的数据 |
| `Export.block_damage` | 将 `overlays/block_damage.json` 读为列表 |
| `Export.blocks` | `np.uint16` 数组，形状为 `(width, height)`，按 `[x, y]` 取值 |
| `Export.fluid`、`Export.tile_xform` | 相同形状的 `np.uint8` 数组 |
| `Export.tile_xform_extra` | `{"x", "y", "m"}` 记录的列表 |
| `Export.objects()`、`tilemaps()`、`placements()` | 逐行读取 JSON Lines 记录的迭代器 |
| `Export.objects_by_id()` | 以实例 ID 为键的全部对象字典，结果会缓存 |
| `Export.sprite_image(key)` | 包含 `png_rect` 区域像素的 `PIL.Image`。键为 null、未知或没有对应 PNG 时返回 `None` |
| `Export.read_bytes(relpath)`、`exists(relpath)`、`names()` | 直接访问文件，路径分隔符使用 `/`。含 `..`、`\`、空路径段或以 `/` 开头的路径均不接受 |
| `validate(export_or_path)` | 返回 `Report`，包含 `problems`、`warnings`、`summary`、`ok` |
| `decode_xform(code, extra=None)` | 将 `tile_xform` 编码还原为 2×2 矩阵，见下文 |
| `block_to_world(x, y, world)` | 返回地块中心的世界坐标。`world` 取 `export.world`，也可传入 NumPy 坐标数组 |
| `world_to_block(wx, wy, world)` | 返回世界坐标所在的地块。结果可以超出网格范围 |
| `as_float(value)` | 将 JSON 数字或字符串 `"NaN"`、`"Infinity"`、`"-Infinity"` 读为浮点数 |

JSON 和网格属性首次访问时读取文件，之后复用缓存。网格只读。格式规定将非有限浮点数写成字符串，裸写 `NaN` 或 `Infinity` 会触发 JSON 解析错误。

### 瓦片朝向

`decode_xform(code)` 返回整数矩阵 `R(q) @ diag(f, 1)`。`q = code & 3` 是逆时针旋转的四分之一圈数。位 2 置位时 `f = -1`，先沿 x 轴镜像再旋转。位 7 置位时，将 `tile_xform_extra.jsonl` 中按列排列的 16 个浮点数作为 `extra` 传入，也可传入整条记录或 `tilemaps.jsonl` 单元格的第六个元素。此时返回浮点矩阵。结果只含线性变换，省略平移。保留位 3 至 6 不参与计算。

<a id="validation-rules"></a>

## 校验规则

`validate` 将以下情况列为错误。

- `manifest.json` 缺失或顶层并非 JSON 对象，`format` 不是 `"cuwe"`，或 `schema_version` 不是 1。
- `files` 中的路径缺失、不安全、重复，或列出了 `manifest.json` 自身。
- 清单中的文件缺失，或文件的字节数、SHA-256 与清单不符。
- 缺少格式规范列出的必需文件。
- 导出中的文件未在 `files` 里登记。
- `count` 与下文的计数规则不符。
- `world.json` 的 `size.width` 不等于 `chunk_width` 乘以 `chunk_size`，或 `size.height` 不等于 `chunk_height` 乘以 `chunk_size`。
- 网格文件的字节数不等于 `width * height * item size`。`blocks.u16le.bin` 每格 2 字节，`fluid.u8.bin` 和 `tile_xform.u8.bin` 每格 1 字节。
- 地块 ID 大于或等于 `palette.json` 中 `tiles` 的长度，或 `tiles[i].index` 不等于 `i`。
- 液体值大于 `liquids.json` 中 `liquids` 的长度，`liquids[i].type` 不等于 `i`，或缺少色样文件。
- `tile_xform` 的位 7 置位却没有 `tile_xform_extra.jsonl` 记录，记录对应的网格位 7 未置位，或矩阵元素个数不等于 16。
- `chunks.json` 与 `world.json` 的尺寸不一致，或区块数不等于 `chunk_width * chunk_height`。
- 精灵的 `png` 文件缺失，文件名与其字节的 SHA-1 不符，或像素尺寸与 `png_rect` 不符。
- 两个对象的 ID 重复，或 `parent`、`in_container` 引用的 ID 不存在。
- 文件无法解析，例如 JSON 语法无效或含裸写的 `NaN`。

若 `tile_xform` 中的保留位 3 至 6 置位，或没有计数规则的文件在清单中带有 `count`，只发出警告，校验仍可通过。

### 文件计数

清单中 `count` 的校验方法取决于文件类型。

| 文件 | 计数方法 |
|---|---|
| `*.bin` 网格 | 字节数除以单元格字节数，后者由文件名决定（`u8` 为 1，`u16le` 为 2） |
| `*.jsonl` | 非空行数 |
| 顶层为数组的 `*.json`（`overlays/block_damage.json`） | 数组长度 |
| `chunks.json`、`palette.json`、`liquids.json` | 分别计算 `chunks`、`tiles`、`liquids` 的长度 |
| `sprites.json`、`materials.json`、`mods.json` | 顶层键的数量 |
| `textures.json` | 导出器记录纹理数。当前读取器尚未核对这项计数，会发出警告，仍会检查文件大小和 SHA-256 |
| 其他文件（`world.json`、`skipped.json`、PNG 等） | 无计数 |

## 合成测试数据

`cuwe_reader.testing` 生成可复现的导出样本，为各类字段提供测试值，无需游戏数据。测试直接使用它，也可用[最小示例](../examples/minimal/)写出到磁盘。

```python
from cuwe_reader.testing import build_synthetic

synthetic = build_synthetic()  # files in memory; tests may edit them
synthetic.write("/tmp/x.cuwe.zip")  # or write(path, as_dir=True)
```

`write` 会生成清单，计算各文件的大小、哈希和计数。

## 开发与测试

```sh
uv sync
uv run pytest -q
uv run ruff check .
uv run ruff format --check .
```

测试在临时目录中生成导出，无需安装游戏。
