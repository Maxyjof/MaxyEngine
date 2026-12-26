# Maxy Studio 0.3.3 · 场景、试玩与自动化

## 修改和还原

编辑状态下，输入数值或名称后可以按 Enter、切换输入框或点击空白处提交。Esc 取消本次输入。多选可同时编辑变换和共有组件字段。层级搜索支持 t: 类型过滤，控制台支持文本和诊断过滤。

运行或暂停时，可修改位置、旋转、缩放、脚本浮点属性和组件开关，也可以在场景标签拖动手柄。试玩期间的修改进入独立撤销栈。停止会丢弃它们，保留进入试玩前的未保存修改与历史。按 Ctrl+S 不会把试玩状态保存到磁盘。层级、名称、增删对象和组件等结构修改仍须先停止。脚本自行写入的值可能在下一帧再次变化。检查器展示的是可编辑参数，尚不能作为逐帧运行态监视器。

引擎用 Playback.ApplyEdit 校验并应用差异，组件保留 Start 后的内部状态。自定义模块若在启动时缓存控制参数、碰撞体等数据，应实现 ILiveEditSession。参考 samples/Sandbox/GameModule.cs。旧工程更新模板前请先保留自己对 GameModule 的更改。

## 常用操作

| 按键 | 作用 |
|---|---|
| 右键按住 + 鼠标 | 透视模式原地转向，正交模式环绕 |
| 右键 + WASD，Q / E | 飞行，下降 / 上升 |
| 飞行时 Shift 或滚轮 | 临时加速或调节速度 |
| Alt + 左键，中键，Alt + 右键 | 环绕、平移、缩放 |
| Q / W / E / R | 手形、移动、旋转、缩放 |
| F 或双击层级行 | 聚焦对象 |
| Ctrl+P 或 F5 | 开始或停止试玩 |
| Ctrl+Shift+P，Ctrl+Alt+P | 暂停或继续、单帧步进 |
| Ctrl+Z，Ctrl+Y 或 Ctrl+Shift+Z | 撤销、重做 |
| Ctrl+F，F1 | 搜索层级、快捷键帮助 |

「编辑 → 偏好设置」将视图、脚本与本机连接配置保存在编辑器 .maxy/preferences.json。项目不能自行开启 MCP。「编辑 → 项目设置」保存到项目的 ProjectSettings.json。帧率目标、分辨率上限、后台更新、窗口缩放、全屏热键和 HUD 面向独立播放器。它们不改变编辑器视口的刷新率。

## 为什么分成三层

- Maxy.Runtime 只提供模块、场景和运行会话。它不依赖编辑器、CLI 参数解析器或 MCP 协议。
- Maxy.Automation 复用查询、对象定位、校验和场景修改。共享命令返回修改建议，具体保存时机由调用方决定。
- [CLI](14-CLI.md) 对磁盘操作，默认预览修改，--save 才写回已有场景。当前 Windows 版通过项目清单文件共享模式防止 CLI 覆盖已打开的编辑项目。它加载上次成功编译的 DLL，不编译未保存的 Rider 代码。
- [MCP](13-MCP.md) 由独立 stdio 服务转接同一 Windows 用户的本地命名管道，Studio 在 UI 线程操作当前项目。未启用连接时没有管道。写权限需要另外开启。单独的 --read-only 限制客户端工具。多实例使用 --pid。技能以 MCP Prompts 公开，便于维护和分享，不从游戏工程自动运行脚本。

## 参考与取舍

[Unity 7 场景导航](https://docs.unity.com/en-us/engine/7000.0/manual/unity-editor/editor-windows-views-reference/using-the-scene-view/scene-view-navigation) 将自由飞行与围绕焦点旋转分开。[Unity CLI 与 MCP](https://docs.unity.com/en-us/unity-cli/replace-mcp-server-unity-cli) 将 MCP 服务移出编辑器内置助手。Maxy 将协议进程与编辑器会话分开，保留独立无窗口 CLI。

[Godot 命令行](https://docs.godotengine.org/en/stable/tutorials/editor/command_line_tutorial.html) 提供无窗口运行方式，[社区 Godot MCP](https://github.com/AkiraZ1/godot-mcp) 连接编辑器。[Redot 的原生 MCP](https://github.com/Redot-Engine/redot-engine/blob/master/doc/mcp-integration.md) 将场景、资源、代码、配置和运行控制分组，也提供无窗口服务模式。[Stride CLI](https://doc.stride3d.net/latest/en/manual/get-started/stride-cli.html) 提供项目模板与资源编译等子命令。这里参考了各自可验证的功能，不假定所有引擎都提供相同的官方 MCP 支持。

## 验证

运行 ./Develop.ps1 -Verify 会生成工具和示例，并对三个项目检查真实 Avalonia 控件的失焦与取消、多选、导航、偏好设置、试玩字段和快捷键。配合 tests/Maxy.Automation.Checks、tests/Maxy.Mcp.Checks、tests/Maxy.Navigation.Checks 验证独立接口。真实 MCP 写入测试仅用于单独的测试副本。

## 图标检查

层级与添加对象菜单共用 Icons.cs 中的 ObjectGlyph。新类型优先用可识别的轮廓，未匹配的类型沿用通用立方体。颜色用于辅助识别。在实际的 14 像素层级行中核对亮度、间距、选中状态和类别区别。检查器保留实际模型预览。

不同动作使用有区别的图形，例如旋转、刷新和恢复相机视角。可切换的工具应显示当前状态，悬停提示和无障碍名称描述下一次点击的效果。校验时分别查看欢迎页、三个项目的层级、暂停态和场景工具栏。
