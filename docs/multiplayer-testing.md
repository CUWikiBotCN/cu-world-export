# 在一台 Windows 机器上测试联机导出

创建日期：2026-11-30。

本文写给在 Windows 侧跑实机测试的代理和维护者：怎样在同一台机器上开一个 Casualties Together 主机和若干客户端，怎样分别控制它们，以及已知的坑。`<GAME>` 是游戏目录，`<WORK>` 是测试用的工作目录，由维护者指定。

适用版本：Casualties Together 5.5.5 至 5.5.8，CUCoreLib 1.1 和 1.2，BepInEx 5，HotRepl。

## 原理

- 同一个游戏目录可以同时启动多个进程，不需要复制游戏。
- Together 默认用 LiteNetLib 直连，主机监听 UDP 7790，客户端默认连 `127.0.0.1:7790`。一台机器上只能开一个主机。
- HotRepl 插件从进程的环境变量 `HOTREPL_PORT` 读端口，所以每个进程要用不同的端口启动；还要给每个进程设置各自的 `HOTREPL_ARTIFACT_DIR`。约定主机用 18590，第 k 个客户端用 18590 + k。
- HotRepl 客户端用 `--url ws://127.0.0.1:<port>`（或环境变量 `HOTREPL_URL`）选择连接哪个实例。

## 启动

Together 有一组公开的启动参数（见它的 `FOR-NERDS.txt`），比通过反射调用它的内部方法更不容易因版本变化失效：

| 参数 | 作用 |
|---|---|
| `--mp-starthost` | 进入主菜单后以主机身份开启网络 |
| `--mp-startclient` | 进入主菜单后以客户端身份连接 |
| `--mp-ip-port 127.0.0.1:7790` | 地址和端口 |
| `--mp-setname <名字>` | 玩家名 |
| `--mp-nosteam` | 不接入 Steam，只能直连 |
| `--mp-disable` | 本次启动强制停用 Together |

用这些参数开启网络时，Together 会把 `Application.runInBackground` 设为 true，窗口最小化后游戏不会暂停。

Unity 参数：`-screen-fullscreen 0 -screen-width 960 -screen-height 540` 让窗口小一些，方便同时看几个；客户端加 `-logFile <路径>`，避免和主机写同一个 `Player.log`。

示例（主机，然后客户端 1）：

```bat
set HOTREPL_PORT=18590
set HOTREPL_ARTIFACT_DIR=<WORK>\hotrepl\host
start "" "<GAME>\CasualtiesUnknown.exe" -screen-fullscreen 0 -screen-width 960 -screen-height 540 --mp-ip-port 127.0.0.1:7790 --mp-setname Host --mp-starthost

set HOTREPL_PORT=18591
set HOTREPL_ARTIFACT_DIR=<WORK>\hotrepl\client1
start "" "<GAME>\CasualtiesUnknown.exe" -screen-fullscreen 0 -screen-width 640 -screen-height 360 -logFile "%USERPROFILE%\AppData\LocalLow\Orsoniks\CasualtiesUnknown\Player-client1.log" --mp-ip-port 127.0.0.1:7790 --mp-setname Client1 --mp-startclient
```

顺序：先启动主机并开始一局，主机进入世界后再启动客户端（中途加入）。

## 开局和选角

完整版游戏开局前有选角等待（`Together.CharacterSelectWait`）。没有公开接口，下面的反射调用在 5.5.4 至 5.5.8 上可用（5.5.8 只对照了源码），换版本后要先核对：

- 主机开新局并标记就绪：`CharacterSelectWait.HostBeginNewRun(false)`，然后 `CharacterSelectWait.SetLocalReady(true)`。
- 客户端加入后标记就绪：`CharacterSelectWait.SetLocalReady(true)`。
- 状态：`CharacterSelectWait.Waiting`、`Together.Net.IsRunning`、`IsClient`、`IsHost`、`Together.ScavPlayer.ClientIdToPlayerDict.Count`。

这些类型在程序集 `CasualtiesMP` 里，方法是静态的，有的是非公开的。

## Together 的停用开关

- 玩家在 Together 菜单里点“停用”后，PlayerPrefs 里的 `CasualtiesMP_FORCE_DISABLE_MP_MOD` 变为 1，之后每次启动 Together 都会在打补丁前销毁自己。没有能撤销它的启动参数。
- 恢复：请用户点主菜单上红色的联机按钮；或者经用户同意，用 HotRepl 执行 `UnityEngine.PlayerPrefs.SetInt("CasualtiesMP_FORCE_DISABLE_MP_MOD", 0); UnityEngine.PlayerPrefs.Save();`，再重启游戏。
- 判断：`BepInEx.Bootstrap.Chainloader.PluginInfos["CasualtiesMP"].Instance != null` 为 true 表示启用。

## 共享的状态和已知的坑

