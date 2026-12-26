# Maxy 联机模块与多人试玩

## 从双人试玩开始

在 Windows x64 使用 .NET 10 和 PowerShell 7，在仓库根目录运行 `pwsh -File Develop.ps1 -BuildOnly`。打开 `src/Maxy.Studio/bin/Release/net10.0/win-x64/Maxy.exe`，新建可编程项目或选择 Sandbox。

1. 点击顶栏「联机」。F5 仍用于单机。先选 2 人、直连、本机房间，点「启动试玩」或「保存并启动」。编辑器会启动一个独立服务器和两个 Player。
2. 点击各个窗口，用 WASD 或方向键移动。靠近金币按 E。两边应看到同一位玩家加一分。窗口顺序与服务器分配的编号可能不同。新项目还显示自己的互动次数，离金币较远按 E 也会增加次数。
3. 按 R 尝试重连。Esc 退出当前玩家。「停止试玩」结束整组进程。重开房间可重新生成金币。测试中继时勾选本机 UDP 中继。
4. 尝试单程 40 ms、丢包 5%。延迟按 60 Hz 取整，40 ms 约为两步，往返约 67 ms。丢包模拟针对移动与快照。HUD 的模拟延迟、累计流量与校正次数用于调试，不能据此推断公网质量。
5. 在检查器为目标对象添加「网络同步」，设置变换、刚体、动画、同步频率、所有者和可见范围。运行后通过网络分析器按组件名或对象 ID 查流量。
6. 有多个场景时，在「场景轮换」中填写项目根目录下不带扩展名的场景序列，如 `Main,Garden`，轮换间隔为 2–3600 秒。留空使用当前场景。网页调试复选框仅用于本次试玩，窗口端口依次为 8731、8732 等，每个玩家按 F8 查看各自的临时令牌。

未标注的场景对象用作静态布景，优先使用 Visitor 作为玩家模型。场地边界参与运动约束，布景没有自动生成碰撞。CubeRun、PhysicsPlayground 和自定义单机逻辑需要单独设计同步规则。

## 六阶段实现和边界

|阶段|可复现能力|后续工作|
|---|---|---|
|1 通信|LiteNetLib UDP，服务端与各客户端隔离 World，60 Hz 模拟，20 Hz 快照|跨平台和长时间弱网测试|
|2 对象|服务端生成与销毁，所有权转移、晚加入、可见性过滤、集合增量同步|空间索引、优先级和带宽预算|
|3 C#|增量生成复制代码、只给所有者的字段、请求、广播与指定接收者 RPC、协议指纹|更多数据类型、事件回放|
|4 Studio|1–16 个玩家进程、直连与中继、模拟延迟和丢包、场景轮换、按对象和消息分析流量|录制与回放|
|5 预测与物理|本地移动预测和权威校正，256 步历史，远端延后 4 步插值，Jolt 盒体校正与重演|任意刚体与场景碰撞同步、复杂交互的回滚|
|6 托管|专服、重连、可选托管匹配和 TLS、私网协商与中继回退|账号服务、真实 NAT 跨网验证、规模测试|

## 给项目添加网络逻辑

新项目从「窗口 → 包管理器 → 多人联机」添加联机示例脚本。生成的 `Code/NetworkArena.cs` 来自仓库 `Templates/NetworkArena.cs.template`。用 Rider 打开 Code/Game.csproj。GameModule 的 partial 定义实现 INetworkGame，每个进程各有自己的实例。

- 在 Register 用 `types.Add<InteractionCounter>()` 显式登记。服务端和客户端需要相同的类型与协议。Studio 的脚本编译器和 Rider 项目都使用 Maxy.Generators。修改协议后停止并重启整组进程。
- ServerStep 检查每个玩家已有的组件，用 `server.Objects.Spawn<InteractionCounter>(player.Id)` 创建归该玩家所有的对象。服务端可调用组件的 `Entity.Destroy()`，并通过 `server.Objects.VisibleTo` 控制观察者。对象离开可见范围时移除副本，再次进入时补全状态。
- ClientStep 收到互动输入时查找本机拥有的计数器，调用 `counter.SendInteractRpc(client)`。Status 返回显示在本机 HUD 的文本。

```csharp
using Maxy.Networking;

public sealed partial class InteractionCounter : Maxy.Component
{
    [Replicated(OwnerOnly = true)] public int Count { get; private set; }

    [ServerRpc(1)]
    private void Interact()
    {
        if (Count < int.MaxValue) Count++;
    }
}
```

