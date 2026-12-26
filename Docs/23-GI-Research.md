# 动态全局光照的技术依据与取舍

## Maxy 目前解决的问题

选择实时 GI 后，由引擎自动更新间接漫反射和环境遮蔽。切回轻量模式后继续使用同一套材质、太阳、阴影、环境光与雾。两种模式共用项目和场景，不要求用户放探针、生成光照贴图或手动重算。

从 [Voxelizer.cs](../src/Maxy.Graphics.Vulkan/Voxelizer.cs) 可以看到，CPU 将场景三角形写入带颜色与发光标记的占用网格。随后 [Environment.cs](../src/Maxy.Graphics.Vulkan/Environment.cs) 调度 Vulkan 计算着色器。[probe.comp](../src/Maxy.Graphics.Vulkan/Shaders/probe.comp) 从世界空间探针出发，沿多个方向逐步检查体素，命中后用表面颜色、太阳可见性和天空光估算一次反弹。[world.frag](../src/Maxy.Graphics.Vulkan/Shaders/world.frag) 读取相邻探针，根据表面朝向估算间接光。相机画面外的几何体只要仍在提交的网格和追踪范围内，也可以参与反弹。

这是一种低频近似。探针里的遮挡量表示各方向被遮住的程度，无法判断**探针与当前着色点之间是否隔了一堵墙**。在墙体、门框、楼板附近直接插值可能把隔壁的光混进来。粗体素还可能合并薄小物体。当前路径不提供三角形级硬件光追、镜面光追反射或完整的 Lumen 表面缓存。

## 查证过的实现与资料

### 1. DDGI 的可见性权重

