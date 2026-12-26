# 骨骼姿势同步

角色跑步、待机等可由本地动画播放的动作，优先同步 NetworkAnimator 的状态和时间。需要让远端玩家看见手掌抓取、程序驱动肢体或布娃娃的实际姿势时，再用 NetworkSkeleton 同步选定的骨骼。该通道属于联机模块。未注册、未生成实例时不会发包。

## 接入一套骨架

1. 在服务器和客户端为同一骨架预先建立相同顺序的 Maxy.Transform 数组。顺序、局部坐标约定或所选骨骼发生变化时，为新布局生成新 GUID，保存到项目中。不要在两端各自随机生成。
2. 在双方创建会话前调用 `types.Add<NetworkSkeleton>()`。若使用 INetworkGame，将这行放到 Register。
3. 场景对象在服务器生成时创建一次通道，保存引用。SceneId 用于找到角色，RigId 用于确认骨架布局。身份和骨架在首次采样后固定。

```csharp
var channel = server.Objects.Spawn<NetworkSkeleton>(ownerPlayerId);
channel.SceneId = characterId;
channel.SyncRate = 15;
```

4. 每次模拟步结束并完成动画、IK 或物理后，提交局部姿势。调用频率可高于 SyncRate。量化后的姿势没变时，Capture 返回 false 并跳过网络发送。

```csharp
channel.Capture(server.Tick, rigId, serverBones);
```

5. 客户端根据 SceneId 将副本绑定到本地角色。在客户端 Step 之后、绘制之前调用 ApplyTo。客户端 World 已驱动插值，无需再手动推进 NetworkSkeleton.Update。

```csharp
foreach (var entity in client.Objects.Entities)
{
    if (entity.GetComponent<NetworkSkeleton>() is { } pose &&
        pose.SceneId == characterId)
        pose.ApplyTo(rigId, clientBones);
}
```

ApplyTo 检查 GUID、数量和节点存活状态。只有全部检查通过才写入。它保留父子关系和缩放，角色世界位移由上层 NetworkTransform 处理。需要距离剔除时请启用 `server.EnableSceneVisibility()`，并设置通道的 VisibilityRange 与 VisibilityPosition，后者需随角色的世界坐标更新。销毁角色时调用 `channel.Entity.Destroy()`，晚加入和重新进入可见范围的客户端会重新获取完整姿势。

## 数据格式与开销

每条通道最多 96 根骨骼。局部偏移以毫米为单位，每轴使用有符号 16 位整数，可表示约 −32.768 至 32.767 米。旋转使用 32 位压缩四元数，其中 2 位记录绝对值最大分量的索引，剩余三个分量各占 10 位。相反符号的等价四元数不会重复发送。

骨架与角色 ID、当前步、基准步和数量共占 42 字节。全量姿势每骨 10 字节，增量每骨增加 1 字节索引。每名观察者使用独立基准，当增量不更省时发送全量。96 根骨骼的全量姿势为 1002 字节，仅 1 根变化时为 53 字节，未计入对象头及传输层开销。使用可靠有序通道，丢包时后续帧可能等待重传。建议按需选择骨骼和 1–20 Hz 频率，在网络分析器查看实际开销。

首帧直接显示，后续从当前可见姿势插值到新采样位置，旋转使用球面插值，最长平滑时间为 6 个模拟步。仅同步已绑定变换。蒙皮网格导入、骨骼自动映射、重定向、编辑器绑定和独立布娃娃求解仍需单独实现。

## 复测

```powershell
dotnet run -c Release --project tests/Maxy.Networking.BoneChecks
dotnet publish tests/Maxy.Networking.BoneChecks -c Release -r win-x64 -p:NativeCheck=true -m:1
& tests/Maxy.Networking.BoneChecks/bin/Release/net10.0/win-x64/publish/Maxy.Networking.BoneChecks.exe
```

本机 Windows x64 的 .NET 10 和微软 Native AOT 各通过 21 项检查。固定种子 12,288 个样本的最大局部旋转误差为 0.2061°，局部位置误差为 0.8417 毫米。该误差未计入长骨骼链累计误差。UDP 回环实测覆盖双客户端、父级旋转带动子节点、延迟加入、退出和重返可见范围、销毁。另测基准缺失、截断、畸形、重复包、越界位置、布局错误和插值收敛。
