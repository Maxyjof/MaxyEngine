# Maxy MCP · 操作打开的 Studio

MCP 客户端启动 Maxy.Mcp.exe，通过标准输入输出发送 MCP 请求。这个进程再通过当前 Windows 用户的本地命名管道联系 Studio，命令在编辑器 UI 线程执行。它读取打开的场景，包括未保存的编辑。无窗口运行请参考 [Maxy CLI](14-CLI.md)。

两种入口共用 Maxy.Automation 的对象查询、字段写入与场景验证。Studio 保管选择、播放、撤销和保存行为。游戏运行库不需要引用 MCP SDK，游戏发行包也不需要启动此服务。

## 连接

1. 用 PowerShell 7 在源码目录执行 `./Develop.ps1 -BuildOnly`。启动 `src/Maxy.Studio/bin/Release/net10.0/win-x64/Maxy.exe` 并打开可信项目。
2. 打开「编辑 → 偏好设置 → MCP 连接」，勾选「允许本机 MCP 客户端连接」，保存。默认关闭连接与编辑权限。此设置属于编辑器，当前安装打开其他项目时同样生效。
3. 点击「复制 MCP 配置」可获取带安装路径和示例技能目录的 JSON。按当前勾选的权限生成只读或可编辑配置。也可以在支持 stdio 的客户端手动配置下列程序。不同客户端外层配置格式可能不同。这里使用本机开发目录，移动后应同步调整路径。

```json
{
  "mcpServers": {
    "maxy": {
      "command": "D:/Rider_Workspace/MaxyEngine/src/Maxy.Studio/bin/Release/net10.0/win-x64/Tools/Mcp/Maxy.Mcp.exe",
      "args": ["--read-only"]
    }
  }
}
```

4. 调用 `maxy_status` 确认 PID、项目、当前是否在运行，以及 Studio 侧是否允许修改。只有欢迎窗口时没有场景连接。服务按每次请求发现已启用的唯一实例。使用多个窗口时，请在偏好设置中查看目标 PID，并在参数中加入 `"--pid", "12345"`，将 12345 改为实际值。编辑器重启后应检查 PID。
5. 需要写入时，同时移除客户端参数 `--read-only` 并在 Studio 勾选「允许客户端修改编辑器内容」，保存后重启客户端的 MCP 服务。客户端只读模式只列出五个工具，即使直接请求写工具也会拒绝。编辑器自身还会再次检查权限。权限适用于该 Windows 用户运行的本机程序，请只向信任的客户端开放。

工具与技能列表可在 Studio 未运行时查询。此时调用编辑器工具会返回未连接错误。连接超时为 3 秒，响应超时为 15 秒。超时后应先重新查询状态，避免重复执行已生效的操作。

## 工具

| 工具 | 参数与效果 |
|---|---|
| maxy_status | 编辑器的 PID、活动项目、试玩、暂停、编译、未保存状态与选中对象 |
| maxy_project | 游戏模块、入口场景、可创建对象和已注册组件 |
| maxy_tree | 场景对象与父子关系 |
| maxy_get | `id` 为对象 GUID 或唯一准确名称。返回本地变换、参数和组件 |
| maxy_validate | 检查当前场景与组件合法性 |
| maxy_select | `id` 选中对象 |
| maxy_create_object | `kind` 必填，可给 `name` 与 `parent` |
| maxy_set | `id`、`field`、`value`，可选 `component`。字段可为 X、Yaw、Name、对象自定义字段、脚本属性或 enabled |
| maxy_add_component、maxy_remove_component | `id` 和组件键 `component` |
| maxy_undo、maxy_redo | 使用当前场景的编辑历史 |
| maxy_save | 保存当前编辑场景到磁盘，包含之前尚未保存的手工修改 |
| maxy_play、maxy_pause、maxy_step、maxy_stop | 开始或继续、暂停、在暂停时单帧步进、停止。脚本编译时可能返回 queued，请使用 status 等待 playing |