`[Replicated]` 默认向观察者复制，OwnerOnly 控制字段分发。使用定宽基础值、支持的向量、四元数和 Guid。生成器输出读写、RPC 分派和协议标识，检查 MAXY101–105 诊断。网络对象以可靠有序方式发送变化后的状态，玩家移动使用独立的可替代快照。计数器示范的是输入请求，得分由服务器另行判断距离和金币归属。引擎检查 RPC 目标的归属和可见性，项目仍须验证玩法权限、参数、频率和资源消耗。

## 转移所有权和延迟补偿

服务端调用 `server.TransferOwnership(id, playerId)` 转交对象，使用 Guid.Empty 收回。只有活跃玩家可接收所有权。用 `Objects.OwnershipChanged` 监听对象、上任及现任所有者。所有权变动会重发状态，生成器清除旧端副本中的私有字段。已送达的数据不能撤回，机密凭据不应作为游戏状态传输。

服务端的 `History.Raycast(tick, shooterId, direction, range, radius, out target, out distance)` 在最近 15 步（250 ms）内查询 XZ 平面上玩家圆形碰撞范围。由服务器确定回溯步数、射程和半径，另行验证射击频率和掩体。切图时清空历史。该查询不会倒退当前物理世界。

## 运行边界

默认仅回环。Server 的 `--lan` 仅建议在可信内网使用。房间名不是凭据。断线后保留角色 300 个服务器步，约 5 秒。重连票据保存在进程内，成功后轮换，过期重新分配身份。关闭进程会丢失票据。请勿将这版直接暴露到公网。

托管 Server 可通过 `--project` 加载可信项目 DLL。微软 Native AOT 专服支持内置玩法，定制代码需要静态链接并在宿主注册，不能运行时加载项目 DLL。Studio 多人试玩使用托管工具。Player 命令行见仓库 src/Maxy.Player/README.md。

## 回归与读数

在构建完成后从仓库根目录执行。截图生成期间保持桌面可用。

```powershell
foreach ($suite in 'Checks','GeneratorChecks','MotionChecks','PhysicsChecks') {
    dotnet run -c Release --project "tests/Maxy.Networking.$suite"
}
pwsh -File tests/Verify-NetworkServer.ps1
pwsh -File tests/Verify-Relay.ps1
pwsh -File tests/Verify-Multiplayer.ps1 -OutputDirectory work/Network
```

最后一项依次运行直连、中继和 CLI 新建项目。第三组使用 Sandbox 布景，检查本机互动计数。每组输出设置、试玩窗口截图与双端 JSON。验收要求两个独立身份、双向流量、一枚金币只计一分且赢家一致。

本机 16 个回环客户端、300 加速步，服务端 Step 耗时 P95 一次测得托管 0.016 ms、Native AOT 0.035 ms。该数字只覆盖小型场地的服务端步进，不含显示、端到端延迟和公网负载。运动测试 1500 步、88 次校正后收敛。独立 Jolt 障碍测试在 X 约 -0.91 处阻挡，退回到 -2.91。以上均为单次实测，不能作为容量承诺。

## 参考与复用

- [UE 联机概览](https://dev.epicgames.com/documentation/en-us/unreal-engine/networking-overview-for-unreal-engine) 与 [多人编辑器试玩](https://dev.epicgames.com/documentation/unreal-engine/play-in-editor-multiplayer-options-in-unreal-engine) 支持对象复制、属性通知、RPC 和多世界调试的设计。
- [Mirror SyncVars](https://mirror-networking.gitbook.io/docs/manual/guides/synchronization/syncvars) 与 [许可](https://github.com/MirrorNetworking/Mirror/blob/master/LICENSE)。借鉴字段同步和回调，避免把 Unity 运行时引入 Maxy。
- [FishNet 预测](https://fish-networking.gitbook.io/docs/guides/features/prediction/creating-code/understanding-replicatestate/predicting-states-in-code) 与 [许可](https://github.com/FirstGearGames/FishNet/blob/main/LICENSE.md)。参考输入预测和校正。许可对同类软件有约束，当前未引入代码。
- [LiteNetLib](https://github.com/RevenantX/LiteNetLib) 负责 UDP 传输与投递方式。[LiteEntitySystem](https://github.com/RevenantX/LiteEntitySystem) 可作为纯 C# 上层对照，需评估其实体生命周期和 Maxy.World 是否重叠。
