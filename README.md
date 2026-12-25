# MaxyEngine · Maxy 0.1 测试版

Maxy 是以 C# 为中心的个人游戏引擎实验。首版提供 Windows x64 的 Cube Run 专用场景编辑器、可独立运行的小游戏和无窗口物理测试。界面为 Avalonia 12.2.2，视口使用二维绘图实现斜投影，碰撞使用原生 Jolt 3D。尚未接入 Stride 或通用 3D 资产管线。

## 立即体验

打开发布目录的 Maxy.exe，点击「试玩」或 F5。用 WASD 或方向键控制白色方块，集齐三枚金色晶体，再进入亮绿色传送门。空格暂停或继续，R 重开，Esc 停止。独立版运行 CubeRun.exe，Esc 退出。切出窗口会自动暂停。

拖动场景物体，或在右侧调整坐标和玩家移速。Ctrl+Z / Ctrl+Y 撤销或重做。Ctrl+S 保存到程序旁的 Main.scene。关闭前请手动保存。点击「打包游戏」会把当前有效场景和自包含程序复制到 Builds 下的新目录。保留整个目录，尤其是 Main.scene 和 player.mode。详见 [操作与验证](Docs/06-Preview.md)。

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
