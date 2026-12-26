# Maxy 设计记录

[场景显示与虚拟几何](56-SceneDisplay.md) · [UI 设计器](57-UIDesigner.md) · [多布局与海岸指南](62-UIAssets.md) · [主题继承](63-UITheme.md) · [按需布局](UI-LazyLayouts.md) · [关键帧](UIAnimation.md) · [虚拟列表](UIVirtualList.md) · [自动绑定](61-UIBindings.md) · [UI 模板与实例](60-UITemplates.md) · [世界跟随与头顶血条](59-WorldUI.md) · [从 Canvas 到第一个按钮](58-UIFromGameObjects.md) · [模板与内置包](44-Packages.md) · [游戏 UI 控件](55-GameUI.md) · [异步地图](45-AsyncMaps.md) · [调试协议](46-DebugApi.md) · [运行时检查器](47-LiveStudio.md) · [网络预制体](48-NetworkPrefabs.md)

[四级几何](49-Streaming.md) · [光追实例](50-Instance.md) · [动态 GI](51-GI.md) · [预测校正](52-Prediction.md) · [骨骼同步](53-Bones.md) · [在线房间服务](54-Online.md)

**联机与真机调试**　[多人试玩](28-Networking.md) · [网页调试](35-WebDebug.md) · [网络组件](36-NetworkComponents.md) · [RPC](37-Rpc.md) · [网络分析器](38-Profiler.md) · [切换场景](39-Maps.md) · [匹配与 TLS](40-Matchmaking.md) · [直连和中继](41-Connectivity.md) · [同步集合](42-SyncCollections.md)

**渲染实测**　[三级几何与磁盘缓存](32-Geometry.md) · [动态光追](33-Ray.md) · [运动重投影](34-Motion.md) · [双显卡验证](43-Devices.md)

**当前版本**　[0.3.9 表达式、层级与编辑器扩展](20-Studio-0.3.9.md) · [0.3.8 对象图标、启用状态与 OrbitLab](19-Studio-0.3.8.md) · [0.3.7 面板停靠与项目浏览](18-Studio-0.3.7.md) · [0.3.6 控制台与编辑器布局](17-Studio-0.3.6.md) · [0.3.5 刚体监视与性能分析](16-Studio-0.3.5.md) · [0.3.4 双视图调试与数值编辑](15-Studio-0.3.4.md) · [0.3.1 编辑器](09-Studio-0.3.1.md) · [0.3 方案 C 与操作指南](08-Maxy-0.3.md) · [Vulkan](Vulkan.md) · [依赖](Dependencies.md)。[0.2 三维预览版](07-MaxY-0.2.md) 及以下内容为早期记录。

初始讨论整理于 2026-12-25。这里按问题记录讨论结论、理由和仍需实验的假设。代码现状以根目录 README 与源码为准。

| 阅读顺序 | 解决的问题 |
| --- | --- |
| [01 目标与取舍](01-Vision.md) | 为什么做，为什么不直接维护 Stride 分支，如何衡量价值 |
| [02 宿主与编辑器](02-Workflow.md) | 两种入口、模板所有权、脚本、场景、资源、命令、运行隔离与教学 |
| [03 B 到 C](03-Backend.md) | 各层职责、技术选型、风险实验和替换流程 |
| [04 首版 Demo](04-Demo.md) | 游戏规则、开发顺序、验证方法与范围 |

**已确定**　简称 Maxy，全称 MaxyEngine。使用 C#、标准 .NET 工程、本地 Git 和 MIT。个人创作优先。保留手写入口与编辑器模板两条路径。

**0.1 原型**　[物理选型和 Unity 原生互操作](05-Physics.md) 与 [Cube Run 操作及验证](06-Preview.md) 记录 0.1 实际进度。01 到 04 保留原设计和里程碑，以下新决策优先。

首版提前接入 Jolt，在 Avalonia 中绘制斜投影视口，完成专用编辑器与小游戏。原方案 B 的 Stride 实验仍待验证。2D 首选 Box2D 3.x，BepuPhysics 用作 3D 对照。原始路线图中未落地的功能继续作为提案。

[渲染路线与验收](25-Rendering-Roadmap.md) · [探针可见性与局部更新](26-Probes.md) · [级联与距离场](27-Cascades.md) · [联机模块与多人试玩](28-Networking.md) · [屏幕追踪与时空降噪](29-ScreenGI.md) · [物理材质与实时反射](30-Pbr-Reflections.md) · [虚拟几何与六阶段联测](31-VirtualGeometry.md)

[环境与实时光照](22-Lighting.md) · [GI 研究](23-GI-Research.md) · [虚拟几何评估](24-VirtualGeometry.md)

[参数单位、脚本提示与自定义控件](21-ParameterHelp.md)

当前开发版见 [脚本后端与原生验证](10-NativeAOT.md)。

[0.3.2 项目管理、Rider、脚本编译和预制体快照](11-Iteration.md)

[0.3.3 场景导航与试玩](12-Studio-0.3.3.md) · [MCP 和自定义技能](13-MCP.md) · [CLI](14-CLI.md)
