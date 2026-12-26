# 联机系统设计与回环验证

## 目标体验

建议将联机功能作为引擎随附的可选模块。单机项目默认离线，开发者随时可选择主机或独立服务器。启用后由编辑器配置玩家预制体、生成位置和自动同步范围。新手用内置移动控制器，两名玩家即可在同一个场景里移动。自定义玩法仍需明确规则。

例如两人抢一枚金币。两端都能播放靠近提示，按键只发送拾取意图。服务器检查角色归属、距离、冷却和金币是否存在，只允许一人得分。分数和金币是否存在属于需要保存的状态，晚加入的玩家也能看到。音效属于一次事件，晚加入时无需补播。

## 实测与边界

仓库中的 tests/Maxy.Networking.Checks 是独立验证项目。仅引用 Maxy.Core 和 MIT 许可的 LiteNetLib 2.1.6，使用 IPv4 回环地址与系统分配的端口。单进程内一个服务端世界、两个客户端世界经真实 UDP 传输。无需启动 Vulkan 或编辑器。没有接入正式播放器、编辑器菜单和脚本生成器。

服务端为每条连接建立角色。客户端只传方向和拾取意图，服务端按连接查找角色并将输入限制在有效范围。模拟固定步长 1/60 秒，每三步下发位置 X 和分数。服务端推进 30 步后第二个客户端加入，再推进 30 步，两个角色分别移动 3 米和 −1.5 米。两个副本均核对实体标识、分数、位置与总数。两个角色在范围外同时请求拾取，随后向 X = 0.75 米的金币靠近 45 步。验证越界请求在当前步消费，走近后不会自动得分。两人抵达后在同一模拟步再次申请。服务器在移动后检查 0.5 米半径，优先选择距离更近的玩家，同距按实体 ID 决定。金币只计分一次，两端再次请求后分数保持不变。快照同步金币是否存在。

第二个客户端断开后核对服务器和剩余客户端的对象清理。新连接获得新角色，首次快照确认金币已消失。这里未实现旧身份恢复。

这里的 60 Hz 和 20 Hz 是逻辑步长和快照比例，测试进程按批次推进。验证版为便于逐帧断言使用可靠有序的完整快照，字段手写。连接识别字符串仅区分测试协议。没有验证公网安全、网络中继、匹配、断线重连、带宽、大规模并发或跨平台表现。

在仓库根目录执行：

```powershell
dotnet run -c Release --project tests/Maxy.Networking.Checks
dotnet publish tests/Maxy.Networking.Checks -c Release -r win-x64 -p:NativeCheck=true
& ./tests/Maxy.Networking.Checks/bin/Release/net10.0/win-x64/publish/Maxy.Networking.Checks.exe
```

普通 .NET 10 与微软 Native AOT win-x64 已通过，原生编译器与运行时包固定为 10.0.16。测试只证明此调用路径可原生编译，动态游戏模块的完整导出仍需单独处理。

## 推荐的引擎接口（设计草案）

- Maxy.Core 继续提供 World、Entity 和 Component。每个世界独立持有会话上下文，避免全局静态网络单例。在 Tick 前消费输入，Tick 后采集状态，网络回调不跨线程写入世界。World.Tick 的调用者负责固定步长。
- Maxy.Networking 负责连接与玩家归属、网络对象、快照、兴趣区域和时间同步。传输层通过小接口接入 LiteNetLib，后续可接平台或中继服务。场景 GUID 对应静态对象，运行时分配带世代号的短标识，避免对象回收后旧包写到新角色。
- 当前 IPlaySession.Step(Vector2) 只有一份输入，Sandbox 也只控制首个 Visitor。联机模式需要每玩家输入帧，携带序号和模拟步。项目中的单机玩法不会自动变成多人玩法。无组件时 Playback.Start 会直接返回模块会话，联机初始化应在这一分支之前明确选择运行模式。
- Maxy.Generators 生成标记字段的二进制读写、字段编号、变化比较与客户端回调。加入时校验协议版本和组件结构。检查器可编辑和允许联网必须分开。联网标记不应授予客户端任意写权限。
- Studio 从运行按钮选择单机、主机加客户端、专服加客户端。填写总玩家数，主机也算一名玩家。每个窗口标明世界角色、玩家编号和所属对象，控制台按世界筛选。初期按进程隔离项目静态状态，后续支持进程内多世界快速测试。

示意代码仅表示拟议开发体验，特性尚未实现。

```csharp
[Networked]
public sealed class PlayerStats : Behaviour
{
    [Replicated]
    public int Score { get; private set; }

    [Replicated(Audience = Audience.Owner)]
    public int Ammo { get; private set; }
}
```

| 数据 | 默认策略 |
| --- | --- |
| 网络预制体的生成、销毁与归属 | 服务器确认，按可靠有序事件通知，加入时发完整状态 |
| 玩家位置、旋转、速度 | 按频率发送最新快照，丢弃过期数据。远端插值，本地预测后按已确认输入重放 |
| 血量、分数、机关状态 | 按变更复制，客户端按回调更新界面，提供初始值和丢包恢复 |
| 背包、私有任务 | 仅发给允许查看的玩家，先过滤再序列化 |
| 开火、拾取、交互 | 客户端提交请求，服务器检查身份、输入范围、冷却和玩法条件 |
| 摄像机、UI、渲染 GI、粒子 | 本地表现。只在需要时传触发事件或环境参数 |

回环测试尚无画面。首个可玩验收应覆盖两人移动、同时拾取、晚加入、断开重连、服务器拒绝不合法输入。再加入模拟高延迟、抖动与丢包，对比插值、预测校正、每玩家带宽和服务端耗时。Jolt 刚体优先服务端模拟，客户端只同步必要的姿态，避免假定不同机器的物理计算完全一致。

## 参考与复用

- [UE 联机概览](https://dev.epicgames.com/documentation/en-us/unreal-engine/networking-overview-for-unreal-engine) 与 [多人编辑器试玩](https://dev.epicgames.com/documentation/unreal-engine/play-in-editor-multiplayer-options-in-unreal-engine) 支持对象复制、属性通知、RPC 和多世界调试的设计。
- [Mirror SyncVars](https://mirror-networking.gitbook.io/docs/manual/guides/synchronization/syncvars) 与 [许可](https://github.com/MirrorNetworking/Mirror/blob/master/LICENSE)。借鉴字段同步和回调，避免把 Unity 运行时引入 Maxy。
- [FishNet 预测](https://fish-networking.gitbook.io/docs/guides/features/prediction/creating-code/understanding-replicatestate/predicting-states-in-code) 与 [许可](https://github.com/FirstGearGames/FishNet/blob/main/LICENSE.md)。参考输入预测和校正。许可对同类软件有约束，当前未引入代码。
- [LiteNetLib](https://github.com/RevenantX/LiteNetLib) 负责 UDP 传输与投递方式。[LiteEntitySystem](https://github.com/RevenantX/LiteEntitySystem) 可作为纯 C# 上层对照，需评估其实体生命周期和 Maxy.World 是否重叠。
