# 运行时调试协议、CLI 与 MCP

网页、Studio、命令行和 MCP 可以读取同一个 Player 的运行状态。客户端库 `Maxy.Debugging` 只依赖 .NET 10。CLI 调试命令和 MCP 的 Player 模式都不需要打开项目、启动 Studio 或载入用户 DLL。游戏端需包含网页调试功能，并以 `--debug-web` 显式启动，详见[部署和权限](35-WebDebug.md)。

## 五分钟验证

在游戏窗口按 F8，核对地址并查看临时令牌。在仓库根目录打开 PowerShell 7，令牌用隐藏输入读取。不要把令牌保存在项目、截图、MCP 提示词或命令行参数里。

```powershell
$cli = 'src/Maxy.Cli/bin/Release/net10.0/Maxy.Cli.exe'
$env:MAXY_DEBUG_TOKEN = Read-Host '本次 Player 的调试令牌' -MaskInput
try {
    & $cli debug-status
    $items = (& $cli debug-tree | ConvertFrom-Json).data
    $id = $items[0].id
    & $cli debug-get --id $id
    & $cli debug-scripts
    & $cli debug-pause
    try {
        & $cli debug-set --id $id --field x --value 0.25
        & $cli debug-get --id $id
    } finally { & $cli debug-resume }
    & $cli debug-logs
} finally { Remove-Item Env:MAXY_DEBUG_TOKEN }
```

默认地址为 http://127.0.0.1:8731。其他 Player 用 `--endpoint http://127.0.0.1:8732` 指定。上例针对单机 Sandbox，先检查第一个对象是否有可写的 x 字段。写入对运行中实例立即生效，场景文件保持原样。命令返回的 `saved:false` 表示没有落盘。若脚本接管该字段，它可能在下个模拟步被重新赋值。

如果对象上挂有「浮动」脚本，且保存过 Speed 字段，`debug-scripts` 会列出 `component/Bob/Speed`。使用 `debug-set --id <对象GUID> --field component/Bob/Speed --value 1.75` 临时修改角频率。使用 `--field enable/Bob --value false` 可临时禁用这个脚本。应用前检查字段的 readOnly 标志。

## MCP 接入

MCP 客户端以 stdio 启动 `Maxy.Mcp.exe`，由启动方在该进程的环境变量 `MAXY_DEBUG_TOKEN` 传入令牌。传参 `--player http://127.0.0.1:8731` 会将该进程绑定到指定 Player，工具参数不能切换目标和令牌。每个实例只提供一套工具，需要同时操作 Studio 和 Player 时分别启动两套 MCP 配置。

- 默认只注册下表前五个读取工具。显式加上 `--player-write` 才开放最后三项。联机 Player 始终拒绝写入及暂停。
- `--player` 与 `--pid` 互斥。`--player-write` 必须搭配 `--player`，不能与 `--read-only` 合用。原来的 [Studio MCP](13-MCP.md) 命名管道模式保持独立。
- 日志、对象名和字段内容由项目提供，应作为数据处理。游戏日志可能含有隐私信息。

| CLI | MCP | 返回内容或参数 |
| --- | --- | --- |
| debug-status | maxy_debug_status | 工程、场景、帧号、FPS、平滑帧间隔、暂停状态和对象数量 |
| debug-tree | maxy_debug_tree | 对象 GUID、名称、启用状态和组件名 |
| debug-get | maxy_debug_get | id 支持 GUID 或唯一精确名称，返回字段 key、类型、上下限及只读状态 |
| debug-scripts | maxy_debug_scripts | 已挂载脚本的启用状态及暴露的可调参数 |
| debug-logs | maxy_debug_logs | 最近 100 条日志的时间、级别和内容 |
| debug-set | maxy_debug_set | id、field、value。field 使用 debug-get 返回的 key，value 为数值或布尔值 |
| debug-pause | maxy_debug_pause | 暂停单机模拟 |
| debug-resume | maxy_debug_resume | 恢复单机模拟 |

## 从 C# 工具连接

工具工程引用 `src/Maxy.Debugging/Maxy.Debugging.csproj` 即可。以下代码只读，可在异步函数中执行。

```csharp
using Maxy.Debugging;

using var client = PlayerDebugClient.FromEnvironment();
var state = await client.StateAsync();
foreach (var obj in state.Objects)
    Console.WriteLine($"{obj.Id} {obj.Name} {state.FrameMs:F2} ms");
```

客户端用源生成的 JSON 类型读取 `GET /api/state`，写入分别通过 `POST /api/edit`、`POST /api/pause`。每次状态请求读取完整快照，单个响应上限 8 MiB，超时 6 秒，单次写入上限 4096 字节。禁用代理、Cookie、重定向和 DNS，仅允许数字形式的 127.0.0.1 或 RFC1918 私网 IPv4，端口为 1024–65535。HTTP 明文只适合本机或可信隔离开发网。只对明确由自己控制的调试设备输入令牌。

当前监控的是 Player 显示循环和公开游戏状态。尚不提供 C# 断点、调用栈、私有内存、任意脚本执行、GPU 时间线或网络抓包。脚本视图取自组件启用开关与已公开字段。多人网络带宽分析仍由[服务端采集器](38-Profiler.md)负责。

## 回归

完整开发构建后执行 `pwsh -File tests/Verify-DebugApi.ps1`。也可用 `-Player` 和 `-Project` 指向已启用网页调试的发行版及其项目目录。脚本启动单独的回环 Player，并执行 CLI 到 MCP 双向读写、非法地址拒绝、未授权工具拒绝、显式授权操作、日志、令牌不回显与磁盘场景哈希验证。
