# Vulkan 物体实例与光追加速结构

在 Studio 的环境光照设置中启用实时反射和优先硬件光追。游戏视图统计会显示「光追实例 / BLAS」。第一项是顶层结构中的实例数，第二项是不同底层结构的数量。同一形状的网格可以使用不同材质与位姿而共享几何。软件追踪设备继续使用 BVH。

## 接入

Sandbox、联机角色和编辑器场景已经传递物体标注。自定义模块在生成世界空间顶点时可用 MotionMesh.Objects 记录 ObjectMotion。每个对象需要稳定且唯一的 GUID、按顶点计的起点和长度、对应的世界矩阵。各段依次排列，不可交叠，起点及长度都要对齐到三角形。对于跨帧复用的网格，创建 StaticMesh 时把 MotionMesh.Ranges(mesh) 作为第二个参数传入。

1. BLAS 保存上次构建时的点位，TLAS 实例使用该帧到当前帧的仿射变换。先按 GUID 尝试复用，再查找可共享的底层几何。逐顶点核对变换，误差超过 0.00001 个世界单位时拒绝该变换。没有累积逐帧位移。
2. 每个实例的 24 位自定义索引存放当前世界三角形流的起始三角形编号。射线查询加上局部图元编号后读取材质，所以实例排序和颜色可独立变化。
3. 已共享的几何发生局部形变时，修改方取得独立 BLAS，保持其他引用不变。恢复为同一形状后可重新合并。只有一个引用时，如果图元数没变，可原位更新。未标注的间隙仍按块处理。
4. 编辑器和 Player 的 Renderer 提供 RayInstanceCount、RayBlasCount、RaySharedInstances 和累计构建、更新计数。Player 的 performance.json 记录前两项。

## 实测

在 Windows x64 的 NVIDIA GeForce RTX 4050 Laptop GPU 上从仓库根运行。截图目录应为空。

```powershell
dotnet run -c Release --file tests/Verify-Reflections.cs -- work/instances --require-hardware
pwsh -File Develop.ps1 -BuildOnly
pwsh -File tests/Verify-PlayerSettings.ps1
```

- 960 × 540 双展台测试共三个实例，环境一个，两组材质不同的展台共享一个 BLAS。切换成 StaticMesh 无额外构建，重排及非等比缩放加旋转两次变化合计只更新 TLAS 两次。改变其中一个展台的局部几何，仅新增一个 BLAS。还原后重新合并，删除对象无新增构建。
- 每个姿态与软件参考图对照，RGB 平均绝对误差为 0。既有 2084 个三角形分块、二次反射、镜内阴影和关闭开关测试均通过。
- Sandbox 实际 Player 使用开启硬件反射且关闭实时 GI 的配置，末帧为 17 个实例、11 个 BLAS。这里的实例数包含未标注区段。数量变化不能直接换算为性能增益。

## 边界

这条路径只改变反射用的 Vulkan 加速结构。光栅、GI 和材质查询仍使用原世界空间顶点，CPU 仍需核对几何。首次发现相同形状时会扫描候选网格。上限为 512 个实例，最后一个槽位合并剩余三角形。超过 2²⁴ 个三角形时不使用硬件实例索引，仍受设备存储缓冲区大小限制。骨骼形变不会被强制当成刚性变换。尚未验证其他厂商的硬件光追。
