# Maxy Studio 0.3.1 · 编辑器布局与操作

完整解压后启动 Maxy.exe。Windows x64，需要 Vulkan 1.3 驱动。项目会执行本地 DLL，请只打开可信项目。

## 两种布局

- 默认布局将层级放在左边，检查器放在右边，中间的场景和游戏共用标签，下方为项目和控制台。适合首次使用和较小的屏幕。
- 右上角布局下拉或「窗口 → 双视图布局」可同时查看上下两个视口、左下控制台、右侧项目和检查器。这个预设参考本机 Unity 2022.3 中文工作区。上方展示编辑场景，下方展示游戏相机和运行状态。两者不共享相机，运行时上方保留编辑快照。
- 拖动分隔线调节大小。布局写到程序旁的 layout.json。重新选择预设会重置尺寸。在双视图中重新停靠或浮动工具面板会回到默认布局。双视图额外创建一个 Vulkan 视口，显存和绘制成本可能增加。

## 从场景到试玩

1. 打开 Sandbox。点击层级中的圆环，修改检查器中 Spin 的 Speed 并按 Enter。左侧小三角可折叠父对象和组件。右键对象可复制、删除或聚焦。
2. 左键选择或框选。Ctrl 追加，层级内用 Shift 连选。Q 平移，W 移动，E 旋转，R 缩放，F 聚焦。右键环绕，中键平移，滚轮缩放。视口上方可切换透视、正交、顶视、前视和右视，点击右上角 XYZ 轴端也可对齐视角。Gizmos 按钮控制变换手柄。
3. 底部项目面板可浏览文件、按名称搜索、拖滑块缩放缩略图。点击预制体添加对象。项目面板较窄时自动隐藏文件夹侧栏。检查器中用「添加组件」挂脚本，三点菜单进行组件操作。当前自动展示公开可读写的 float 属性。
4. 顶部中间依次为播放或停止、暂停或继续、单帧步进。F5 运行，空格暂停，R 重开。单帧步进推进一次 1/60 秒的模拟，保持暂停。F1 打开快速入门。
5. Ctrl+S 保存。点右上角「导出游戏」，或「文件 → 导出游戏」。把 Builds 内生成的整个文件夹一起分发。新建项目、C# 工程和 SDK 使用方式见 0.3 指南。

## 参考与实现边界

以 Unity 2022.3.62f3 的本机布局与在线手册为交互参考，菜单和面板由 Avalonia 实现，图标使用 Maxy 自绘路径。没有引入 Unity 二进制文件或 Unity 项目资源。项目面板目前浏览文件与内置预制体，没有 Unity 资源导入管线。检查器和运行时也不兼容 Unity 项目格式。

- [工具栏](https://docs.unity3d.com/2022.3/Documentation/Manual/Toolbar.html) · [层级](https://docs.unity3d.com/2022.3/Documentation/Manual/Hierarchy.html) · [项目](https://docs.unity3d.com/2022.3/Documentation/Manual/ProjectView.html)
- [检查器](https://docs.unity3d.com/2022.3/Documentation/Manual/UsingTheInspector.html) · [场景操作](https://docs.unity3d.com/2022.3/Documentation/Manual/SceneViewNavigation.html)
- [TransformInspector 参考源代码](https://github.com/Unity-Technologies/UnityCsReference/blob/2022.3/Editor/Mono/Inspector/TransformInspector.cs) · [SceneView 参考源代码](https://github.com/Unity-Technologies/UnityCsReference/blob/2022.3/Editor/Mono/SceneView/SceneView.cs)

在发布包副本运行 Maxy.exe --verify-all --layouts 可测试三个样例的布局、暂停、步进、撤销、重开与导出。截图写入 Verification，测试会切换并重置布局，因此请使用副本。
