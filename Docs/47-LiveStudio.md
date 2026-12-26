# Studio 运行时检查器

## 从一个游戏实例开始

1. 在包管理器启用「运行时调试接口」并重新导出。启动导出的游戏时传入 `--debug-web`，按 F8 查看地址和临时令牌。也可以使用 Studio 多人试玩的网页调试选项。
2. 在 Maxy Studio 打开「窗口 → 运行时检查器…」。输入目标播放器地址和令牌，点击连接。连接成功后输入框清空，令牌不写入项目。可以连接与当前编辑器项目不同的测试实例。
3. 左栏搜索对象或组件名，右栏检查对象、变换和可用的脚本字段。输入 `x + 1/4` 后按 Enter 或移开焦点提交，Esc 取消。实时刷新保留正在编辑的文本。修改只应用于此次运行。
4. 顶栏「暂停游戏」控制目标单机模拟。联机状态下只能查看。中栏显示平滑帧率、帧间隔、帧序号和最近 120 次采样曲线。刷新周期 500 毫秒，网络操作未完成时跳过本次轮询。图表只反映玩家端显示循环，GPU 分析另见编辑器「性能分析器」。
5. 控制台显示播放器最近 100 条日志，支持按正文过滤。断开或关闭窗口时释放客户端，清空本机界面，游戏仍保持此前暂停或运行的状态。

## 边界

- [网页检查器](35-WebDebug.md)、[CLI 和 MCP](46-DebugApi.md) 与本面板共用 Player 的状态、暂停和字段编辑接口。Studio 使用 Maxy.Debugging.PlayerDebugClient。支持已公开的字段，不执行任意 C# 表达式、不附加 CLR 断点，也不修改脚本源文件。
- 只接受回环或可信私网的 HTTP 地址，端口 1024–65535。仅在隔离开发网络使用。临时令牌持有者可以读取调试数据及修改允许的单机字段。不要把令牌传入 CLI 参数、日志或截图。
- 同一 Studio 同时连接一个 Player。断线后需要手动重新连接，不持续保存令牌。目标设备无法响应时自动断开。现阶段只实测 Windows x64 本机回环。

## 回归

在仓库根目录先执行 `pwsh -File Develop.ps1 -BuildOnly`。以下 PowerShell 7 示例仅针对本机临时 Sandbox 测试实例。验证会短暂暂停游戏、修改并还原第一个对象的 X 坐标，再恢复游戏。

```powershell
$root = (Resolve-Path 'src/Maxy.Studio/bin/Release/net10.0/win-x64').Path
$port = Get-Random -Minimum 18000 -Maximum 29000
$key = [Convert]::ToHexString([Security.Cryptography.RandomNumberGenerator]::GetBytes(24))
function Start-LiveVerification([string]$path, [string[]]$options) {
    $info = [Diagnostics.ProcessStartInfo]::new($path)
    $info.UseShellExecute = $false
    $info.WindowStyle = 'Hidden'
    $info.Environment['MAXY_DEBUG_ENDPOINT'] = "http://127.0.0.1:$port"
    $info.Environment['MAXY_DEBUG_TOKEN'] = $key
    foreach ($arg in $options) { $info.ArgumentList.Add($arg) }
    [Diagnostics.Process]::Start($info)
}
$manifest = "$root/Projects/Sandbox/Game.maxy"
$game = Start-LiveVerification "$root/Tools/Player/Maxy.Player.exe" @('--debug-web','--debug-port',"$port",'--project',$manifest)
try {
    for ($i=0; $i -lt 50; $i++) {
        if ($game.HasExited) { throw 'Player exited' }
        try {
            if ((Invoke-WebRequest "http://127.0.0.1:$port/" -NoProxy -TimeoutSec 1).StatusCode -eq 200) { break }
        } catch {}
        Start-Sleep -Milliseconds 200
    }
    if ($i -eq 50) { throw 'Player not ready' }
    $studio = Start-LiveVerification "$root/Maxy.exe" @('--verify-live','--project',$manifest)
    if (!$studio.WaitForExit(55000)) { $studio.Kill(); throw 'Studio timeout' }
    if ($studio.ExitCode) { throw "See $root/verify-live-error.log" }
    Get-Content "$root/Verification/Live/verified.txt"
} finally {
    if (!$game.HasExited -and (!$game.CloseMainWindow() -or !$game.WaitForExit(3000))) { $game.Kill() }
    $key = $null
}
```

截图为 `Verification/Live/live-studio.png`。此轮开发使用相同的验证入口，目标是独立发布的 StudioGarden Player。已实测 16 个对象、脚本参数展示、表达式编辑、恢复、性能曲线、断开清理与控件对齐。
