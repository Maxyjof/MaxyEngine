# 03　从方案 B 到方案 C

## 先固定可长期保留的部分

方案 B 先让 Stride 负责窗口、输入采样、渲染、材质和 GPU 资源。Maxy 负责项目文件、场景 ID、组件行为和编辑命令。只为样例用到的位置、相机、基本网格、颜色和输入建立映射。

| 计划工程 | 允许依赖 | 禁止依赖 |
| --- | --- | --- |
| Maxy.Core（已有） | .NET、System.Numerics | Stride、Avalonia、窗口与显卡 |
| Maxy.Stride | Core、Stride 需要的包 | 编辑器 UI |
| Maxy.Editor | Core、编辑命令、预览宿主 | 游戏发布时加载编辑器 |
| FirstGame（已有） | Core | 图形或编辑器运行环境 |
| CubeRun | Core，入口组合 Stride 后端 | 组件脚本引用 Stride 类型 |

运行时每个对象只有一个逻辑位置。以 Maxy 的变换为准，后端通过 ID 表更新对应 Stride 实体。引入物理后，动态刚体由物理步写回，避免同帧双向覆盖。先全量更新少数对象，测量后再考虑脏标记。只在载入和保存时转换场景数据，避免两棵可编辑实体树。

Stride 拥有窗口时，由其更新回调推进 World 一次。自定义宿主必须显式决定谁推进时间，禁止双循环。宿主创建图形设备并负责最后释放，世界先解除订阅和释放实例资源。对图形线程有要求的调用通过宿主队列执行。

## 技术选择与实验

| 用途 | 首选 | 验证点 |
| --- | --- | --- |
| SDK 与工具 | .NET 10、C# 14、Rider、dotnet CLI、Git | 干净检出后命令行可运行 |
| 3D | Stride 4.4 稳定线，优先试 4.4.5，Windows D3D11 | 查实际 NuGet 包版本和依赖，先跑最小纯代码应用，再锁定版本。Vulkan 留作对照 |
| 代码建场景 | 优先 Stride.Engine；必要时参考 Community Toolkit | 工具包简化初始化，先核对与所选版本兼容性 |
| 编辑器 | Avalonia 稳定版、内置绑定、必要时 CommunityToolkit.Mvvm | 先独立预览窗口，再验证 NativeControlHost、DPI、缩放、焦点和设备释放 |
| 数据 | System.Numerics、System.Text.Json | 采用明确 DTO，验证坐标系、旋转、矩阵顺序和引用往返 |
| 脚本 | dotnet build 与独立运行进程 | 先验证编译报错和恢复，之后研究 Roslyn、AssemblyLoadContext |
| 测试 | xUnit、dotnet test、发布包冒烟测试 | 逻辑测试无需显卡，渲染测试记录设备和后端 |
| 碰撞 | 首版用平面距离和边界限制 | 确有刚体需求后再比较 Stride Bepu 插件与独立 BepuPhysics |

当前只有 SDK 自带类库和项目引用。上述第三方包尚未安装或实测。接入后记录解析出的版本、许可证、原生运行库及复现命令。默认先 JIT 发布，不承诺 Native AOT。

## B 的三个决策点

1. **能否脱离 Game Studio**　全新目录只用 SDK 和 NuGet 创建窗口、相机、方块及基本光照。再导入外部资源并发布。分别记录哪些步骤依赖 Stride 构建任务。代码建方块成功不代表资产管线可用。
2. **能否被编辑器驱动**　先由独立预览进程读取场景快照。随后测试内嵌窗口的鼠标拾取、键盘焦点、拖动缩放、切换 DPI 和关闭重启。如果有问题，保留独立窗口，先完成游戏闭环。
3. **能否稳定交付**　同一场景和输入序列在编辑器预览与发布程序得到相同逻辑结果。移走源工程和开发缓存后，发布包仍能加载资源、完成并重开一局。

## C 是按需替换的策略

出现具体限制时先写最小复现。有上游修复先验证升级。若问题仅涉及资源导入，就只替换导入模块。若图形宿主长期无法满足嵌入要求，再评估 Stride.Graphics 或直接使用 Silk.NET/Vortice。不要先写一套跨所有图形 API 的抽象。

替换前保存基线场景、输入记录、构建日志、关键帧与耗时。新旧实现共用场景、脚本和测试，短期通过启动选项切换。以场景往返、最终位置、收集状态、发布包和资源释放为硬性验收项。图像差异允许硬件误差，性能按同一设备实测。切换失败恢复旧包版本与适配层。通过后删除不再使用的路径。满足目标时可以永久停留在 B。

## 参考资料

- [Stride 4.4 发布说明](https://www.stride3d.net/blog/announcing-stride-4-4/)
- [Stride 纯代码工作流及限制](https://stride3d.github.io/stride-community-toolkit/manual/code-only/index.html)
- [Game Studio 项目依赖](https://github.com/stride3d/stride/blob/master/sources/editor/Stride.GameStudio/Stride.GameStudio.csproj)
- [Stride.Engine 包](https://www.nuget.org/packages/Stride.Engine/)
- [Avalonia 原生控件宿主](https://docs.avaloniaui.net/docs/reference/controls/nativecontrolhost)
