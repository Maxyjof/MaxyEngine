# 项目模板与内置包

在欢迎页选择新项目目录，再选玩法或渲染示例。模板只在创建时决定源代码、初始场景、相机和项目设置。创建后修改普通 C#、Main.scene 和 ProjectSettings.json 即可。所有模板共用 Vulkan 管线。调试是开发选项，放在包管理器中。

| 分类 | CLI ID | 预设内容 |
| --- | --- | --- |
| 2D 玩法 | collect | 星岛，正交镜头、移动、障碍、六颗星、左上角计数 |
| 3D 基础 | empty | 空场景，保留基础天空与阴影 |
| 3D 玩法 | first-person | 第一人称，WASD 与右键拖动 |
| 3D 玩法 | third-person | 第三人称跟随，WASD 与右键环绕 |
| 3D 玩法 | top-down | 正交俯视跟随 |
| 3D 联机 | multiplayer | 多人展厅，含网络日晷，从顶栏启动双人试玩 |
| 3D 渲染 | ray-tracing | 光影展馆，演示光追反射、太阳软阴影、实时 GI、屏幕 GI 和降噪 |

三个 3D 玩法示例共用展厅，角色对展台、长椅、版画和场地边界做简化碰撞。还没有完整角色物理、第三人称镜头防遮挡。2D 模板用独立的平面像素绘制和 XZ 运动，尚无通用精灵图集和瓦片地图编辑器。模板图取自 Maxy 运行画面，使用裁切预览。

## 包管理器

从「窗口 → 包管理器」进入。Ctrl+F 搜索包名、ID 或文件。可以按范围与分类查看，点击依赖项跳转。直接打开时保存到项目。从项目设置打开时先应用到设置草稿，再保存项目设置。添加示例脚本会立即创建 Code/NetworkArena.cs 并编译，取消包设置不会撤销脚本。

* 核心与组件、场景运行时、Vulkan 与桌面播放器固定保留。界面只显示锁定原因和依赖。项目配置没有这四项开关。
* 多人联机自动检查场景、勾选的地图与预制体、已编译程序集引用。自动检测基于编译产物，改脚本后须先编译。移除代码依赖前强行禁用会阻止保存与导出。地图和预制体可以独立排除，项目自行保证不会再请求已排除的资源。
* 实时 GI、屏幕空间 GI、软件反射、硬件光追和虚拟几何支持自动、启用和禁用。自动跟随画质。强制启用保证携带着色器，实际运行效果还取决于环境设置与设备。禁用实时 GI 时同步移除屏幕 GI。
* 运行时调试接口与网页检查器默认关闭。网页依赖接口，接口可单独启用。使用 --debug-web 才会监听。调试开关与游戏 UI 相互独立。
* 联机与调试分别编译，提供 Core、Network、Web、NetworkWeb 四种宿主。按需复制七份可选 SPIR-V、网页、地图和预制体。项目 Bin 根据引用与原生绑定清单复制。SDK 引用不会自动进入导出。通过反射、文件名动态加载的自定义依赖需要额外核对。通用 Avalonia 控件宿主和部分渲染管理代码仍驻留。当前仅支持内置包，未提供远程仓库和任意第三方版本解析。

## 开发与验证

在仓库根目录用 PowerShell 7 运行。每次验证使用新的输出目录。

```powershell
pwsh -File Develop.ps1 -BuildOnly -WithPlayers
$d = 'src/Maxy.Studio/bin/Release/net10.0/win-x64'
$cli = "$d/Tools/Cli/Maxy.Cli.exe"
& $cli templates
& $cli new --project work/MyIsland --template collect
& $cli packages --project work/MyIsland
& $cli packages --project work/MyIsland --api-only true --save
& $cli export --project work/MyIsland
pwsh -File tests/Verify-PlayerFeatures.ps1
pwsh -File tests/Verify-Packages.ps1 -OutputDirectory work/demo-checks
dotnet run -c Release --file tests/Verify-Templates.cs --artifacts-path work/camera-tests -- work/demo-checks
```

packages 支持 --network、--maps、--prefabs、--gi、--screen、--reflection、--ray、--geometry，值为 auto、enabled 或 disabled。--web true 包含接口和网页，--api-only true 仅包含接口。两者互斥。不加 --save 仅预览。导出目录保留 Packages.txt。开发版播放器依赖本机 .NET 10。

## 光影展馆

选择「新建项目 → 3D → 光影展馆」。编辑器和游戏视图都从展台正面开始。按 F5 后，右键拖动环绕，A/D 水平转动，W/S 推拉镜头。通过「项目设置 → 环境与光照」逐项切换，使用相同机位对照效果。

- 看金环内的镜球和地面倒影。旋转视角后，屏幕外的灯箱仍会出现在球面。修改金属度和粗糙度可以比较镜面、铜和素瓷。场景对象的「展馆材质」提供线性 RGB，红通道大于 1.01 时按现有发光材质处理。
- 看中央展台、竖柱和格栅的投影。打开实时反射、优先硬件光追、投射实时阴影和光追软阴影，支持 Vulkan Ray Query 的设备会对太阳圆盘发射 4 至 12 条遮挡射线。不支持时自动回退到软件反射与过滤阴影贴图。关闭「光追软阴影」可单独对比阴影贴图。
- 观察发光灯带附近的反弹光。切换实时 GI、屏幕空间 GI 与时空降噪。间接光使用体素探针与屏幕追踪，反射最多追踪两段。展馆没有开启全场景路径追踪。
- 游戏统计面板显示反射和太阳阴影实际路径。导出后用 `Sandbox.exe --verify` 生成 performance.json，检查 UsingHardwareRayTracing 与 rayTracedShadows。meshVulkanAndReadback 含网格、绘制与回读耗时，不能直接当作显示帧率。

新建项目列表只保留一个渲染模板。原来的 `gallery` CLI 名称仅供海岸 UI 教程复用原场景与绑定 ID。已有两个工程时，以下命令可复测硬件与软件路径及海岸展台探针连续性，不创建工程。

```powershell
dotnet run -c Release --file tests/Verify-RayGallery.cs --artifacts-path work/rt-gallery-test -- work/RayGallery work/CoastControl
```

参考 [Unity 项目清单](https://docs.unity3d.com/6000.0/Documentation/Manual/upm-manifestPrj.html)、[Unity 项目创建](https://docs.unity3d.com/ja/current/Manual/create-first-project.html)、[UE 游戏模板变体](https://dev.epicgames.com/documentation/unreal-engine/variants-in-game-templates)、[UE 插件管理](https://dev.epicgames.com/documentation/unreal-engine/working-with-plugins-in-unreal-engine)。
