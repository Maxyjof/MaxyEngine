# Maxy 0.3.2 · 欢迎窗口、Rider 与快速试玩

直接启动 Maxy.exe，默认显示项目管理器。最近记录保存在编辑器目录 .maxy/recent.txt，移除记录不会删除项目。也可用 --project 指定目录或 Game.maxy。只打开可信项目，脚本和自定义 MSBuild 可以执行本地代码。

## 第一次用

1. 新建时选择空目录。内置示例供试玩，新建项目带 Code/Game.csproj、SDK、GameModule.cs 和 Sway.cs。旧项目不会自动替换 SDK 或模板。
2. 在项目面板点一个方块，然后在检查器添加 Sway。已配置示范场景则直接选带 Sway 的对象。
3. 选择「脚本 → 在 Rider 中打开项目」。在 Sway.cs 把 MathF.Sin(time * Speed) 改为 MathF.Sin(time * Speed * 3f)，保存。编辑器优先查 MAXY_RIDER，再查 PATH 和 Windows 安装记录。
4. 回编辑器按 F5，再按 F5 停止。编译中按 F5 会等最新结果。运行中修改源码，停止后更新，不迁移正在运行的对象。
5. 出错会显示控制台，双击带文件和行号的错误可请求 Rider 跳转。修好后保存即可。脚本组件菜单支持编辑同名文件、恢复代码默认值。已序列化的字段值优先于源码默认值。
6. 「脚本 → 新建 C# 组件」生成独立 Behaviour 类。公开可读写的 float 属性显示在检查器。使用唯一类名和无参构造函数。
7. 「资源」菜单可保存选中对象及其子树为 .prefab，再实例化快照。组件数据深拷贝、重映射 ID，实例化可整步撤销。根节点保留局部变换。快照不会与原文件保持联动。

## 编译和试玩

[Unity 7 Preview](https://unity.com/releases/unity-7) 使用 CoreCLR。[Unity 7 试玩配置](https://docs.unity.com/en-us/engine/7000.0/manual/programming-environment/code-reload-serialization/code-reload/code-reloading-editor/configurable-enter-play-mode) 默认进入试玩时重载场景、跳过代码重载。修改源码仍然需要编译。

- Maxy 标准新项目使用 .NET SDK 自带 Roslyn，在后台复用编译对象与语法树。文件变化合并 90 ms，保存时增量解析，重新生成脚本注册与程序集，成功后替换游戏模块。保留窗口、Vulkan 设备、场景、选择、撤销历史。自定义项目可能回退到 dotnet build，外部依赖的自动部署尚未覆盖。
- 代码没变时复用程序集。F5 为场景创建运行副本和组件实例，不重新加载场景文件。停止释放会话。静态字段仍会跨试玩保留，脚本应重置静态状态、解除事件订阅。
- 编译失败阻止启动。新模块无法适配当前场景时保留当前模块并尝试回滚编辑器安装的 DLL。原生崩溃、静态副作用和外部进程写入不具备事务隔离。
- Maxy.Generators 在编译时为符合条件的 partial 游戏模块生成类型工厂和强类型字段赋值。新模板与展厅使用同一生成器。兼容旧项目的动态发现只用于托管路径。
- 仅使用[微软 .NET Native AOT](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/)。未来可由编辑器启动独立的原生 Player 做验证。当前进程内试玩采用 .NET JIT，原生完整 Player 尚未接入。

## 验证

先运行 ./Develop.ps1 -Verify，再运行开发版 Maxy.exe --verify-iteration。结果在程序目录 Verification/iteration.txt。

测试用隔离模板项目，单方块挂 Sway。等待首次编译完成后连续五次实际写入速度值并读取更新后的注册表，再统计 F5 至游戏视口首次完成渲染的时间。轮询有调度误差，结果不含 Rider 启动、首次编译或显示器呈现。最后验证缺失组件回滚、语法错误、修复、停止后更新与撤销。
