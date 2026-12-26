# 客户端预测与刚体校正

## 角色或技能的即时反馈

适合需要本地立刻响应、最终结果由服务器批准的动作。例如点击冲刺时，自己立即移动，其他玩家等权威位置到达后再平滑显示。拾取结算、物品发放和消费扣款仍由服务器一次性执行。

`ClientPrediction<TInput, TState>` 是 Maxy 的本地组件，随联机模块提供。输入和状态使用不含托管引用的值类型。可直接挂到本机已经拥有的网络副本。下面的 `local` 是 [回归示例中的 Throttle](../tests/Maxy.Networking.PredictionChecks/Program.cs)，`pilot` 是本机 GameClient。

```csharp
// 本机取得对象所有权、收到初始副本后执行一次
var prediction = local.Entity.AddComponent<ClientPrediction<int, int>>();
prediction.Configure(local.Value, Throttle.Step,
    (sequence, input) => local.SendDriveRpc(pilot, sequence, input), local.Ack);

// 每个固定模拟步，在 GameClient.Step 收到新快照之后调用
prediction.Reconcile(local.At, local.Ack, local.Value);
bool accepted = prediction.TryPredict(1);
int displayed = prediction.State;
```

1. 项目组件用 `[Replicated]` 同步权威值和递增的状态版本 `At`。最后处理过的输入序号 `Ack` 可用 `[Replicated(OwnerOnly = true)]` 只传给拥有者。每个有动作的客户端都维护自己的序列。
2. `TryPredict` 尝试把命令加入发送队列，成功后立即提交本地预测值。禁用组件、发送失败或未确认输入占满环形缓存时返回 false，保持原状态和序号。默认容量 256，可设为 1 至 4096。接受发送不代表服务器已经批准。
3. 服务器检查对象归属、动作参数、频率和规则。例子中每个模拟步最多处理一条命令。拒绝越界动作也会确认其序号，阻止客户端无限重演被拒绝的动作。
4. `Reconcile` 收到更新版本后，从权威值重演所有未确认输入，接受版本更新但确认序号不变的修正。重复或过时的版本、确认序号倒退或超过已发送序号均会被拒绝。可查看 Pending、LastReplaySteps 和 Corrections。Corrections 按 TState 的默认相等规则计数。
5. Step 函数应是纯函数，避免音效、日志、发包、实体生成、世界修改等副作用。重演仅调用这个函数。发送回调同步排队，不要在其中再次调用预测器。断线重连、切图或所有权转移后，从当前权威状态和确认序号重新 Configure，清理服务端旧归属的命令队列。
6. 示例使用可靠有序 RPC。高频动作还可改用有冗余的输入批次，并由玩法层提供缺包与超时恢复。确认序号持续不前时停止预测，重新同步后恢复。序号使用 int，长期会话需提前协商重置。

## 多个刚体的同帧校正

`RigidSnapshotReceiver` 是 Jolt 模块里的可选辅助类，独立于网络传输。仅在希望预测碰撞时实例化。服务端和本机用相同场景 ID、碰撞体和固定步长构建各自的 RigidSimulation。每个模拟步先记录本地输入并推进预测。服务端将每个 NetworkRigidbody 的 AlwaysSample 设为 true，统一同步频率，用物理模拟 Tick 标记快照。每个参与者必须能收到同一组动态刚体，因而不能把一帧里的部分对象按距离剔除。

```csharp
// 每个预测世界初始化一次，列出所有动态刚体，排除静态地面
var receiver = new RigidSnapshotReceiver(simulation, [leftId, rightId]);

// 在同一模拟线程上，逐个提交有效的 NetworkRigidbody 副本
if (body.Tick >= 0)
{
    var result = receiver.Receive(body.Tick, new RigidState(body.SceneId, body.Position,
        body.Rotation, body.Velocity, body.AngularVelocity));
}

// 每个显示帧调用一次，再对所需物体逐个采样
receiver.AdvancePresentation(deltaSeconds);
var shown = receiver.Sample(leftId);
```

- Receiver 默认使用 8 个按 Tick 取模的帧槽。重复分片不重复计数，较新同槽帧可以覆盖未完成旧帧。缺失物体时返回 null，世界保持原状。较新的完整帧可以跳过缺片帧。过期帧返回 Stale。
- 完整校正调用 RigidSimulation.Reconcile，覆盖同一帧所有动态盒体的位置、旋转、线速度和角速度，重演本地已记录的输入。超出 256 步或服务器领先时重置到权威帧。不要同时从其他代码直接调用该世界的 Reconcile。
- 物理校正立即生效。Sample 提供独立显示姿态，默认用 80 ms 消除位置和角度差。位置差超过 2 m 或历史重置时立即跳转。设置 smoothingSeconds 为 0 可关闭视觉过渡。伤害判定和下一步物理必须读取 simulation.Read。
- 本轮专测固定拓扑的动态盒体与静态地面。更换碰撞体集合或地图时重建模拟与 Receiver。约束、关节、布料、求解器内部缓存和跨平台位级确定性均未验证。Studio 默认刚体观察副本仍走插值。本接口供项目自己选择预测世界，现有单机项目不会额外加载联机模块。

## 复测

```powershell
$p = 'tests/Maxy.Networking.PredictionChecks'
dotnet run --project $p -c Release
dotnet publish $p -r win-x64 -c Release -p:NativeCheck=true -m:1 -o "$p/bin/Release/Native"
& "$p/bin/Release/Native/Maxy.Networking.PredictionChecks.exe"
```

Windows x64 托管版和微软 Native AOT 各通过 16 条断言。一个服务器和两个 GameClient 使用真实回环 UDP，分别模拟 50 ms 与 20 ms 单向延迟。60 次输入包含 1 次越界冲量，服务器共收到 60 次请求，最后两端数值均为 59。刚体测试通过两条网络通道取回权威帧，再人工打乱分片顺序并模拟丢失和重复。第 15 步完整帧覆盖残缺的第 12 步，向第 30 步重演 15 步。两个盒体的位置、线速度和角速度误差均小于 0.001，旋转四元数点积绝对值大于 0.9999。测试同时覆盖平滑显示、地面接触和服务器领先时的重置。以上仅反映本机测试场景。
