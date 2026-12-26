# 匹配队列、房间凭据与加密通道

`Maxy.Matchmaking` 是可选的 .NET 10 托管库。可信游戏后端为已登录玩家排队。人数凑齐后，每组独立运行一个回环 GameServer。玩家收到一次性凭据后，客户端通过 .NET SslStream 连接。Studio 现有直连、普通中继和 NAT 路径不自动切换到此通道。

## 服务端接入

```csharp
using Maxy.Matchmaking;

await using var queue = new Matchmaker(certificate, playersPerRoom: 2, maxRooms: 16);
var a = queue.EnqueueAsync("duel", authenticatedPlayerA, cancellation);
var b = queue.EnqueueAsync("duel", authenticatedPlayerB, cancellation);
var tickets = await Task.WhenAll(a, b);
```

- `certificate` 为服务端持有私钥的 X509Certificate2。默认回环动态端口，可从 `queue.Port` 读取。跨机部署需显式指定 `listen`，正确配置证书、访问策略与防火墙。请勿把证书私钥打包进客户端。
- 可信后端应从已验证的用户身份获取玩家编号。接入方须通过已有的保密会话把各自的 MatchTicket、服务器地址和端口分发给对应玩家。不能将一组凭据整体发给任意一人，也不能把 Secret 写入日志、URL 或命令行。
- 每个池按先来先服务组队。优先分配最早等待且已凑齐人数的池。最多 512 名等待者。每个账号只能排队或占有一个位置。取消令牌可撤回尚未分配的请求。人数范围 1–16，房间数上限可配为 1–64。这些是配置边界，未做满载承诺。
- 默认票据有效期 30 秒，可调 1–120 秒。每份凭据用系统随机源独立生成 32 字节，仅首次兑换成功。全部玩家离线或凭据过期后回收房间。游戏运行时间不受已兑换票据的过期时间影响。
- 可传入 `gameFactory` 为每个房间创建一个独立 INetworkGame，执行 Register 与 ServerStep。各房间共享调度线程，玩法回调不能阻塞。使用自定义协议时客户端需注册相同的 NetworkTypes。

## 客户端接入

```csharp
using Maxy.Matchmaking;
using Maxy.Networking;

await using var route = await MatchConnection.ConnectAsync(host, port, myTicket,
    cancellation: cancellation);
using var game = new GameClient("127.0.0.1", route.Port, myTicket.Room);
// 在游戏主循环固定步进 game.Step(input)，连接结束时先释放 game，再释放 route。
```

每条通道只供一个 GameClient 使用。每端的 UDP 段均限本机回环，跨机数据通过已验证主机名与证书链的 TLS 1.2/1.3 流传输。客户端默认使用系统信任链和在线吊销检查。隔离环境可显式提供事先通过可信渠道分发的独立 CA 公钥证书 `privateRoot`，该模式禁用在线吊销检查和证书下载。

每条路由认证限时 8 秒，读取空闲超时 20 秒，单包最多 2048 字节，单客户端上行每秒最多 512 包。客户端与 GameServer 两侧的宿主机均需可信。TLS 经 TCP 传输，弱网存在队头阻塞。链路彻底断开后需要重新匹配。此版以票据认证连接，尚未把外部账号映射至游戏角色，不含公开登录与注册、跨节点状态持久化或分布式调度。

## 复现

```powershell
dotnet run -c Release --project tests/Maxy.Matchmaking.Checks
```

测试临时创建本机 CA 与服务器证书，未向系统安装信任根。覆盖重复账号拒绝、取消等待、不同池隔离、容量排队、不可信证书拒绝、禁止复用、两名玩家经实际 TLS 1.3 链路加入同一个 GameServer、远端观察位置变化、房间回收和过期拒绝。当前实测为同机回环。
