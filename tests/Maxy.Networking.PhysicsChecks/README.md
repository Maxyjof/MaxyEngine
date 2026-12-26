# Jolt 联机与回滚检查

在仓库根目录运行下列命令。后两条用于在已安装 MSVC 原生工具链的 Windows x64 机器验证微软 Native AOT。

```powershell
dotnet run -c Release --project tests/Maxy.Networking.PhysicsChecks
dotnet publish tests/Maxy.Networking.PhysicsChecks -c Release -r win-x64 -p:NativeCheck=true
& tests/Maxy.Networking.PhysicsChecks/bin/Release/net10.0/win-x64/publish/Maxy.Networking.PhysicsChecks.exe
```

## 接入自定义玩法

1. 同一进程先创建一个 `PhysicsHost`，用 `CreateSimulation()` 创建各个世界。在同一模拟线程依次步进，先销毁各个世界，再销毁宿主。
2. 用一致的场景 GUID、半尺寸、位置和旋转在服务器与预测客户端分别调用 `AddBox`。地板用 `dynamicBody: false`。动态物体默认受重力影响。每个世界最多 1024 个盒体。第一步后拓扑固定，切换地图时重建。
3. 每秒 60 步。向 `Step` 传入当前帧世界空间的线速度、角速度增量。服务端按玩法规则验证意图，再生成本地输入。请勿直接执行客户端提交的任意速度。
4. 每个动态物体分配一个 `NetworkRigidbody`，将 `SceneId` 设为场景 GUID。参与同一次回滚的通道设置相同的 `SyncRate` 和 `AlwaysSample = true`，确保客户端能收到所有动态物体。服务端在 `Step` 后通过 `Read` 和 `Capture` 发布同一物理帧。使用物理世界的 `Tick`，避免地图载入或暂停后房间时钟偏移。
5. 客户端收齐同一物理帧后从组件的原始位置、旋转及两项速度创建 `RigidState`，调用 `Reconcile`。若通道发送模型原点（如 Sandbox 的底部枢轴），先加上旋转后的中心偏移，将其还原到物理盒中心。显示用的 `Transform` 可能处于插值中，不能作为校正输入。若缺少任意物体或帧号混杂，等待完整快照。
6. 旧帧自动丢弃，完整权威快照校正全部动力学物体，随后重演 256 步历史窗口内的未确认输入。历史失效或服务器领先时直接恢复到权威帧。详见 [Prediction.cs](Prediction.cs)。

## 覆盖与边界

回环测试先以两位客户端确认服务器障碍阻挡和退回。第二组使用模拟单程延迟的 UDP 客户端，预测端多施加一次推力和旋转，收到第 12 帧后暂存到第 30 帧再校正。检查重演 18 步后的两物体位姿、线速度及角速度，并检验地面接触、重复帧、缺失或损坏的数据、历史溢出及服务器时钟领先。

这个测试覆盖固定拓扑的动态盒体。Jolt 接触缓存会失效重算，未保存约束、关节、随机源或用户脚本状态，不能保证跨平台逐位一致。普通展示客户端仍可只使用网络组件插值，回滚由需要本地物理预测的玩法显式调用。
