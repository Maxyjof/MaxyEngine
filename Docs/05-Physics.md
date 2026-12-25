# 05　物理选型与原生绑定

2026-12-25 决策。Maxy 的核心语言为 C#，允许按模块复用 C、C++、Rust 等原生库。Maxy.Core 不引用 Jolt、Stride、窗口或编辑器。方案 B 阶段即可独立开发物理系统，切换渲染后端时不需要重新实现物理。

## 候选比较

| 模块 | 首选与依据 | 备选和重新评估条件 |
| --- | --- | --- |
| 3D | Jolt Physics，MIT，C++。角色、关节、车辆、布娃娃、软体、连续碰撞、地形等能力齐全，有现成 .NET 绑定 | BepuPhysics 2 可在纯 C# 中调试，是对照实现。PhysX、Bullet、Rapier 3D 分别在特定工具链、既有兼容性、Rust 生态有优势 |
| 2D | Box2D 3.x，MIT，C17。专用二维碰撞、传感器、求解和几何移动器。先验证官方 C ABI | Box2D.NET 是社区移植，比较版本差距和 GC。另有 Rapier 2D、Aether.Physics2D、Chipmunk2D |
| 新兴 3D | Box3D 由 Erin Catto 在 2026 年 6 月公开，C17，具有与 Box2D 相近的 ID、数据组织与接口设计 | 本次查看的 v0.1.0 仍标为 Alpha。跟踪后续稳定性、文档、跨平台构建和绑定覆盖，不凭接口相似就共用求解器 |

Jolt 是优先验证对象，尚无速度排名。上游拥有的功能不一定已由 JoltPhysicsSharp 暴露。2D 与 3D 未来分别使用 Rigidbody2D / Collider2D 和 Rigidbody / Collider，按需添加约束、角色控制、材质、层过滤、传感器、射线与形状扫描。Inspector 计划暴露运动类型、质量、摩擦、反弹、重力、阻尼、休眠、CCD 和轴锁定。调试视图计划提供碰撞线框、质心、速度、接触法线、活跃刚体与步进耗时。

## 从 Unity 借鉴什么

1. [Unity 原生插件手册](https://docs.unity3d.com/6000.0/Documentation/Manual/NativePlugins.html) 将外部库的函数导入、回调、数据传递与平台发行分开。插件可通过 DllImport 调用，渲染、日志等有单独原生接口。Maxy 的新绑定优先考虑 .NET LibraryImport，复用现有绑定时尊重其实现。
2. [Unity Component.bindings.cs](https://github.com/Unity-Technologies/UnityCsReference/blob/master/Runtime/Export/Scripting/Component.bindings.cs) 和 [HingeJoint.bindings.cs](https://github.com/Unity-Technologies/UnityCsReference/blob/master/Modules/Physics/ScriptBindings/HingeJoint.bindings.cs) 展示托管组件与 NativeHeader、FreeFunction、extern 的分工。Unity 内部绑定依赖专用生成工具，给 Maxy 类添加同名属性无法实现互操作。本项目只研究设计，未移植 Unity 源码。
3. 由 Maxy 提供稳定的托管入口。原生侧通过 C ABI 暴露函数及不透明句柄，避免 C++ 名字修饰、STL 对象、异常跨边界。新增接口须标明调用约定、结构体大小、字段对齐、布尔宽度、字符串编码、缓冲区长度、内存归属和版本。回调需要持有委托或固定的非托管入口，注销后再释放宿主。原生工作线程收集事件，回主线程后再访问组件。图形资源按所属设备线程处理。
4. 同一模块锁定托管与原生版本，并在每个目标 RID 验证加载、创建、步进、销毁、导出和脱离开发目录运行。调试崩溃先核对位数、原生依赖和 ABI，必要时使用原生符号。MIT、BSD 等原始声明随包分发。

## 首版实装

CubeRun.Run → Maxy.Physics3D.BoardPhysics → JoltPhysicsSharp 2.30.0 → JoltPhysics.Native 1.4.0 中的 joltc → Jolt。使用单精度、单个进程级 PhysicsHost 和串行模拟。工作线程池与临时分配器由宿主持有。每局独立创建系统、碰撞过滤和刚体，结束后先移除刚体，再释放系统和过滤器，最后在宿主退出时关闭 Foundation。不能并发复用同一临时分配器。

玩家是仅允许 X/Z 平移的动态盒，重力为零。三根立柱和四面隐形围墙为静态盒。每个固定步设置目标速度、推进 1/60 秒并读取一次位置。拾取与出口用 C# 平面距离判断，未实现传感器回调。首版保留游戏专用 BoardPhysics API，未创建全套通用物理接口。

## 后续 Physics Playground 评测

在相同硬件、Release、相同固定时间步与物体尺寸下测试 100 / 1,000 / 10,000 刚体。每种场景分开记录预热、活跃与休眠阶段，记录线程数、求解设置、P50/P95 步耗时、同步耗时、峰值内存、每帧分配、GC、发布增量大小和堆叠漂移。分别测试自由落体、箱堆、滚动、高速穿透、射线、触发器、重复建销与多世界。先匹配物理结果，再比较性能。当前 BoardPhysics 限制 128 刚体，压测需独立配置。

先测逐体开销，再决定是否通过 Span、预分配缓冲、活动对象列表及自有 C 包装批量提交和读回变换。只有对照实验证明需要才维护原生扩展。当前没有 Jolt 与 Bepu 的实测胜负。

## 其他候选库

以后按需求评估 Recast/Detour 导航、meshoptimizer 网格、xatlas UV、FreeType 与 HarfBuzz 字体排版、miniaudio 音频、Basis Universal 纹理、ACL 动画压缩、Zstandard 数据压缩、Assimp 模型、Tracy 性能分析与 Embree 离线光线求交。每项先核实维护状态、许可、平台覆盖和实际收益。界面已通过 Avalonia 间接使用 Skia 与 HarfBuzz。

## 上游资料

- [Jolt](https://github.com/jrouwe/JoltPhysics) · [JoltPhysicsSharp](https://github.com/amerkoleci/JoltPhysicsSharp) · [joltc](https://github.com/amerkoleci/joltc)
- [Box3D 公告](https://box2d.org/posts/2026/06/announcing-box3d/) · [发布页](https://github.com/erincatto/box3d/releases)
- [Box2D 3.1](https://box2d.org/posts/2025/04/box2d-3.1/) · [Box2D.NET](https://github.com/ikpil/Box2D.NET)
