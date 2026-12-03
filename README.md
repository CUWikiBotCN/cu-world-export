# CuWorldExport

简体中文 · [English](README.en.md)

在《Casualties Unknown》中按 **F9**，就能把当前整层地图保存为一个 `.cuwe.zip` 文件。在浏览器里打开它，可以查看地形、液体、生物和物品，包括屏幕外的区域。

## 安装插件

1. 关闭游戏。如果还没安装 BepInEx，请先安装 **BepInEx 5 的 Windows x64（Mono）版**。[BepInEx 安装指南](https://docs.bepinex.dev/articles/user_guide/installation/index.html)
2. 在最新版本的 **Assets** 下下载 `CuWorldExport-<版本号>.zip`。[下载插件安装包](https://github.com/CUWikiBotCN/cu-world-export/releases/latest)
3. 打开安装包，把里面的 `BepInEx` 文件夹复制到游戏安装目录，与已有的同名文件夹合并。安装后，主插件的路径应为 `BepInEx/plugins/CuWorldExport/CuWorldExport.dll`。

## 导出并查看地图

1. 启动游戏，开始或继续一局。进入要查看的层，等地图生成完毕，再按一次 **F9**。导出时游戏可能短暂停顿。
2. 等左上角出现 **Exported to**。打开游戏安装目录下的 `CUWorldExport` 文件夹，找到刚生成的 `.cuwe.zip`。每个文件记录一层。要记录另一层，进入那一层后再按 **F9**。
3. 打开网页查看器，把刚生成的 `.cuwe.zip` 直接拖进页面。浏览器在本地读取文件，无需解压。用方向键移动地图，用 **+** 和 **−** 缩放，按 **0** 查看整层。[打开 CU 地层地图](https://map.hao-ming.top/)

如果按 F9 后没有提示，先确认已经进入可游玩的层。打开 `BepInEx/LogOutput.log`，搜索 `CuWorldExport`。插件启动时会记录当前的导出键，导出失败时会记录原因。

## 联机地图

使用 Casualties Together 时，想看完整地图，请让**房主**导出。客户端生成的地形可能与房主不同。导出文件默认包含玩家名，分享前可按下节的说明开启匿名，然后重新导出。

安装包还包含可选的 `CuWorldExport.MapSync.dll`。如果你是客户端，想让更多地块与房主一致，可以在 `BepInEx/config/cu.worldexport.mapsync.cfg` 中将 `Enabled` 设为 `true`，然后重启游戏。同步在游戏中逐区进行，只更新地块。此功能默认关闭。

## 更改设置

安装后先启动一次游戏，让插件生成配置文件。退出游戏，编辑 `BepInEx/config/cu.worldexport.cfg`，再启动游戏。

| 想做什么 | 要改的设置 |
| --- | --- |
| 换一个导出键 | 修改 `Hotkey`，默认是 `F9`。 |
| 把地图存到其他位置 | 将 `OutputDir` 设为目标文件夹的完整路径。留空时保存在游戏目录下的 `CUWorldExport`。 |
| 隐去联机玩家名 | 在导出前将 `AnonymizePlayers` 设为 `true`。新文件会用 `Player 1` 等编号代替玩家名。 |

安装包根目录附有可离线阅读的[中英文使用说明](docs/CuWorldExport使用说明_README.txt)。如果你想分析地图数据，可以查看[导出格式](docs/format.md)、[Python 读取工具](python/README.md)和[技术参考](docs/technical-reference.md)。

插件代码采用 [MIT 许可证](LICENSE)。导出文件包含游戏素材，分享前请确认你有权分发这些内容。
