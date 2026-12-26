# 独立匹配服务与游戏客户端

在游戏中接入一个已有的登录服务时，可使用 Maxy.Online 校验访问令牌、安排组队并启动房间。默认只监听本机。独立服务使用 ASP.NET Core 和 JwtBearer，客户端只需要可选的 Maxy.Matchmaking 库及其依赖。创建普通单机项目或使用 Studio 同机试玩均无需运行此服务。

## 先验证完整链路

在仓库根目录执行以下命令。需要 .NET 10 SDK 及 ASP.NET Core 10 运行时。

```powershell
dotnet run --project tests/Maxy.Online.Checks -c Release
dotnet run --project tests/Maxy.Matchmaking.Checks -c Release
```

第一项测试在临时目录创建 TLS 证书和独立的测试登录签发者，启动真实 Maxy.Online 子进程，使用动态回环端口。测试结束后移除临时证书，不向操作系统安装信任根。本机通过 8 项检查，含过期令牌、错误受众、缺少游戏权限、取消排队后重新加入、同一账号重复入房、两名客户端经 TLS 1.3 进入同一房间并观察彼此的位置变化。第二项为原有队列与隧道的 10 项回归，覆盖一次性票据和房间回收。

## 配置独立进程

同一服务需要两个 TCP 端口。HTTPS 接收排队请求，另一端口承载 SslStream 游戏流量。两端使用同一张 TLS 服务证书，域名或 IP 必须匹配。签发访问令牌的身份提供方仅向房间服务交付独立的 RSA 签名公钥证书，保留签名私钥。证书路径和身份标识由部署环境配置。以下命令里的文件和身份提供方需要换成实值。

```powershell
dotnet publish src/Maxy.Online -c Release
$env:MAXY_ONLINE_TLS_PFX = 'D:\GameService\server.pfx'
$env:MAXY_ONLINE_JWT_CERT = 'D:\GameService\issuer.cer'
$env:MAXY_ONLINE_ISSUER = 'https://login.example.invalid'
$env:MAXY_ONLINE_AUDIENCE = 'duel'
dotnet src/Maxy.Online/bin/Release/net10.0/publish/Maxy.Online.dll
```

PFX 口令通过服务器的密钥管理设施注入进程环境变量 `MAXY_ONLINE_TLS_PASSWORD`。禁止将 PFX、口令、登录令牌或房间凭据放进源代码、游戏包、日志或命令行。默认绑定 `127.0.0.1`，运行时用 `READY https=9443 game=9444` 报告实际端口。跨机测试需要显式指定网卡和可信访问策略。客户端与服务端使用的游戏端口号必须一致。

| 环境变量后缀（统一加 MAXY_ONLINE_） | 默认值 | 含义 |
|---|---|---|
| IP | 127.0.0.1 | 绑定地址 |
| PORT | 9443 | HTTPS 匹配端口，0 为自动分配 |
| GAME_PORT | 9444 | 游戏 TLS 端口，0 为自动分配 |
| PLAYERS | 2 | 每房 1–16 人 |
| ROOMS | 16 | 同时存在 1–64 个房间 |

## 玩家如何加入

登录服务签发短期、RS256 签名的 JWT 访问令牌，`iss` 和 `aud` 分别对应上述配置，包含有效的 `exp`、唯一且稳定的 `sub`，以及含 `maxy.play` 的空格分隔 `scope`。主体不可为空，最长 128 字符。服务器只从认证结果读取主体，不接收客户端指定玩家编号。

```csharp
using Maxy.Matchmaking;
using System.Numerics;

await using var session = await OnlineSession.FindAsync(
    new Uri("https://game.example.invalid:9443"), "duel", accessToken,
    cancellation: cancellation);
using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1d / 60));
while (await timer.WaitForNextTickAsync(cancellation) && !session.Completion.IsCompleted)
    session.Client.Step(Vector2.Zero);
```

实际游戏在固定模拟步中将 Vector2.Zero 替换为玩家输入。FindAsync 返回后仍需步进，`Client.Connected` 表示已收到游戏快照。窗口关闭时释放 session。匹配进行时可以通过取消令牌撤回请求。默认使用系统 TLS 信任链，开发环境可以显式传入经过可信渠道分发的测试 CA 公钥证书 `privateRoot`。不要跳过主机名校验。

HTTPS 接口 `POST /v1/matches/{pool}` 只接受空请求体，使用 Authorization Bearer 登录令牌。匹配池名限 1–32 个 ASCII 字母、数字、下划线和短横线，区分大小写。满足人数后返回当前账号的单次入场凭据及游戏端口，SDK 通过原主机兑换凭据，禁止自动跟随 HTTP 重定向。最长排队 60 秒，同时受登录令牌有效期约束。失败时 SDK 抛出 HttpRequestException，可读取 StatusCode 区分 401 身份无效、403 缺少权限、408 匹配超时、409 账号已占用或队列已满、429 请求过多。

## 适用边界

- 仅验证本机回环，未开放公网端口或完成跨机容量测试。服务默认运行内置场地玩法，客户端注册类型必须与游戏服务器一致。自定义游戏宿主可参考 [Matchmaker](40-Matchmaking.md) 的 gameFactory。
- 身份验证只负责入场。现有队列按账号排重，尚未将外部账号绑定到游戏存档或角色。服务未提供注册、登录、支付、令牌刷新、在线吊销、签名证书热轮换、跨节点持久化或掉线后重新兑换同一张票据。
- 目前每进程最多 512 名排队玩家，HTTPS 全局每秒限 128 次请求，尚未按用户和来源进行生产级限流。房间 TLS 经 TCP 隧道转发，同机两侧均有回环 UDP 段，假设两端宿主机可信。普通直连和 Studio 本机试玩不会自动改走这条通道。
