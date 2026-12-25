# MaxyEngine · Maxy 0.2 三维预览版

Windows x64，.NET 10，Avalonia + Stride.Graphics / Direct3D 11 + Jolt。打开 Maxy.exe 编辑 Cube Run，按 F5 试玩。独立版运行 CubeRun.exe。详见 [0.2 操作、架构和验证记录](Docs/07-MaxY-0.2.md)。

右键环绕、中键平移、滚轮缩放，W/E/R 编辑变换，Ctrl+S 保存。程序内可以添加预制体和挂载已编译的脚本。游戏里用 WASD 移动，收齐金色晶体后进入传送门。Esc 返回编辑或退出游戏。

## 从源码运行

用 .NET 10 SDK 和 Rider 打开 MaxyEngine.slnx。图形宿主选 Maxy.Studio。首次还原需要 NuGet。

```powershell
dotnet build MaxyEngine.slnx -c Release
dotnet run --project src/Maxy.Studio -c Release
dotnet run --project src/Maxy.Studio -c Release -- --game
dotnet run --project tests/Maxy.Checks -c Release
dotnet run --project samples/FirstGame -c Release
./Publish.ps1
```

Publish.ps1 生成 artifacts/Maxy-时间戳，已存在时请传 -Destination 指定新目录。源码运行时编辑的是 bin 中的场景副本。要更新默认关卡，请把确认后的副本保存回 samples/CubeRun/Main.scene。

## 阅读顺序

从 [FirstGame 组件](samples/FirstGame/Player.cs) 和 [宿主](samples/FirstGame/Program.cs) 入门。再读 [Cube Run](samples/CubeRun/Run.cs)、[Jolt 适配层](src/Maxy.Physics3D.Jolt/BoardPhysics.cs) 与 [编辑器](src/Maxy.Studio/Studio.cs)。设计历史与后续工作见 [Docs](Docs/README.md)。

Maxy 原创代码和文档采用 [MIT](LICENSE)。第三方依赖各自遵循 [相应许可](THIRD-PARTY.txt)，发布时另附 .NET 声明。
