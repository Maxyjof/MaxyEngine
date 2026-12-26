# 多人场景与地图轮换

## 启动双人地图轮换

在 Studio「联机」窗口填写场景轮换 `Main,Garden` 和轮换间隔（秒），两个文件都必须位于 Game.maxy 旁边。留空即可按当前场景启动。

Windows x64，PowerShell 7，构建 Release 后在仓库根运行以下命令。测试在独立目录复制 Sandbox，创建移除左右展台的 Garden.scene，使用一个专服和两个真实 Player 验证双方切换到 Garden，保存首帧和切换后的截图以及 JSON。源项目保持原样。

```powershell
dotnet run --project tests/Maxy.Networking.MapChecks -c Release
pwsh -File tests/Verify-Maps.ps1 -OutputDirectory work/Maps
```

自己的项目需要在每端的 Game.maxy 旁放置相同的 Main.scene 和 Garden.scene。用托管专服启动名单，每 1800 个有玩家且已就绪的模拟步切换一次，60 Hz 约 30 秒。下例在单独的三个终端分别运行，每个终端先设置项目目录。

```powershell
$project = 'D:\Games\MyGarden'
src/Maxy.Server/bin/Release/net10.0/Maxy.Server.exe --project $project --port 9050 --maps Main,Garden --map-ticks 1800
src/Maxy.Player/bin/Release/net10.0/win-x64/Maxy.Player.exe --project $project --join localhost --port 9050 --player-index 1
src/Maxy.Player/bin/Release/net10.0/win-x64/Maxy.Player.exe --project $project --join localhost --port 9050 --player-index 2
```

只写一张地图时加载该图并保持。省略 --maps 时仍进入项目的默认场景。地图名限 1–48 个字母、汉字、数字、短横线和下划线，省略 .scene。客户端只解析项目根目录下的普通场景文件，拒绝目录和链接。双方需要相同文件字节，包括格式和换行。摘要只用于检测资源版本差异。

## 同步规则

1. 服务端预载名单中的场景并执行模块校验。切换时调用 `GameServer.ChangeMap(name, digest)`，向所有连接可靠有序地发送逻辑名、内容摘要和递增版本。已在房间内的玩家进入加载等待，清空预测、插值、旧副本和服务端历史。角色身份、坐标、分数及项目自行保留的跨场景对象继续存在。金币重置，场景绑定的组件重新生成。
2. Player 通过 `GameClient.PendingMap` 获得请求，加载本地场景后调用 `ReadyMap(revision, localDigest)`。拒绝旧版本和摘要不一致，文件错误时提示并断开。修复资源后按 R 重试。
3. 服务端等待当前参与者确认。超过 900 个服务端步仍未确认的连接被断开。已准备好的客户端收到提交后切换显示，随后接受带新版本号的快照。旧移动包和旧快照会被丢弃。
4. 加入已在运行的房间或重连时，新连接单独加载当前图，其他玩家继续。加载中的连接不能移动、抢金币或执行服务器 RPC。自定义宿主应在 `server.MapReady` 时运行其模拟逻辑，并自行管理场景对象的释放与生成。

## 实测与边界

三客户端回环覆盖切图等待、摘要错误、晚加入、迟到的确认、连续两轮切图、重连身份恢复及加载超时。双 Player 测试在 Main 和 Garden 之间切换，通过两端的 `network.map`、`mapRevision`、`mapReady`、人数和连接状态验收。

当前采用单一活动场景，项目内预置文件，Player [异步加载并预取下一场景](45-AsyncMaps.md)，在首次绘制时重建几何。大场景可能出现短暂停顿。可通过 Studio 或托管专服命令行配置场景列表。Native AOT 自定义宿主可以直接使用切图协议，动态项目加载仍限托管版。后续可增加分区叠加场景和资源分发。
