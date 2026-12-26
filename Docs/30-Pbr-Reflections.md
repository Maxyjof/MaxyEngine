# 第五阶段 · 物理材质与实时反射

在 Sandbox 或新项目中选中球体，在检查器「表面材质」调整金属度和粗糙度，范围均为 0 到 1。先试金属度 1、粗糙度 0.16。在项目设置「环境与光照」打开实时反射，可勾选优先硬件光追。游戏视图统计显示实际执行路径。两项开关默认关闭，独立于实时 GI，不需生成反射贴图或烘焙。

## 数据与算法

- 顶点共 44 字节，世界坐标、线性底色、金属度、粗糙度、世界法线。程序网格没有提供法线时使用片元导数。Sandbox 曲面提供平滑法线，非等比缩放用逆转置修正。自定义模块可直接构造 Vertex。材质面板通过 Sandbox 的 ObjectField 提供，其他项目模块要自行暴露材质参数。
- 直接光采用 GGX 分布、相关 Smith 可见性与 Schlick 菲涅耳，粗糙度下限 0.045。体素反弹扣除导体的漫反射贡献。关反射时保留环境近似。反射射程为 100 米，粗糙度从 0.05 至 0.65 逐渐过渡到环境近似。
- 软件模式由 CPU 建树，GPU 在片元阶段遍历 BVH。静止复用，位置变化重新计算包围盒，表面积成本超过初建 1.8 倍后重建。硬件模式查询 Vulkan 的 acceleration_structure、ray_query、deferred_host_operations 扩展与设备地址特性，构建 BLAS/TLAS，使用片元内联 rayQueryEXT。两者共用命中着色逻辑。
- 设备缺少能力或构造 Renderer(false) 时走软件路径。顶点超过设备存储描述符允许范围时跳过追踪。关闭、透明预览和缩略图释放反射加速结构。

## 复现

仓库根目录 PowerShell，使用新输出目录。无硬件光追设备去掉 --require-hardware，日志会明确跳过硬件对照。

```powershell
Push-Location src/Maxy.Graphics.Vulkan/Shaders
dotnet run --file Compile.cs
Pop-Location
pwsh -NoProfile -File Develop.ps1 -BuildOnly
dotnet run -c Release --file tests/Verify-Pbr.cs -- work/spheres
dotnet run -c Release --file tests/Verify-Reflections.cs -- work/mirrors --require-hardware
dotnet run -c Release --file tests/Verify-Lighting.cs
pwsh -NoProfile -File tests/Verify-PlayerSettings.ps1
$studio = "src/Maxy.Studio/bin/Release/net10.0/win-x64"
Start-Process "$studio/Maxy.exe" -ArgumentList '--verify-all','--inspect','--layouts' -Wait
```

## RTX 4050 Laptop 实测

- 1344×768，111,104 三角形。球阵从上至下增加金属度，向右增加粗糙度。扣除无日光参考，纯金属粗糙度 0.18 和 1 的红通道峰值为 232 和 48。粗糙度从 0.18 增至 0.48，高光红增量超过 45 的面积从 546 增至 3,350 像素。太阳方位角从 330° 改到 30°，抛光高光水平质心从 −18.23 移到 +18.23 像素。
- 960×540，80 三角形，关闭 GI 与阴影。镜内红、绿展台分别验证屏内和画外命中。移走和删除展台时检查原位置无残留。软硬件静态与平移后 RGB 平均绝对误差均为 0。预热 10 帧后采 30 帧，软件 GPU 绘制均值 0.302 ms、P95 0.304 ms，硬件 0.177 ms、0.178 ms。专属硬件加速结构相关缓冲容量 9,151 字节，未计共享顶点与驱动开销。静态复用、移动重建、关闭释放均通过断言。
- 同一面红墙由非金属改为纯金属后，画外间接光测试中地面红通道从 219 降到 191，与禁用反弹结果一致。
- Studio 检查器两项编辑、表达式 3/4 和撤销，双视图软件与硬件切换，独立播放器两种后端均验证。另以新项目模板创建 ReflectionGarden，复制 samples/Sandbox/Main.scene，给长椅 02 添加 Sway，开启实时 GI、屏幕追踪、降噪、反射与硬件优先。播放器 1280×800 预热 10 帧采 90 帧，网格构建、Vulkan 绘制与读回合计均值 8.281 ms，P95 10.236 ms。不能用这组数据推算显示帧率或大场景代价。

## 第五阶段当时的限制与后续进展

第五阶段初版的反射仅一次命中，命中点使用简化直接光和天空光，未计算二次阴影、粗糙表面多射线积分、透明折射或递归反射。当前硬件光追加速镜面查询，漫反射 GI 仍走体素、探针与屏幕路径。硬件场景为单个世界空间 BLAS 与一个单位变换实例，动态物体移动触发整体重建。后续已实现[分块 BLAS、增量更新、镜内阴影与二段镜面反射](33-Ray.md)。尚未实测其他厂商显卡或移动端。