- 所有实例共用同一份 PlayerPrefs、存档目录（`LocalLow\Orsoniks\CasualtiesUnknown`）和 BepInEx 配置。一个实例改了设置，另一个下次启动也会读到。测试前备份存档。
- BepInEx 的 `LogOutput.log` 在游戏目录里，所有实例共用一个文件。按实例区分日志时看各自的 Unity 日志（主机 `Player.log`，客户端 `-logFile` 指定的文件）。
- 首次以主机身份开启网络时，Windows 防火墙可能弹窗。请用户处理；只在本机测试时，回环连接一般不受防火墙限制。
- Together 在游戏目录里缺少 `steam_appid.txt` 时会自己写一个。
- 几个实例共用一颗 CPU，帧率比单开低，只能比较相对变化。
- CuWorldExport 的输出目录和精灵缓存也是共用的。不要让两个实例同时导出；一个导出完成后再让下一个开始。
- 导出时主线程会停几秒。Together 的 LiteNetLib 在自己的线程上处理心跳，超时 10 秒，连接不应断开，但客户端画面会停住。

## 第十三轮的经验（2026-11-30）

- 主机上的 noclip 是作弊命令，要先由主机执行 `rule sv_cheats 1`（需要用户同意）。
- 客户端上 `noclip` 命令是开关，连续执行会把它关掉；直接赋值 `ConsoleScript.instance.noClip = true` 更可靠。客户端设置 `noClipPos` 后角色是逐渐移过去的，不是瞬间传送，读坐标前要等几秒。
- 用户在主菜单点红色联机按钮重新启用 Together 后，游戏会自动退出，需要重新启动。
- 两个实例同时运行时，主机第一次导出用了约 33 秒（缓存是空的），第二次约 18 秒；单开时约 8 秒。导出期间客户端只是帧率下降，没有断线。
- 导出期间 CuProf 会在 `<GAME>\BepInEx\CuProf\` 自动生成 `*_spike` 转储，这是导出卡顿引起的，不是故障。
- 导出完成后单独轮询 `CuWorldExport.WorldExporter.Busy.ToString()`，直到它变为 `False`，再读 `LastResult`。
- Together 的界面贴图（`healicon.png`、`inventory.png` 等）是运行时创建的，在 `sprites.json` 里标为 `texture_runtime`，这是正常的。

## 第十四轮的经验（2026-11-30）

- 客户端的 noclip 保持不住：直接赋值和 `noclip` 命令都会在约 2 秒内被关掉，主机开了 `sv_cheats` 也一样。可以试 `rule AllowClientCheatCommands 1`（未验证），或者直接设置 `PlayerCamera.main.body.transform.position` 传送到安全的地面点。
- 客户端开 noclip 时如果没有设 `noClipPos`，角色会朝默认目标 `(0, 0)` 漂移。
- HotRepl 连续执行多次 eval 后可能报 `CS0584 Internal compiler error`，用 `npx @hotrepl/cli reset --url ws://127.0.0.1:<port>` 重置求值器即可，不用重启游戏。
- 换层生成期间主机主线程繁忙，eval 会超时；生成结束后用 `status` 确认，不要只看 `wait` 的结果。
- 地震会改变方块。地震之前核对过的同步块会过期，`sync.json` 的 `checked_seconds_ago` 能看出来。
- 客户端和主机的差异：客户端在一层生成时已经在线，两边的洞穴地形一致，只有结构位置不同（第 1 层全图 7% 的方块不同）；客户端在这一层生成之后才加入，整片地形都不同（第 0 层 38%）。

## Together 5.5.6 的变化（2026-12-01，静态分析）

- 游戏进程启动时会把自己设为高优先级（以管理员身份运行时是实时优先级）。多开时其他程序会更卡，控制脚本的超时可能需要放宽。
- 新的视野剔除默认开启，配置在 Together 的 BepInEx 配置文件 `[CpuAdv]` 节。5.5.6 中 `Enabled = false` 可以关掉它，用来做对照；5.5.7 删除了这个开关。开启时 chunk sleep 只让每个玩家视野外 8 格（敌人和陷阱 60 格）内的物体保持开启，比 5.5.5 的 3×3 区块小得多，所以 `chunk_sleep_objects` 会明显变多。
- 客户端会冻结视野外的远端玩家（姿势、物理和组件），客户端导出里这些玩家 `body_frozen` 为 true。第十五轮里被冻结玩家的位置仍然跟着主机更新。
- 5.5.5 会跳过视野外的 `IKHandle.Update`，导致 0.3.0 的主机导出里强制计算的腿全部缩成一个点；0.3.1 不再调用这个方法。
- Together 升级包自带的 `patchers\CT_AutoUpdateApplier.dll` 是自动更新程序，测试环境不安装。

## Together 5.5.7 和 5.5.8 的变化（2026-12-10，静态分析）

