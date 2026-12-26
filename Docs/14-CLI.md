# Maxy CLI · 无窗口工程操作

Maxy.Cli 直接加载磁盘中的游戏模块和入口场景。无需运行 Studio 或显示图形窗口，适合自动化测试、检查场景、批量核对字段。若要操作编辑器里尚未保存的对象、选择集或正在运行的会话，请使用连接该窗口的 MCP。

## 第一次运行

在编辑器目录打开 PowerShell 7。开发者可先在仓库根执行 `./Develop.ps1 -BuildOnly`，然后进入 `src/Maxy.Studio/bin/Release/net10.0/win-x64`。开发版需要 .NET 10。

```powershell
$cli = '.\Tools\Cli\Maxy.Cli.exe'
$demo = '.\Projects\Sandbox'
& $cli --help
& $cli project --project $demo
& $cli validate --project $demo
& $cli tree --project $demo
& $cli get --project $demo --id '小小访客'
& $cli step --project $demo --frames 120 --x 1
```

`--project` 接受项目目录或 Game.maxy 文件。必须有编译好的 Bin 游戏模块及其依赖。CLI 不调用 Rider 或自动编译源码，读到的是最后一次安装的模块。只打开可信项目，C# 构造函数和游戏脚本会在当前进程、当前用户权限下执行。CLI 不提供沙箱。

## 从空项目到挂载和调参

下面示例使用本次创建的独立项目目录。创建时必须选择新目录或空目录。默认从 CLI 程序上两级目录查找 Templates/Sandbox，也可用 `--editor-root` 指定有 Templates 的编辑器目录。

```powershell
$game = Join-Path $PWD 'MyCliGame'
& $cli new --project $game
& $cli create-object --project $game --kind Cube --name '平台' --save
& $cli create-object --project $game --kind Torus --name '圆环' --parent '平台' --save
& $cli add-component --project $game --id '圆环' --component Sway --save
& $cli set --project $game --id '圆环' --field Y --value 2 --save

# 不写入场景，先检查输出中的 data.components.Sway.fields.Speed
& $cli set --project $game --id '圆环' --component Sway --field Speed --value 4.5
& $cli set --project $game --id '圆环' --component Sway --field Speed --value 4.5 --save
& $cli step --project $game --frames 60
& $cli set --project $game --id '圆环' --component Sway --field enabled --value false --save
& $cli remove-component --project $game --id '圆环' --component Sway --save
```

| 命令 | 参数和行为 |
| --- | --- |
| new | 创建工程并立即写入文件。此命令不需要 --save |
| project | 显示入口场景、模块名、可创建的预制体种类、已注册脚本和字段默认值 |
| tree | 返回平铺的 data.items 数组。通过 parent 与 id 重建层级，根对象的 parent 为空 |
| get | --id 接受 GUID 或唯一对象名。同名对象必须用 GUID。显示局部变换、项目字段、组件启用状态及应用默认值后的脚本字段 |
| create-object | --kind 必须来自 project 列表，--name、--parent 可选。受游戏规则及唯一对象限制 |
| set | --id、--field、--value。对象可用 Name、X、Y、Z、Pitch、Yaw、Roll、Scale、ScaleX、ScaleY、ScaleZ 和项目定义的字段，如访客的 MoveSpeed。旋转用度，Scale 按比例缩放至指定 X，0.3.4 起 ScaleX/Y/Z 均为检查器中的局部轴值，旧脚本的 Y、Z 乘数需先乘以 Scale |
| add-component、remove-component | --id 和 --component。组件名是注册键，区分大小写 |
| set 配合 --component | --field 选择脚本属性或 enabled。数值用小数点，启用状态用 true 或 false |
| validate | 检查场景结构、模块规则、脚本挂载、组件字段及项目对象参数 |
| step | 新建隔离的试玩会话，按固定步长模拟。--frames 默认 60，可选 1 至 36000。--x、--y 范围各为 -1 到 1，长度超过 1 时归一化。游戏结束时提前停止，返回实际帧数、HUD、提示和结果，不渲染也不保存场景 |

## 保存与进程边界

- 除 new 外，编辑命令默认预览。通过所有校验且指定 --save 后才会调用 Document.Save，以临时文件替换场景。预览生成的新对象 ID 不会保留到下一次调用，请从保存结果取 ID。
- 每次调用都是独立进程，Windows 下保存会独占打开项目清单，Studio 已打开该项目时会拒绝写入。没有三方合并或多命令事务。修改前请先保存并关闭相同项目的编辑器，避免另一个进程用旧副本覆盖新修改。命令执行过程中，用户模块本身仍可产生文件或其他副作用。
- 每次调用向标准输出写一行 UTF-8 JSON，成功时退出码 0，失败时为 1，错误在 error 中。CLI 将游戏的 Console.WriteLine 转向标准错误。项目通过原生库或标准输出句柄直接写入时仍可能产生额外输出。
- Maxy.Automation.SceneCommands 共享场景读取、校验和修改逻辑。它返回候选场景，由 CLI 决定保存，或由 Studio 处理撤销和刷新。引擎类库不引用 CLI 或 MCP。

```powershell
$result = & $cli tree --project $demo | ConvertFrom-Json
if ($LASTEXITCODE -ne 0) { throw $result.error }
$result.data.items | Select-Object id, name, kind, parent
```

自动化回归测试可在仓库根执行 `dotnet run -c Release --project tests/Maxy.Automation.Checks`。
