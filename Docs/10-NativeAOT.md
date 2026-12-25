# Maxy 的脚本后端与编辑器工作流

## 使用方式

用 PowerShell 7 运行 `./Develop.ps1`，无需发布整个编辑器。项目设置中的「独立播放器 → 脚本后端」与构建设置共用一份草稿。保存会写入游戏目录的 ProjectSettings.json。取消或 Esc 放弃两页修改。恢复默认值也作用于两页，保存后才落盘。没有配置文件时默认使用 Managed。损坏的配置需要修复或明确重置。

- **托管 .NET JIT** 支持在编辑器中加载项目 DLL。附带独立 Player 的发行包可以导出。开发宿主未附 Player 时禁用构建。
- **Native AOT** 可以保存为目标，编辑器试玩仍走 JIT。当前拒绝原生游戏导出，命令行也不回退到托管。窗口标题、逻辑尺寸、全屏和 HUD 属于独立播放器。构建页显示启动场景、文件名与相对路径预览。
- **场景与组件** 展厅默认静止。自转、浮动和脉冲是展厅自己的可选脚本。移动速度归属具体的控制对象，项目配置不参与场景组件序列化。

## 参考实现与取舍

[Unity 6.7](https://docs.unity.com/en-us/engine/6000.7/manual/programming-environment/scripting-backends) 区分 JIT 和 IL2CPP。[Unity 7 的 IL2CPP 文档](https://docs.unity.com/en-us/engine/7000.0/manual/programming-environment/scripting-backends/il2cpp/il2cpp-introduction) 描述 IL 转 C++ 再生成目标机器码的流程。借鉴其编辑与交付分离的方式。Maxy 不维护 C++ 转译器。

[Stride 平台项目](https://github.com/stride3d/stride-docs/blob/master/en/manual/files-and-folders/building-the-game/native-aot.md) 使用 PublishAot。[AssemblyRegistry](https://github.com/stride3d/stride/blob/master/sources/core/Stride.Core/Reflection/AssemblyRegistry.cs) 的裁剪注释要求调用者保留具体类型。Maxy 用显式工厂和字段赋值委托建立静态引用，避免依赖字符串查找保活。不能据此推断所有 Stride 扩展都能原生发布。

[Godot 4.5 iOSNativeAOT.targets](https://github.com/godotengine/godot/blob/4.5-stable/modules/mono/editor/Godot.NET.Sdk/Godot.NET.Sdk/Sdk/iOSNativeAOT.targets) 保留 GodotSharp 和游戏程序集，并单独处理 SDK、链接参数与调试符号。这是 iOS 专用路径。Maxy 后续也应按目标平台做工具链检查。

[.NET Native AOT](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/) 在发布时从 IL 编译到目标机器码，不能沿用动态加载游戏程序集的启动路径。可静态分析的反射仍可使用。原生库互操作与动态加载托管程序集是两个独立问题。

## 可复现验证

Windows x64、.NET 10 SDK、Visual Studio C++ 桌面开发工具和 Windows SDK。原生测试项目当前使用 10.0.16 运行时及 ILCompiler 包。

```powershell
./Develop.ps1 -Verify
dotnet publish tests/Maxy.Native.Checks -c Release -r win-x64 -p:NativeCheck=true
& ./tests/Maxy.Native.Checks/bin/Release/net10.0/win-x64/publish/Maxy.Native.Checks.exe --native
```

OpenStatic 固定引用 Sandbox.GameModule，ProjectJson 提供源生成的 JSON 元数据。测试加载静止场景，给圆环临时添加自转，保存并重读副本，往返验证设置，执行 60 次逻辑更新并对比几何数据。实测 dynamicCode=False，17,520 个顶点。没有启动 Vulkan 窗口，也没有在原生进程验证 Jolt。顶点数不能代表帧率。

下一步先让源生成器根据用户脚本产出注册表，比较托管与静态路径的组件、默认值和生命周期。再验证静态 Player 的窗口、输入、Vulkan 首帧和 Jolt 加载与释放。最终按项目检查依赖和裁剪警告，通过后再开放对应目标。比较启动时间、内存、帧时间和包体后再决定默认值。
