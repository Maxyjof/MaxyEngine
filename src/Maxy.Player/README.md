# Maxy.Player

Windows x64 游戏宿主引用 Maxy.Runtime 与 Avalonia.Desktop。联机版额外引用 Maxy.Networking.Runtime、Maxy.Networking 与 LiteNetLib。单机模式不会启动网络传输。游戏规则、网格和 HUD 由工程模块提供。需要支持 Vulkan 1.3 动态渲染和 D32 深度采样的显卡。只运行自己编写或可信来源的工程，项目模块会执行本机代码。

运行导出目录内的可执行程序，加载同目录 Game.maxy。也可指定 `--project "D:\Projects\Demo\Game.maxy"`，传路径时保留项目相关模块与资源。WASD 或方向键移动，空格暂停或继续，R 重开，F11 全屏，Esc 退出。失焦自动暂停。启动失败可查看可执行文件旁的 Maxy.Player-error.log。

## 可选模块

开发宿主默认编入联机和网页调试支持。导出时按照项目包配置选择宿主。手动构建时 `MaxyNetwork` 和 `MaxyWeb` 两个 MSBuild 属性分别接受 true 或 false。不同组合使用独立的输出目录，避免混入上次构建的文件。

```powershell
dotnet build src/Maxy.Player -c Release --artifacts-path work/core -p:MaxyNetwork=false -p:MaxyWeb=false
```

关闭联机后，编译排除客户端、连接参数解析和联网依赖。关闭网页调试后，编译排除 HTTP 服务、检查器及嵌入网页。未包含功能的宿主收到对应参数会在打开工程前退出并写明原因。包含网页调试时，仍需显式传入 `--debug-web` 并按 F8 查看临时令牌，详见[网页调试](../../Docs/35-WebDebug.md)。

## 本地联机试玩

打开 Studio 的多人试玩入口，或先启动 Maxy.Server，再在两个终端各运行一个客户端。两个客户端使用同一个已构建的 Sandbox 或 Sandbox 模板项目。以下命令从仓库根目录执行。

```powershell
$studio = 'src/Maxy.Studio/bin/Release/net10.0/win-x64'
& "$studio/Tools/Server/Maxy.Server.exe" --project "$studio/Projects/Sandbox" --port 9050 --room Maxy --players 2
# 另开终端，设置同样的 $studio，第二个客户端将 --player-index 改为 2
& "$studio/Tools/Player/Maxy.Player.exe" --project "$studio/Projects/Sandbox" --join 127.0.0.1 --port 9050 --room Maxy --players 2 --player-index 1 --latency 40 --loss 5
```

- `--join` 接收 IPv4 或 localhost，房间名称限 1–24 个字母、汉字、数字、下划线和短横线。`--players` 与 `--player-index` 用于窗口平铺，真实身份及头像编号由服务器分配。窗口编号不一定和玩家编号相同。
- `--latency` 模拟 0–500 ms 单程延迟，按 60 Hz 逻辑帧取整。`--loss` 在移动和快照上模拟 0–30% 丢包。HUD 显示本机编号、分数、人数、延迟、累计发送与接收量和预测校正次数。客户端独立渲染，失焦时清除方向键状态并继续联网。
- WASD 或方向键移动。接近金币后按 E 申请拾取，由服务器决定得分。按 R 使用当前连接票据尝试重连，按 Esc 退出。房间仅含一枚金币，开始下一局需重开房间。未配置服务器的任意场景脚本不会自动形成联机玩法。
- 服务器与玩家必须使用相同项目及同步协议。场景中第一个 Visitor 用作玩家模型模板，缺失时生成默认模型。原访客及其子对象隐藏。其余对象可通过[网络同步组件](../../Docs/36-NetworkComponents.md)接收姿态、刚体和动画状态。未配置同步的布景保持静态。本地联机不会改写场景文件。
- `--ready` 指定尚不存在的文件，首次收到包含本机玩家的快照且渲染成功时写入玩家 GUID。`--parent-pid` 指定宿主进程，宿主退出时关闭客户端。

## 自动验证

构建四种单文件宿主后，在仓库根目录执行 `pwsh -File tests/Verify-PlayerFeatures.ps1`。发布版可附加 `-Destination <包含 Players 的目录>`。该检查使用 .NET SDK 读取每个可执行文件的捆绑程序集清单、Player 类型与嵌入资源，验证关闭联机时排除三个网络程序集，关闭网页时排除调试实现及 HTML。

附加 `--verify` 在正常的窗口启动流程中自动输入前进和后退，预热 10 帧、测量 90 帧后退出。在所选 Game.maxy 旁写入并覆盖 game.png 与 performance.json。截图取窗口内容，性能报告记录设备、渲染尺寸、步数和两类墙钟耗时。

- `meshVulkanAndReadback` 包含网格准备、Vulkan 绘制和读回到 Avalonia 位图，统计均值和 P95，不含物理、HUD 及桌面合成。
- `timerInterval` 为两次 UI 刷新请求之间的实际时间，受 16 ms 定时目标影响。模拟以 60 Hz 固定步进，每次刷新最多追赶 100 ms。

联机附加 `--verify --expect-players 2 --verify-dir <目录>`，两端均需启动。达到预期人数后模拟移动与拾取，将开始、结束截图和报告写入 `network-1-start.png`、`network-1.png`、`network-1.json` 等，数字对应窗口编号。未指定验证目录时写在项目目录。JSON 的 network 字段包含本机标识、服务器步数、玩家列表、金币和统计数据。比较两个客户端时应按玩家 GUID 核对，采样时刻可能不同。

两个时间都不能当作纯 GPU 耗时或显示器实测帧率。跨版本对比要使用相同工程、驱动、渲染尺寸与供电模式，避免其他显卡负载。
