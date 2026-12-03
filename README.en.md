# CuWorldExport

[简体中文](README.md) · English

Press **F9** in *Casualties Unknown* to save the current layer as a `.cuwe.zip` file. Open the file in your browser to see terrain, liquids, creatures, and items across the whole layer, including areas outside your screen.

## Install the plugin

1. Close the game. If you need BepInEx, install **BepInEx 5 for Windows x64 (Mono)**. [BepInEx installation guide](https://docs.bepinex.dev/articles/user_guide/installation/index.html)
2. Under **Assets** in the latest release, download `CuWorldExport-<version>.zip`. [Download the plugin](https://github.com/CUWikiBotCN/cu-world-export/releases/latest)
3. Open the ZIP. Copy its `BepInEx` folder into your game folder and merge it with the existing folder. The main plugin should now be at `BepInEx/plugins/CuWorldExport/CuWorldExport.dll`.

## Export and view a map

1. Start or continue a game. Enter the layer you want to view. When the layer is ready, press **F9** once. The game may pause briefly during the export.
2. Wait for **Exported to** in the upper left corner. Open the `CUWorldExport` folder in your game folder. The new `.cuwe.zip` file contains one layer. To save another layer, press **F9** when you reach it.
3. Open the map viewer and drag the new `.cuwe.zip` file onto the page. Leave the file zipped. The viewer reads it on your device. Use the arrow keys to move around, **+** and **−** to zoom, and **0** to see the whole layer. [Open the map viewer](https://map.hao-ming.top/)

If F9 gives no message, check that you can play in the current layer. Open `BepInEx/LogOutput.log` and search for `CuWorldExport`. The plugin logs the export key when it starts. If an export fails, the log gives the reason.

## Multiplayer maps

If you play with Casualties Together, ask the **host** to export the full map. Terrain on a client can differ from terrain on the host. Exports include player names by default. To hide them before you share a map, change the setting below and export the layer again.

The ZIP also includes an optional plugin, `CuWorldExport.MapSync.dll`. If you play as a client, it can update more of your blocks to match the host. Set `Enabled` to `true` in `BepInEx/config/cu.worldexport.mapsync.cfg`, then restart the game. It updates blocks one region at a time as you play. This option is off by default.

## Change the settings

Run the game once after installation to create the settings file. Close the game, edit `BepInEx/config/cu.worldexport.cfg`, then start the game again.

| To do this | Change this setting |
| --- | --- |
| Use another export key | Change `Hotkey`. The default is `F9`. |
| Save maps in another folder | Set `OutputDir` to the full path of the folder. Leave it empty to use `CUWorldExport` in the game folder. |
| Hide player names | Set `AnonymizePlayers` to `true` before you export. New files use names such as `Player 1`. |

The ZIP includes a [bilingual guide](docs/CuWorldExport使用说明_README.txt) that you can read offline. To work with the map data, see the [export format (Chinese)](docs/format.md), the [Python reader guide (Chinese)](python/README.md), and the [technical reference (Chinese)](docs/technical-reference.md).

The plugin code uses the [MIT license](LICENSE). Exported maps contain game assets. Share them only if you have the right to do so.
