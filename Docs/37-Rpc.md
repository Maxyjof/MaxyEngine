# 三种 RPC 与代码生成

要让一个按钮触发共享动作，先由所属玩家发送请求，服务器验证规则并修改持久状态，再向需要播放效果的玩家发送临时事件。在项目的 Code 目录创建一个组件，并在联机模块的 Register 中调用 `types.Add<Signal>()`。

```csharp
using Maxy;
using Maxy.Networking;

public sealed partial class Signal : Component
{
    [Replicated] public int Activations { get; private set; }
    public int LastPulse { get; private set; }
    public int PrivateReward { get; private set; }

    [ServerRpc] private void Activate()
    {
        if (Activations < 5) Activations++;
    }

    [ObserversRpc] private void Pulse(int strength) => LastPulse = strength;
    [TargetRpc] private void Reward(int amount) => PrivateReward += amount;
}
```

服务端在 ServerStep 中为每个玩家创建一次 `var signal = server.Objects.Spawn<Signal>(player.Id);`。客户端等副本可见后，按该网络对象的 Guid 从 `client.Objects.Find<Signal>(id)` 取得本端实例。下面使用的发送方法由 Maxy.Generators 编译时生成，实例上的原始方法仍是接收回调。

| 所在端 | 调用 | 结果 |
| --- | --- | --- |
| 所有者客户端 | `signal.SendActivateRpc(client)` | 本地归属与副本检查通过并排入发送队列时返回 true。服务器仍会检查对象所有权和可见性。 |
| 服务器 | `signal.SendPulseRpc(server, 3)` | 向所有已观察此对象的在线玩家发送一次事件，返回入队人数。 |
| 服务器 | `signal.SendRewardRpc(server, player.Id, 10)` | 限指定的观察者接收。使用玩家 Guid，传入空值 Guid.Empty 时返回 0。 |

在 ServerStep 中根据已经验证的激活次数决定是否发放奖励。实际游戏中的货币和背包数量应由服务器维护，并通过 `[Replicated(OwnerOnly = true)]` 同步。客户端的 PrivateReward 只适合做临时画面提示。若所有者在本机已经播放效果，可用 `[ObserversRpc(ExcludeOwner = true)]` 避免重播。

## 发送规则

- 每个消息走可靠有序通道。事件只发给已建立副本且当前仍可见的目标。刚生成、尚未执行首次复制时，发送人数为 0。对象销毁、地图加载中、目标不在线或离开兴趣范围也会被排除。
- 事件没有历史回放。晚加入和重新进入可见范围时依靠复制字段恢复状态。事件可能早于下一次字段快照到达，播放所必需的数据请直接作为参数传递。
- 方法必须是非异步、非泛型、返回 void 的实例方法，参数仅支持与复制字段相同的定宽值。ID 可省略，生成器按方法名顺序自动分配并跳过显式编号。显式编号可用 1–65535，方法名和编号在组件内跨方向唯一。
- 方向、参数类型、编号与排除所有者选项均进入协议指纹。修改后重启同版本的所有参与端。生成器分别生成客户端和服务端分派，验收数据长度、布尔值及浮点有限性。冷却、资源、权限、输入范围仍由玩法代码验证。
- 发送返回值反映本地入队，不能证明对端已经执行。所有 API 在各自逻辑线程调用。高频连续数值优先使用状态复制或运动快照。

## 复测

```powershell
dotnet run -c Release --project tests/Maxy.Networking.GeneratorChecks
pwsh -File tests/Maxy.Networking.GeneratorChecks/Verify-Diagnostics.ps1
dotnet publish tests/Maxy.Networking.GeneratorChecks -r win-x64 -c Release -p:NativeCheck=true
& tests/Maxy.Networking.GeneratorChecks/bin/Release/net10.0/win-x64/publish/Maxy.Networking.GeneratorChecks.exe
```

首项测试包含一台本机 UDP 服务器和两个独立客户端，检查跨端拒绝、定向事件隔离、所有者排除、兴趣范围改变和延迟下投递。第二项刻意编译无效声明，断言生成器返回 MAXY101–105 诊断。最后两行使用微软 Native AOT 编译并复测，本机 Windows x64 的托管和原生版本均通过 25 项检查。
