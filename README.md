# MaxyEngine

**Maxy** 是一款以 C# 为中心的个人游戏引擎。目标是让同一个游戏既能从标准 .NET 程序启动，也能在可视化编辑器里制作和运行。衡量它的第一个标准，是作者能否用它做完一款自己愿意玩的小游戏。

## 今天能运行什么

仓库处于原型阶段。已有 Maxy.Core 和无窗口示例 FirstGame。编辑器、Stride 后端、场景文件与 3D 游戏仍在设计阶段。

安装 .NET 10 SDK，用 Rider 打开 MaxyEngine.slnx，选择 FirstGame 运行。也可以在仓库根目录执行

```powershell
dotnet build MaxyEngine.slnx -c Release
dotnet run --project samples/FirstGame -c Release --no-build
```

预期输出为 `Maxy | 60 ticks | X = 4.00`。玩家从 X=1 出发，以每秒 3 个单位的速度前进一秒。结果偏离容差时进程返回非零。

先读 [Player.cs](samples/FirstGame/Player.cs) 了解组件，再读 [Program.cs](samples/FirstGame/Program.cs) 看宿主如何控制时间。当前 World 仅支持启动前注册，按顺序启动全部组件，再逐帧更新。它还没有实体、渲染、销毁或动态增删功能。

## 设计与开发

- [文档目录与决策状态](Docs/README.md)
- [首版 Demo 和验收步骤](Docs/04-Demo.md)
- [方案 B 到 C 的替换条件](Docs/03-Backend.md)

## 许可

MaxyEngine 原创代码与文档采用 [MIT](LICENSE) 许可。引入第三方代码、库和素材时分别核对许可并随发行物保留所需声明。
