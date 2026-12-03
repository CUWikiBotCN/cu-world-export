# 生成并查看一份示例地图

创建于 2026-11-28。

这个示例生成一份合成的 CUWE 导出，校验文件并画出预览图，不需要游戏文件。在当前目录运行以下命令，`uv` 将使用[读取器项目](../../python/)。

## 1. 生成示例地图

```sh
uv run --project ../../python python make_synthetic.py /tmp/synthetic.cuwe.zip
uv run --project ../../python python make_synthetic.py /tmp/synthetic.cuwe --dir
```

省略路径时，脚本在当前目录生成 `20261128T120000Z-L2-Hollows.cuwe.zip`。使用 `--dir` 时，目录名去掉 `.zip` 后缀。`--dir` 与插件设置 `PackZip = false` 一样写出普通目录，目标目录须为空或尚未创建。

同样的输入会得到相同的示例，可供网页查看器等工具重复测试。文件遵循[导出格式](../../docs/format.md)，包含以下内容。

- 2 × 2 个区块，每块为 64 × 64 个地块，整层共 128 × 128 格。地形包括泥土、石头、水晶矿、一间砖房和一个金属平台。精灵由 Pillow 绘制，每个 8 × 8 像素。
- 两个洞穴分别含水和酸，并附液体色样。
- 多种 `tile_xform` 编码，其中两个瓦片的位 7 置位，对应矩阵在 `tile_xform_extra.jsonl` 中。
- 每个区块有一个 `ChunkBack` 背景，类别为 `terrain`。两个区块使用 `natural` 随机朝向，另两个使用 `forced`。
- 对象包括带 `SpriteRenderer` 和容器组件的箱子及箱内未激活的绷带、未激活的灯、带两个子精灵的玩家（一个精灵经过翻转和旋转），以及芯片、相机、视野、辐射线、界面文字、尘埃粒子和场景管理器。字段样本覆盖文档列出的各种形式，包括非有限浮点数、缺失的脚本和序列化失败的组件。
- `tilemaps.jsonl` 中的一张结构背景 Tilemap、三条放置记录、材质表、`skipped.json` 和 `overlays/fungal_rain.png`。
- 精灵 PNG 以文件字节的 SHA-1 命名。两个键共用一个 PNG，另有一个精灵缺少 PNG，一个精灵的裁剪区域 `texture_rect` 含小数，一个紧密打包的精灵的 `texture_rect` 为 null。

## 2. 校验文件

```sh
uv run --project ../../python cuwe validate /tmp/synthetic.cuwe.zip
uv run --project ../../python cuwe validate /tmp/synthetic.cuwe
uv run --project ../../python cuwe info /tmp/synthetic.cuwe.zip
```

`validate` 通过时打印摘要和 `OK`，发现错误时列出问题并以状态码 1 退出。[读取器校验规则](../../python/README.md#validation-rules)

## 3. 绘制预览图

```sh
uv run --project ../../python python preview.py /tmp/synthetic.cuwe.zip /tmp/preview.png
uv run --project ../../python python preview.py /tmp/synthetic.cuwe /tmp/preview-small.png --scale 2
```

`--scale` 设置每个地块占多少像素，默认 8。绘制顺序如下。

1. 按 `chunks.json` 绘制区块背景，应用背景颜色和绘制模式。`Tiled` 表示重复平铺精灵。
2. 每个有液体的格子画一个矩形，取色样的平均颜色。液面格按 `surface_rule` 设置高度和偏移。
3. 绘制地块精灵，按 `tile_xform` 旋转或镜像。位 7 置位时读取 `tile_xform_extra.jsonl`。
4. 绘制 `world`、`player` 和 `scene` 分类中活动对象的 `SpriteRenderer` 组件。先按排序层的值排序，同层再按顺序值排序。绘制时应用位置、轴心、每单位像素数、旋转、缩放、翻转和着色。

世界坐标的 y 轴向上，写入图像时要沿垂直方向翻转。

这个预览只绘制上述内容，省略灯光、材质效果、世界区块以外的 Tilemap、线条和粒子。对于 1024 × 1024 格的世界，建议使用 `--scale 1` 或 `--scale 2`。画布以浮点数存储像素，地块循环由 Python 执行。
