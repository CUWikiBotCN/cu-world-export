CuWorldExport · 《Casualties Unknown》地图导出插件
English instructions follow the Chinese guide.

安装
先给游戏安装 BepInEx 5（x64，Mono 版），再把安装包里的 BepInEx 文件夹解压到游戏安装目录。
安装后，主插件的位置应为 BepInEx\plugins\CuWorldExport\CuWorldExport.dll。

导出当前层
1. 启动游戏，进入想查看的层，等地图生成完毕后按一次 F9。
2. 等左上角出现「Exported to」提示，然后打开游戏安装目录下的 CUWorldExport 文件夹。
3. 找到刚生成的 .cuwe.zip 文件。每个文件只保存当前层。想看另一层，就在那一层再按 F9。

在浏览器里看地图
打开「CU 地层地图」 https://map.hao-ming.top/
把刚导出的 .cuwe.zip 直接拖进网页，或用页面右上角的文件按钮选择它，无需解压。
渲染器在浏览器本地读取文件。打开地图后，按方向键平移，按 + 或 − 缩放，按 0 查看整层。

联机与设置
联机时，建议由房主导出完整地图。单人和房主只需主插件。
随附的 CuWorldExport.MapSync.dll 是 Together 客户端的可选地块同步插件，默认关闭。
要更改导出键或保存位置，退出游戏后编辑 BepInEx\config\cu.worldexport.cfg 中的
Hotkey 或 OutputDir，再启动游戏。分享联机地图前，如需隐去玩家名，可在导出前将 AnonymizePlayers 设为 true。

English — CuWorldExport for Casualties Unknown

Install the mod
1. Install BepInEx 5 (x64, Mono) for the game.
2. Copy the BepInEx folder from the mod ZIP into your game folder.
   You should now have BepInEx\plugins\CuWorldExport\CuWorldExport.dll.

Export a layer
1. Start the game and enter the layer you want to view.
2. Wait for the layer to finish loading. Press F9 once.
3. When “Exported to” appears, open the CUWorldExport folder in your game folder.
   The new .cuwe.zip file contains that layer. To export another layer, press F9 there.

View the map
Open https://map.hao-ming.top/ and drag the .cuwe.zip file onto the page.
Leave the file zipped. The viewer reads it on your device.
Use the arrow keys to move around the map. Press + or − to zoom, or 0 to see the whole layer.

Multiplayer and settings
Ask the host to export the map for a complete view. MapSync is optional for Together clients and is off by default.
To change the export key (Hotkey) or folder (OutputDir), close the game and edit BepInEx\config\cu.worldexport.cfg.
To hide player names, set AnonymizePlayers to true. Start the game again to use the new settings.
