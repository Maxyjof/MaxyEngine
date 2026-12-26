# Vulkan 设备选择与 Intel 核显实测

> 本文保留早期测试数据。当前四级几何与磁盘预取见 [新版实测](49-Streaming.md)。

Maxy 的 Vulkan 渲染器可按设备名片段选择显卡。默认优先选择兼容的独显，其次为集显。同类设备优先选择同时具备图形和计算能力的队列。要求 Vulkan 1.3、动态渲染和支持采样的 D32 深度附件。

## Windows 驱动卸载

双人试玩退出时曾出现 Windows 事件 1000，异常 0xc0000005 指向已卸载的 nvoglv64.dll，驱动 32.0.15.6094。在 NVIDIA 560.94 上，Renderer 现请求 Windows 将已加载的驱动模块保留到进程结束。Vulkan 设备和实例仍正常销毁。修正后连续两轮直连、中继及新项目双人启动和退出验证通过。这是特定驱动的应对措施，尚未通过长时间压力测试。

## 指定当前进程的 GPU

在 PowerShell 从仓库根目录运行。只影响当前终端及其子进程，无需修改系统设置。

```powershell
$saved = $env:MAXY_VULKAN_DEVICE
try {
    $env:MAXY_VULKAN_DEVICE = 'Intel'
    dotnet run -c Release --file tests/Verify-Devices.cs
    if ($LASTEXITCODE) { throw 'GPU selection failed' }
    & ./src/Maxy.Studio/bin/Release/net10.0/win-x64/Maxy.exe
} finally {
    $env:MAXY_VULKAN_DEVICE = $saved
}
```

空字符串或未设置表示自动选择。匹配不区分大小写，过滤后仍按默认优先级选卡。环境变量只在构造 Renderer 时读取。没有符合条件的设备时会报告筛选值和已枚举的设备名称，避免选错显卡导致测试结果失真。设备名完全相同的两块卡暂时无法分别指定。

直接调用库时，可使用 `new Renderer(allowRayQuery: true, deviceName: "Iris")` 覆盖环境变量。传入 null 或空字符串恢复自动选择。检查 `Adapter`、`SupportsRealtimeGI`、`SupportsRayQuery` 了解实际结果。该设置针对 Maxy 的三维渲染，桌面 UI 合成仍由 Avalonia 和系统决定。

## 硬件与验收

Windows x64、.NET 10，使用 vulkaninfo --summary 记录硬件和驱动。设备测试先排除不存在的设备，再对每个设备连续绘制红、绿三角形，读取中央像素，验证绘制、颜色变化和读回。

| 设备 | Vulkan | 驱动 | 红色画面 RGB | 绿色画面 RGB | Ray Query |
|---|---|---|---|---|---|
| Intel Iris Xe Graphics | 1.4.309 | 101.6733 | 108, 2, 3 | 2, 124, 3 | 不支持 |
| NVIDIA GeForce RTX 4050 Laptop GPU | 1.3.280 | 560.94 | 108, 2, 3 | 2, 124, 3 | 支持 |

下列九组离屏测试均在 Intel 核显上执行。数字来自单次运行，时间包含当时的系统负载。

| 测试 | 实测结果 |
|---|---|
| Pbr | 金属度和粗糙度变化符合预期，左右高光质心分别为 -18.23 和 18.23 像素 |
| Lighting | 960×540，轻量、缓存 GI、动态 GI 的 GPU 中位耗时分别为 0.329、0.788、1.674 ms |
| ProbeChanges | 开口场景更新 2466 / 16384 个探针，关门更新 3024 个，均与完整计算逐像素一致 |
| Cascades | 36 m 处红色增益 137，远层更新 2560 个探针，近层 0 个 |
| ScreenGI | 32 帧红色通道方差由 13.2743 降到 0.2254 |
| MotionGI | 位移 4 m、旋转并重排对象后，移动区域 3600 / 3600 采样点保留历史，原位置 0 个。替换对象后清除旧历史 |
| Reflections | 软件反射、第二次镜面命中与反射阴影通过，优先硬件时自动回退，跳过硬件专项 |
| VirtualGeometry | 1280×720、370688 个三角形。异步准备期间首次直接绘制 22.619 ms，含后台准备至首个虚拟几何帧 1137.618 ms，命中缓存。纯磁盘路径读取 2024 页，RGB 平均绝对误差为 0 |
| GeometryLighting | 几何裁剪后仍检测到视野外的遮挡、间接光及软件反射，硬件反射专项跳过 |

GPU 时间不包含最终读回。虚拟几何的首次直接绘制和准备完成时间是 CPU 侧墙钟耗时。这里没有 AMD 或移动设备实测，仍需在目标硬件及其驱动上执行相同测试，移动端还需适配宿主。

## 复现命令

双显卡机器可以运行 `dotnet run -c Release --file tests/Verify-Devices.cs -- Intel NVIDIA`。单卡机器仅传入对应的设备名。以下脚本保存截图与原始日志，每次使用新目录。

```powershell
$saved = $env:MAXY_VULKAN_DEVICE
try {
    $env:MAXY_VULKAN_DEVICE = 'Intel'
    $output = New-Item -ItemType Directory -Path ("work/devices-" + [guid]::NewGuid().ToString("N"))
    foreach ($suite in 'Devices','Pbr','Lighting','ProbeChanges','Cascades','ScreenGI','MotionGI','Reflections','VirtualGeometry','GeometryLighting') {
        $options = if ($suite -notin 'Lighting','Devices') { @('--', $output.FullName) }
        dotnet run -c Release --file "tests/Verify-$suite.cs" @options 2>&1 |
            Tee-Object (Join-Path $output "$suite.log")
        if ($LASTEXITCODE) { throw "Failed $suite" }
    }
} finally {
    $env:MAXY_VULKAN_DEVICE = $saved
}
```
