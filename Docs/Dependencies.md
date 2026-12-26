# Maxy 0.3 的依赖与发行声明

当前目标为 Windows x64、.NET 10 和 Vulkan 1.3。下表按实际项目引用和 NuGet 还原清单归类。Maxy 原创内容采用 [MIT](../LICENSE)，随包保留 [THIRD-PARTY.txt](../THIRD-PARTY.txt) 中各上游声明。该文件覆盖可选样例和构建工具，单个运行包可能只含其中一部分。

## 运行模块

| 边界 | 复用的库 | 授权与用途 |
| --- | --- | --- |
| Maxy.Core、FirstGame | .NET 10 基础类库 | 组件、生命周期和 System.Numerics。无额外 NuGet 图形或物理依赖 |
| Maxy.Graphics.Vulkan | [Silk.NET.Vulkan、Silk.NET.Core 2.23.0](https://github.com/dotnet/Silk.NET) | MIT。调用 Vulkan，Maxy 自有渲染代码与 GLSL 保留在本仓库 |
| Silk.NET.Core 的间接引用 | Microsoft.DotNet.PlatformAbstractions 3.1.6、Microsoft.Extensions.DependencyModel 9.0.9 | MIT。保留各包附带的第三方声明 |
| Maxy.Matchmaking | Maxy.Networking、.NET 10 SslStream | 可选托管匹配与 TLS 路由。游戏后端提供登录身份和证书 |
| Maxy.Networking | [LiteNetLib 2.1.6](https://github.com/RevenantX/LiteNetLib) | MIT。UDP 传输、可靠有序事件和移动快照 |
| Maxy.Networking.Runtime | Maxy.Runtime、Maxy.Networking | 可选的联机场景桥接 |
| Maxy.Online | Microsoft.AspNetCore.Authentication.JwtBearer、Microsoft.Bcl.Cryptography 10.0.16、IdentityModel 8.19.2 | MIT。独立服务，不进入游戏播放器 |
| Maxy.Runtime | Maxy.Core、Maxy.Graphics.Vulkan | 工程、场景和模块接口。当前接口使用渲染顶点类型 |
| Maxy.Studio 与 Maxy.Player | [Avalonia.Desktop 12.2.2](https://github.com/AvaloniaUI/Avalonia)，编辑器另引 Avalonia.Themes.Fluent 12.2.2 | MIT。窗口、控件、输入与画面显示。编辑器和独立游戏宿主分开发布 |
| Avalonia 间接引用 | Avalonia 系列组件 12.2.2、Avalonia.BuildServices 12.0.0、MicroCom.Runtime 0.11.7、Tmds.DBus.Protocol 0.94.1 | MIT。包含构建期与非 Windows 平台引用 |
| Windows UI 原生组件 | Avalonia.Angle.Windows.Natives 2.1.27548.20260419 | ANGLE 的 BSD 类许可。Avalonia 界面合成与 Maxy 三维渲染是两条独立路径，仍可能在界面层看见 ANGLE |
| 文字与二维绘图 | [SkiaSharp 3.119.4、HarfBuzzSharp 8.3.1.3](https://github.com/mono/SkiaSharp) 及对应 NativeAssets.Win32 | C# 绑定 MIT。已附 Skia、HarfBuzz 及两个原生包共用的第三方声明。NuGet 清单中可见其他平台资源包 |
| CubeRun、PhysicsPlayground、托管联机专服 | [JoltPhysicsSharp 2.30.0](https://github.com/amerkoleci/JoltPhysicsSharp)、JoltPhysics.Native 1.4.0、[joltc](https://github.com/amerkoleci/joltc)、[Jolt Physics](https://github.com/jrouwe/JoltPhysics) | MIT。CubeRun 通过 Maxy.Physics3D.Jolt 使用，PhysicsPlayground 直接绑定。动态模块需要对应原生 DLL |
| Sandbox | Maxy.Runtime | 不需要 Jolt |

三维渲染后端使用系统的 Vulkan Loader 和厂商显卡驱动。运行者要安装支持所需 Vulkan 特性的驱动，无需另装 Vulkan SDK。0.3 当前项目图不再引入 Stride、Silk.NET.Direct3D11、D3D12、Vortice.Vulkan、WinPixEventRuntime 或 SixLabors.ImageSharp。旧构建目录可能仍有历史还原清单。

## 着色器与构建依赖

- [编译脚本](../src/Maxy.Graphics.Vulkan/Shaders/Compile.cs) 用 Silk.NET.Shaderc 2.23.0（MIT）和 Silk.NET.Shaderc.Native 2.23.0（Apache-2.0）调用 [Shaderc](https://github.com/google/shaderc)。只有重新生成 SPIR-V 才需要这些工具。编译器未随样例分发。详见 [Vulkan 渲染记录](Vulkan.md)。
- 普通构建使用仓库中的预编译 SPIR-V。自包含发行需同时附带所用 .NET 运行时的 LICENSE 与 THIRD-PARTY-NOTICES。NuGet 的 SDK 工具包和其他平台原生资源是否出现在发行目录，应以目标 RID 的发布输出为准。
- 项目模块在宿主进程内加载并执行本地 C# 和原生代码。仅打开可信工程。引入外部模块时，单独核对其依赖和发行条款。

## 版本维护

从仓库根运行以下命令，检查运行时和样例的直接、间接依赖。升级后核对实际发布清单、NuGet 包中的许可与上游版权文本，更新本页与 THIRD-PARTY.txt。着色器工具以编译脚本中的版本为准。

```powershell
dotnet restore MaxyEngine.slnx
dotnet package list --project MaxyEngine.slnx --include-transitive
```

Maxy.Studio 和 Maxy.Generators 使用 .NET 10 SDK 自带的 Microsoft.CodeAnalysis 与 Microsoft.CodeAnalysis.CSharp（Roslyn，MIT）。编辑器内增量编译和构建时组件注册使用相同生成器。
