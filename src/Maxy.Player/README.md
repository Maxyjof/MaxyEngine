# Maxy.Player

通用 Windows x64 游戏宿主，仅引用 Maxy.Runtime 与 Avalonia.Desktop。游戏规则、网格和 HUD 由工程模块提供。需要支持 Vulkan 1.3 动态渲染和 D32 深度采样的显卡。只运行自己编写或可信来源的工程，项目模块会执行本机代码。

运行导出目录内的可执行程序，加载同目录 Game.maxy。也可指定 `--project "D:\Projects\Demo\Game.maxy"`，传路径时保留项目相关模块与资源。WASD 或方向键移动，空格暂停或继续，R 重开，F11 全屏，Esc 退出。失焦自动暂停。启动失败可查看可执行文件旁的 Maxy.Player-error.log。

## 自动验证

附加 `--verify` 在正常的窗口启动流程中自动输入前进和后退，预热 10 帧、测量 90 帧后退出。在所选 Game.maxy 旁写入并覆盖 game.png 与 performance.json。截图取窗口内容，性能报告记录设备、渲染尺寸、步数和两类墙钟耗时。

- `meshVulkanAndReadback` 包含网格准备、Vulkan 绘制和读回到 Avalonia 位图，统计均值和 P95，不含物理、HUD 及桌面合成。
- `timerInterval` 为两次 UI 刷新请求之间的实际时间，受 16 ms 定时目标影响。模拟以 60 Hz 固定步进，每次刷新最多追赶 100 ms。

两个时间都不能当作纯 GPU 耗时或显示器实测帧率。跨版本对比要使用相同工程、驱动、渲染尺寸与供电模式，避免其他显卡负载。
