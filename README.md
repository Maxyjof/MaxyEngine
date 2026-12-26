# MaxyEngine · Maxy 0.3.9

用 C# 写游戏，也可以从编辑器里的空场景开始。Windows x64，.NET 10，Vulkan 1.3。这个版本提供三个能编辑、试玩和独立导出的项目，默认进入项目管理页。

[渲染路线与验收](Docs/25-Rendering-Roadmap.md) · [环境与实时光照](Docs/22-Lighting.md) · [参数单位与悬停帮助](Docs/21-ParameterHelp.md) · [0.3.9 表达式、层级与编辑器扩展](Docs/20-Studio-0.3.9.md) · [0.3.8 对象图标、启用状态与 OrbitLab](Docs/19-Studio-0.3.8.md) · [0.3.7 面板停靠与项目浏览](Docs/18-Studio-0.3.7.md) · [0.3.6 控制台与编辑器布局](Docs/17-Studio-0.3.6.md) · [0.3.5 刚体监视、性能分析与场景工具](Docs/16-Studio-0.3.5.md) · [0.3.4 双视图调试与数值编辑](Docs/15-Studio-0.3.4.md) · [0.3.3 编辑器和快捷键](Docs/12-Studio-0.3.3.md) · [MCP 连接和自定义技能](Docs/13-MCP.md) · [无窗口 CLI](Docs/14-CLI.md)

## 模板与游戏 UI

欢迎页提供八个 [2D 和 3D 模板](Docs/44-Packages.md)。从「窗口 → 包管理器」逐项设置内置包，从「窗口 → 游戏 UI 控件」试用[交互菜单和计分示例](Docs/55-GameUI.md)。用[可视化 UI 设计器](Docs/57-UIDesigner.md)编辑游戏布局，或运行[海岸指南](Docs/62-UIAssets.md)体验多布局和三维标牌。场景中按 Shift+G 打开[逐面着色与 LOD 对比](Docs/56-SceneDisplay.md)。

## 多人试玩

在检查器中添加[网络同步](Docs/36-NetworkComponents.md)，从多人试玩设置配置[场景轮换](Docs/39-Maps.md)、[网页调试](Docs/35-WebDebug.md)并查看[网络分析器](Docs/38-Profiler.md)。[RPC](Docs/37-Rpc.md)、[同步集合](Docs/42-SyncCollections.md)、[托管匹配](Docs/40-Matchmaking.md)和[连接协商](Docs/41-Connectivity.md)有独立示例。

打开 Sandbox 或新建多人游戏项目，点击顶栏「联机」，选择 2 人并启动。用 WASD 移动，靠近金币按 E。在「窗口 → 包管理器 → 多人联机」添加联机示例脚本后，可在 `Code/NetworkArena.cs` 中编辑复制字段和服务器 RPC。详见[联机模块与多人试玩](Docs/28-Networking.md)。

## 第一次运行

运行开发版或双击完整发布包的 Maxy.exe。在欢迎页新建可编程项目，参照 [Rider 和快速试玩指南](Docs/11-Iteration.md)。也可选择内置 Sandbox 展厅。选中珊瑚色圆环，在检查器中添加「自转」组件，把转速改成 90，按 Enter 后按 F5。停止运行后可继续编辑。左上角项目菜单可新建或切换游戏。项目会加载本地 DLL，请只打开可信项目。

[统一 Vulkan 渲染路线](Docs/25-Rendering-Roadmap.md) · [虚拟几何、雕塑展厅与六阶段联测](Docs/31-VirtualGeometry.md)

[0.3.1 编辑器布局](Docs/09-Studio-0.3.1.md) · [0.3 操作指南、四阶段验收与已知限制](Docs/08-Maxy-0.3.md) · [Vulkan 实测](Docs/Vulkan.md) · [依赖说明](Docs/Dependencies.md) · [历史设计](Docs/README.md)

## 从源码开始

日常开发用 PowerShell 7 运行 `./Develop.ps1`，验证三个项目用 `./Develop.ps1 -Verify`。开发宿主可以新建和试玩，独立导出需要附带 Player 的发布包。参阅 [项目设置和 Native AOT 验证](Docs/10-NativeAOT.md)。

在 PowerShell 7 使用 .NET 10 SDK，也可用 Rider 打开 MaxyEngine.slnx。首次还原需要 NuGet。

```powershell
dotnet build MaxyEngine.slnx -c Release
dotnet run --project samples/FirstGame -c Release
dotnet run --project tests/Maxy.Core.Checks -c Release
dotnet run --project tests/Maxy.Playback.Checks -c Release
dotnet run --project tests/Maxy.Checks -c Release
./Publish.ps1
./artifacts/Maxy-0.3.9/Maxy.exe
```

发布脚本会编译模块、空项目 SDK 和两个自包含宿主。重复发布请加 -Destination 指定新目录。单独调试宿主可使用下面的命令。游戏源目录的 bin 是 MSBuild 工作目录，编辑器需要发布后含 Bin/模块名.dll 的项目目录。

```powershell
dotnet run --project src/Maxy.Studio -c Release -- --project artifacts/Maxy-0.3.9/Projects/Sandbox
dotnet run --project src/Maxy.Player -c Release -- --project artifacts/Maxy-0.3.9/Projects/PhysicsPlayground
```

新建项目使用 Templates，托管导出需要 Player。Maxy 原创代码和文档采用 [MIT](LICENSE)。第三方依赖遵循[各自许可](THIRD-PARTY.txt)，发布时另附 .NET 声明。