优先按 GUID 定位对象。先确认没有其他未完成的编辑或对话框。正常编辑时，修改先进入内存，明确需要持久化时才调用保存。试玩阶段的临时调整会在停止后丢弃。示范请求如下，示例中目标对象为内置 Sandbox 的小小访客。

```json
{"jsonrpc":"2.0","id":11,"method":"tools/call","params":{"name":"maxy_get","arguments":{"id":"小小访客"}}}
{"jsonrpc":"2.0","id":12,"method":"tools/call","params":{"name":"maxy_set","arguments":{"id":"小小访客","field":"MoveSpeed","value":6.0}}}
{"jsonrpc":"2.0","id":13,"method":"tools/call","params":{"name":"maxy_undo","arguments":{}}}
```

## 自定义技能

在客户端的 args 数组加入 `"--skills", "D:/MyMaxySkills"`，目录需要先创建。也可以直接指定开发版 `Tools/Mcp/Skills` 的绝对路径试用 inspect-object 示例。未指定目录时不加载任何技能。项目文件不会自动被当作技能。

在此目录创建 `inspect-object/SKILL.md`，例如

```markdown
---
description: 按名称查看一个对象
---
使用 maxy_tree 查找 {{input}}，重名时询问 GUID。
用 maxy_get 报告变换与组件状态。不要保存或修改场景。
```

- 每个直属子目录对应一个 MCP Prompt。目录名为技能标识，支持 1–64 个英文字母、数字、短横线或下划线。单个文件采用 UTF-8，最大 64 KiB。不会递归搜索，也不会跟随目录内的符号链接。
- 支持可选的单行 description 与正文占位符 `{{input}}`，无需完整 YAML。含占位符时必须传入 input 字符串。
- 每次 `prompts/list`、`prompts/get` 重新读取文件。客户端若缓存列表，请刷新或重连。需要支持 MCP Prompts 的客户端才能在其界面中选择这些技能。
- 获取技能返回一条用户消息，服务器不会自动执行脚本、写文件或操作编辑器。对会影响数据的技能仍应审阅内容及请求。新增可执行工具可扩展 EditorTools 的命令表和 Studio 的 EditorCommand；跨 CLI 和 MCP 的命令可在 SceneCommands 中实现并补测试。

```json
{"jsonrpc":"2.0","id":14,"method":"prompts/get","params":{"name":"inspect-object","arguments":{"input":"小小访客"}}}
```

## 验证与依赖

从仓库根执行 `dotnet run -c Release --project tests/Maxy.Mcp.Checks`，测试实际 stdio 子进程、MCP 初始化、工具发现、当前用户管道、技能参数和只读限制。追加 `-- --live 12345` 能只读检查运行中的指定 Studio。仅在可丢弃的 Sandbox 测试副本中使用 `-- --live-test 12345`，它会创建、修改和撤销对象，启动、暂停、单步并停止试玩，再验证层级还原。测试不会主动保存，但会改变撤销历史。

官方 [MCP C# SDK](https://github.com/modelcontextprotocol/csharp-sdk/releases) 的 ModelContextProtocol.Core 2.5.0，© Model Context Protocol a Series of LF Projects, LLC，采用 [Apache-2.0](https://www.apache.org/licenses/LICENSE-2.0)。随附依赖 Microsoft.Extensions.AI.Abstractions 11.1.0、Microsoft.Extensions.DependencyInjection.Abstractions 11.0.1、Microsoft.Extensions.Logging.Abstractions 11.0.1 与 System.Diagnostics.DiagnosticSource 11.0.1，© Microsoft Corporation，均使用 MIT。许可文本见 [THIRD-PARTY.txt](../THIRD-PARTY.txt)。

协议参考 [MCP Tools](https://modelcontextprotocol.io/specification/2025-11-25/server/tools) 与 [MCP Prompts](https://modelcontextprotocol.io/specification/2025-11-25/server/prompts)。可对照社区项目 [Unity MCP](https://github.com/CoplayDev/unity-mcp) 的编辑器连接方式和 [Godot MCP](https://github.com/Coding-Solo/godot-mcp) 的工程与运行控制。