- 导出器和 MapSync 读取的字段、方法和消息都还在，导出不会因版本报错。选角等待的类型移到了 `Fullgame/`，`Waiting` 等成员不变。
- Together 强制依赖 CUCoreLib 1.2 或更高版本。导出器用到的 CUCoreLib 查询接口与 1.1 相同，CUCoreLib 收块函数的前缀也没有变化。
- Chunk sleep 只登记物品和建筑，不再关闭对象。视野剔除（`Together.CullWorld`）负责关闭所有远处对象，所以导出里 `chunk_sleep_objects` 为 0，远处对象都带 `inactive_by: casualties_together:cull_world`。`[CpuAdv]` 没有总开关了，要做对照可以调大 `PropWakeDistance` 和 `EnemyWakeDistance`。视野剔除在第 11 层不运行。
- 房主在 2 秒内不会把同一个同步块重发给同一个客户端。MapSync 0.1.0 的第二遍请求可能落在这 2 秒内，探针区块没有回应时，它会在 10 秒后换一个探针重试。日志里偶尔出现的探针未回应不一定是故障，只有连续 5 次才会停下。MapSync 0.1.1 避开了这段时间，见下一节。
- 新增无头服务器。无头服务器上 `role` 为 `dedicated_server`；房主用来游玩的窗口通过本机管道连接服务器，导出时按客户端处理。
- 房主转移已经启用。转移之后的 `role` 和 `sync.json` 还没有实测。

## 客户端地图同步助手（CuWorldExport.MapSync）

- 默认关闭。测试时在游戏启动前写好 `<GAME>\BepInEx\config\cu.worldexport.mapsync.cfg`，`[MapSync]` 下 `Enabled = true`；它只在启动时读取。两个实例共用这个配置，主机上它什么都不做。
- 它在客户端上按区域（8×8 个同步块）向主机请求核对，每个区域发两遍，每遍带一个故意写错的校验值作为探针。日志里有 `Map sync is on`；停下时有一条 `Map sync stopped` 警告。
- 客户端导出的 `sync.json` 里 `tiles.map_sync` 记录状态、请求数、收到的块数和每块的确认时间；`checked_seconds_ago` 已合并它的确认。
- 主机日志里不应出现 `SUS: ChunksHash` 警告。
- 0.1.1 起，探针只选 2.5 秒内没有收到过的区块，第二遍要等这个区域 2.5 秒没有收到区块后才发（最多等 15 秒）。这样能避开 Together 5.5.7 起的重发冷却，第一遍丢失的修正也能在第二遍补回。第一遍收到过区块的区域因此最多多等约 1.5 秒。实测时对比第十九轮：确认数和用时应相近，确认的块应与主机一致。
- CUCoreLib 也给 Together 的收块函数挂了前缀：它自己读消息、写入方块并调用 `UpdateChunkClosest`，然后跳过原函数。助手的前缀因此必须最先运行（第十七、十八轮就是因为晚于它而认不出收到的块）。可以用 `MapSyncState.ReceiverCalls`（收块函数调用数）和 `ChunksReceived`（记下的块数）判断：前者增长而后者不变，就是这个问题。
- 第十九轮（客户端在地层生成后加入，原地不动）：第 3 分钟确认 1010/1024 块，第 10 分钟 1016 块，确认的块和主机逐块一致；大量收块的第一分钟帧率有一次掉到 67。

## 联机导出要检查什么

- `world.json` 的 `multiplayer`：`role`、玩家数量和编号、每个玩家的 `object` 能在 `objects.jsonl` 里找到。
- 远端玩家的根对象 `category` 为 `player`，带 `player` 字段。
- 被 Together 关闭的对象数量大于 0：5.5.6 及更早版本看 `chunk_sleep_objects`，标记为 `casualties_together:chunk_sleep`；5.5.7 起看 `inactive_by_counts` 里的 `casualties_together:cull_world`。这些对象的 `active_self` 为 false。`inactive_by_counts` 的各项数量和 `objects.jsonl` 里各个 `inactive_by` 值的数量一致。
- 名为 `wallholes` 的对象要么开启，要么带 `inactive_by`。
- 带 `ik_forced` 的 LineRenderer 不应所有点都在同一个位置。生物的腿（带 `IKHandle` 的 LineRenderer）不带 `ik_forced` 时，也不应所有点都在同一个位置；第十五轮 0.3.1-dev 的主机导出里有 420 条这样的腿，都属于被 chunk sleep 关掉的生物，之后的版本会把它们也算进去。
- `AnonymizePlayers` 开启时，`objects.jsonl`、`world.json`、`skipped.json` 里搜不到玩家名。
- 客户端导出：客户端只同步玩家附近的地形和液体，远处是它自己本地生成的结果，而且差别很大（见上一节）。`sync.json` 标出已核对的同步块。交换目录的 `tools\compare_sync.py <客户端导出> <主机导出>` 可以逐块对比两份导出的方块。
