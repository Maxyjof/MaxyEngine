# 动态网络预制体

## 快速上手

在 Sandbox 模板项目中，把编辑器保存的预制体放进与 `Game.maxy` 同级的 `NetworkPrefabs` 文件夹。服务器和 Player 会自动登记该文件夹第一层的 `.prefab` 文件。项目的联机功能包选择「自动」即可。脚本和资源更新后重新启动整组试玩。

用 [NetworkChest 示例](../samples/NetworkChest/README.md) 试一次。新建可编程项目，复制样例的 `NetworkPrefabs` 和 `Code/Chest.cs`。已有服务器回调的项目只需在 ServerStep 内调用 `UpdateChest(server);`。没有回调时将样例中的 `ChestSession.cs.template` 复制为项目的 `Code/ChestSession.cs`。点击顶栏「联机」并启动。靠近中心可看到旋转的宝箱，8 秒后销毁，2 秒后重新生成。

## 服务器代码

以下片段在服务器逻辑中使用。位置是世界坐标，默认沿用预制体根节点的旋转和缩放。

```csharp
var chest = server.SpawnPrefab("Chest", new Vector3(0, 0.2f, 1.1f), visibilityRange: 8);
var id = chest.Entity.Id;

// 后续服务端步进中，以真实步号提交根节点变换。
chest.Capture(server.Tick, position, rotation, chest.Scale);

// 游戏逻辑确定回收时调用一次。
server.DespawnPrefab(id);
```

- 同一文件可实例化多次。每个实例都有独立网络 ID，其子节点 ID 在各客户端一致。复制时保留本地层级与材质字段，根节点激活，子节点保留单独的启用状态。
- 默认归服务器所有。可传入活跃玩家的 `owner`，或后续调用 `server.TransferOwnership`。客户端无权直接生成、移动和回收实例。创建请求应走自有服务器 RPC，项目代码负责冷却、库存和权限验证。
- `visibilityRange` 按玩家与根节点的水平距离计算，0 表示不加距离限制。服务端房间过滤器仍然生效。离开范围移除整个可视子树，再进入和晚加入都会收到最新完整状态。切图时服务器清理旧图实例。
- 服务器按每秒 60 步模拟，根节点默认以 20 Hz 采样。无变更时不重复发送。修改 `chest.SyncRate` 可设置 1–20 Hz。客户端复用 NetworkPose 插值。手写宿主需在两端创建连接前调用 `NetworkPrefabLibrary.Load(root, module, types.AddSceneSync())`，在服务端启用 `server.EnableSceneVisibility()`，客户端将返回的资源库传给 `new NetworkScene(library)`。内置托管 Server 和 Player 已自动处理。

## 边界

只通过网络发送本地资源标识及根姿态，不传路径、脚本、模型文件或子树内容。握手核对资源名及文件摘要，文件字节变化会要求双方更新。摘要只用于一致性检查。项目仍须来自可信来源。

本版生成可视层级，不自动运行子树行为、独立骨骼或刚体模拟。动态玩法状态由项目的服务器回调和其他网络组件维护。专用玩家模板和唯一对象不能作为动态预制体。内置宿主限制静态对象和所有动态子节点合计最多 2048 个。大批对象高频变化仍会触发场景网格重建。

## 复现

在仓库根目录运行。最后一行需要全新的输出目录。

```powershell
dotnet run -c Release --project tests/Maxy.Networking.PrefabChecks
pwsh -File Develop.ps1 -BuildOnly
pwsh -File tests/Verify-NetworkPrefabs.ps1 -OutputDirectory work/NetworkChestExample
```

专项测试覆盖双端 UDP 注册、晚加入、可见性进出、插值、相同子对象 ID、重复实例、销毁、切图清理和资源不匹配。集成脚本使用 CLI 创建空项目并编译示例，启动正式专服和两个独立 Player。对照 CLI 的对象数 0 与两个运行报告中的 `network.peakPrefabs` 值 1，可确认宝箱是在联机阶段创建的。
