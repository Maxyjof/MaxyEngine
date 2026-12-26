# 联机列表、字典与集合

用于服务器管理的小型背包、房间准备名单和任务计数。每份集合都是独立的网络组件，先在两端注册类型，然后由服务器创建。各端在各自 World 中读取，客户端收到首帧后只能读。

```csharp
// INetworkGame.Register
types.Add<SyncList<string>>()
     .Add<SyncDictionary<string,int>>()
     .Add<SyncSet<Guid>>();

// 服务器创建一次。记录 Entity.Id，后续按这个 ID 查找。
var bag = server.Objects.Spawn<SyncDictionary<string,int>>(player.Id);
bag["药水"] = 5;
bag["药水"]--;
bag.Remove("药水");

// 客户端发现副本时，先读取已有内容，再订阅后续变化。
var replica = client.Objects.Find<SyncDictionary<string,int>>(id);
if (replica != null)
{
    foreach (var item in replica) Console.WriteLine(item);
    replica.Changed += edit => Console.WriteLine($"{edit.Operation} {edit.Key}");
}
```

所有权决定归属。默认所有观察者均可查看。私人背包需在服务端通过 `server.Objects.VisibleTo` 限制观察者，和其他可见性规则一起判断。玩家对库存的修改应先经游戏的服务端 RPC 校验。离开可见范围后旧副本销毁，重新进入需要获取新实例并重新订阅。

## 增量和恢复

- 三种容器均保留最近 128 条操作并使用可靠有序通道。首次观察、重新可见或超过历史窗口时发送全量，其余按每个观察者的版本只发送缺少的操作。相同值覆盖、删除不存在的键、重复添加集合元素不会产生新版本。
- `Changed` 在整帧提交后按操作顺序报告 Insert、Replace、Remove 和 Clear。列表的 Key 是索引，集合的 Key 是成员。Remove 只有键，Clear 无键值。全量触发一次 Reset，收到时重新读取集合即可。不要在每帧重复订阅。
- 自定义传输可用 `WriteSince(writer, revision)`，传入 -1 强制全量。每次向 `ReadFrame(reader)` 提供一个完整集合帧。重复包返回 Stale。缺少前序版本返回 NeedSnapshot，调用方应补发缺失区间或全量。无法解码时返回 Invalid，原集合和版本保持不变。内置通道依赖 LiteNetLib 的有序重传，使用不可靠传输时须自行确认接收版本。
- 目前每份集合最多 256 项，支持 int、long、uint、ulong、byte、bool、有限 float、Guid 和不超过 96 个 UTF-8 字节的非空引用字符串。接收时暂存一份集合副本保证整帧提交，快照限于小型状态。大型物品数据库应仅同步数值 ID 和数量。

## 验证

```powershell
dotnet run -c Release --project tests/Maxy.Networking.CollectionChecks
```

测试涵盖真实 UDP 双端、延迟加入、可见性切换、增量回调、无效索引、截断、乱序、重放、历史过期与客户端只读。100 项 int 列表的全量载荷为 918 字节，一次覆盖为 27 字节。两项读数均未计入外层网络对象头、UDP、重传和协议开销。