[Majercik 等人的论文与补充材料](https://jcgt.org/published/0008/02/01/) · [NVIDIA 研究页](https://research.nvidia.com/publication/2019-05_dynamic-diffuse-global-illumination-ray-traced-irradiance-fields) · [RTXGI-DDGI 源码](https://github.com/NVIDIAGameWorks/RTXGI-DDGI) · [SDK 许可](https://github.com/NVIDIAGameWorks/RTXGI-DDGI/blob/main/License.txt)

优先借鉴按方向记录命中距离及距离平方的做法。查询时按探针到着色点的方向取出两项统计量，用距离均值与方差估计可见性，降低穿墙采样的权重，再将剩余权重归一化。距离统计应与颜色分开保存，避免遮蔽与颜色反弹混为一项。位于实体内的探针还需要失效处理或向附近可用空间移动。

NVIDIA 将 RTXGI v1.x 的 DDGI 实现保存在 RTXGI-DDGI 仓库中，仓库适用 NVIDIA RTX SDKs License。本文仅参考算法。不要假设 SDK 代码可直接随 Maxy 以 MIT 条款再发布。

### 2. Godot SDFGI 的级联与范围管理

[使用指南](https://docs.godotengine.org/en/stable/tutorials/3d/global_illumination/using_sdfgi.html) · [GI 源码](https://github.com/godotengine/godot/blob/master/servers/rendering/renderer_rd/environment/gi.cpp) · [MIT 许可](https://github.com/godotengine/godot/blob/master/LICENSE.txt)

近处用小格子保留细节，远处用大格子扩大范围。相机跨过格子边界时滚动网格，保留重叠区域，更新新暴露的条带。相邻级别需要过渡带，避免切换时亮度突跳。Godot 的稳定版文档指出 SDFGI 支持动态光源，但动态遮挡物及动态自发光表面存在限制。Maxy 应保留运动物体引发局部更新的能力，用移动门和发光物体做回归测试。

### 3. Speedball 的编辑器交互与更新调度

[项目与集成示例](https://github.com/cl0nazepamm/speedball) · [MIT 许可](https://github.com/cl0nazepamm/speedball/blob/master/LICENSE)

这个 Three.js 项目使用 BVH 追踪。它公开了变换、变形、材质数值和拓扑的独立失效通知，移动中仍可求解，较重的结构重建可以等到空闲窗口。其 WebGPU 和 WebGL2 后端不能直接作为 Maxy 的 Vulkan 插件加载。

Maxy 可以从编辑命令获得变化前后的包围盒，再标记受影响的体素块与邻近探针。更新范围要考虑射线长度及投影阴影，否则物体移走后可能留下旧阴影。只改曝光和雾时可跳过几何重建。连续拖动时应优先处理可见变化，停止后自动补齐遗漏的更新。

### 4. Lumen 与 SimLumen 的追踪分工

[Epic 技术说明](https://dev.epicgames.com/documentation/en-us/unreal-engine/lumen-technical-details-in-unreal-engine) · [SimLumen 源码与方法说明](https://github.com/ShawnTSH1229/SimLumen) · [SimLumen 的 MIT 许可](https://github.com/ShawnTSH1229/SimLumen/blob/main/LICENSE)

Epic 说明中先执行屏幕空间追踪，缺失时再使用距离场软件追踪或硬件追踪。表面缓存负责回答命中处的材质与光照。SimLumen 的 README 描述了屏幕空间放置探针、近处使用网格距离场和表面缓存、远处使用全局距离场和体素光照的流程。屏幕空间放置探针并不自动意味着已实现屏幕深度追踪。这里依据仓库说明，不假定教学实现覆盖了 Epic 的全部路径。

有符号距离场（SDF）保存到最近表面的距离及内外符号。保守的距离估计允许射线在空旷区域一次跨过多个体素。构建、更新和采样距离场也有成本，距离过估会穿透薄壁。当前 Maxy 的占用网格只能回答格子里是否有表面。引入距离场之前，应先比较同样误差容限下的总更新时间和射线步数。SimLumen 预先生成网格 SDF、全局 SDF 与卡片。未来即使引入资源导入时自动派生的几何数据，也应把它和场景光照分开，移动太阳无需重建网格数据。

### 5. Bevy Solari 的世界空间光照缓存

[作者的技术回顾](https://jms55.github.io/posts/2025-09-20-solari-bevy-0-17/) · [Bevy 内的 Solari 源码](https://github.com/bevyengine/bevy/tree/main/crates/bevy_solari) · [实时参数](https://docs.rs/bevy/latest/bevy/solari/realtime/struct.SolariLighting.html) · [包的许可证声明](https://github.com/bevyengine/bevy/blob/main/crates/bevy_solari/Cargo.toml)

作者解释了从屏幕探针实验转向硬件追踪、ReSTIR 和世界空间缓存的过程。更值得先学的是缓存响应速度与采样预算的分离。稳定区域可以保留历史，开灯、开门或材质突变时应快速降低旧数据权重。Solari 包声明为 MIT 或 Apache-2.0。所需的硬件追踪能力不能作为 Maxy 轻量模式的前提。

以上链接用于设计研究。本次没有将这些项目的源码、二进制或模型并入 Maxy，也没有在同一硬件上实测这些第三方项目。若以后引入具体实现，应锁定版本并核对该文件、依赖和资源各自的授权。

## 建议的验证顺序

| 优先项 | 测试场景 | 观测方法 |
| --- | --- | --- |
| 隔墙漏光 | 白墙两侧仅一边放红色发光板，开关门 | 固定曝光，分别采样两侧墙面的红色增量，关门后暗侧应明显下降 |
| 更新成本 | 固定镜头、移动镜头、拖动单个物体、更改太阳方向 | 分开记录 CPU 体素化、上传字节数、更新探针数、GPU 计算时间与整帧 P95 |
| 大场景 | 相机缓慢跨越级联边界，再快速传送 | 记录范围边缘亮度跳变、失效后的恢复帧数以及显存峰值 |
| 降噪与响应 | 反复开关灯、改变发光物颜色 | 静止时测像素波动，突变时测残影持续帧数，避免仅凭静态截图判断质量 |
| 轻量回退 | 新建轻量项目、关闭 GI、缺少计算队列 | 确认基础光照可用，无探针调度，编辑器与播放器读取相同配置 |

这些是后续验收场景，不代表均已通过。先处理穿墙漏光和动态更新开销，再根据测试结果决定是否添加级联距离场、屏幕追踪或硬件后端。
