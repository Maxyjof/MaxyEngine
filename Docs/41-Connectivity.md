# UDP 端点协商与自动中继回退

适用于自建可信网络。默认绑定 127.0.0.1，显式指定本机私有 IPv4 才可在局域网使用。当前提供 C# API，编辑器的直连或中继开关仍然允许手动选路。

## 建立会话

1. 在独立的协调服务创建 `Rendezvous`。每次邀请调用 `Issue()`，通过可信控制通道分别交付 Host 和 Client 计划。不要把邀请值写入日志。
2. 权威 `GameServer` 调用 `Offer(hostPlan)`。另行启动 `Maxy.Relay --port <服务端 UDP 端口>`，固定上游为同一权威服务端。跨机时需明确配置各端的局域网地址和 LAN 选项。
3. 构造客户端时传入备用中继的地址、端口和 Client 计划。无计划时保留普通直连行为。协调器、服务器和客户端分别在各自线程上定期 Step。下例将三者放在同一线程展示调用顺序，中继已在另一个进程启动。

```csharp
using Maxy.Networking;
using System.Numerics;

static void Play(GameServer server, int relayPort, CancellationToken stop)
{
    using var coordinator = new Rendezvous();
    var (hostPlan, clientPlan) = coordinator.Issue();
    server.Offer(hostPlan);
    using var client = new GameClient("127.0.0.1", relayPort, plan: clientPlan);
    while (!stop.IsCancellationRequested)
    {
        coordinator.Step();
        server.Step();
        client.Step(Vector2.Zero);
        Thread.Sleep(16); // 示例，实际项目使用固定 60 Hz 调度。
    }
}
```

## 选路与限制

- 协调器只交换实际收到的 UDP 源端点。邀请成对签发，绑定首次登记地址，15 秒过期，最多保留 64 对。服务端最多同时处理 16 份邀请。
- 双方使用游戏本身的 UDP 端口登记。服务端收到配对地址后发出短报文，客户端从相同端口向该地址发起 LiteNetLib 连接。对未配对或无响应的登记每 100 毫秒重试。
- 客户端等待服务端分配身份。超时前未取得身份就自动尝试启动时传入的中继。默认预算 1600 毫秒，可在 200 至 10000 毫秒之间设置。通过 `client.Path` 查看 Negotiating、Direct 或 Relay，另用 `client.Connected` 确认已收到首个有效快照。
- 首次建连后，普通 Reconnect 复用选定路径和票据。运行中网络切换、跨运营商 NAT、IPv6 和公网 TURN/ICE 尚未验证或实现。中继本身必须能连接权威服务端。仅允许回环或可信私网，不应开放公网端口。邀请用于配对，不能代替游戏身份认证或加密传输。

## 复现

在仓库根目录运行 `dotnet run -c Release --project tests/Maxy.Networking.ConnectivityChecks`。测试自动启动本机 Maxy.Relay，使用动态 UDP 端口，不联系外部服务器。两人同时直连，一人因主机未登记而回退，另一人因登记地址无法完成游戏握手而回退。检查两条路径的重连身份、四人位置同步与服务器收包。回环测试不包含真实路由器地址转换。
