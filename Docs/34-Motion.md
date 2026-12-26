# 屏幕 GI 的逐对象运动重投影

## 如何使用

在 Studio 打开 Sandbox，启用实时 GI、屏幕追踪和降噪。运行后移动访客，或旋转任一带父级的对象。场景视图与游戏视图分别保存自己的上一帧，Player 使用同样的提交路径。网络试玩在玩家位置更新时也提交访客运动范围。Player 验证报告的 `MotionObjectCount` 表示提交的对象数，`MovingObjectCount` 表示其中本帧存在有效位姿变化的数量。

项目可以返回 `MotionMesh`。它继承 `List<Vertex>`，使用 `BeginFrame()` 清空顶点和运动记录。向 Objects 按顶点顺序追加 `new ObjectMotion(node.Id, start, count, world)`。每个 ID 在一帧内唯一，范围按三角形对齐且互不重叠。world 是将模型顶点变为当前世界坐标的矩阵。已变形的顶点或换过拓扑的模型应使用新的 ID。普通顶点列表会继续使用相机重投影。

## 实现

- 网格使用世界坐标。每个渲染器按 Guid 匹配上帧位姿，计算当前世界坐标到上帧的变换。CPU 存储每个对象的矩阵，GPU 在半分辨率按可见采样点求运动矢量，无需额外全屏速度纹理。
- 顶点着色器按顶点范围查找槽位。屏幕 GI 不透明路径借用颜色的 alpha 通道，网格覆盖层只写 RGB。屏幕追踪把槽位转存到法线打包值的高字节，合成时恢复完全不透明。透明预览不使用槽位。
- 降噪器先把位置和法线变换到上一帧，再投射到上帧相机。历史采样点同时通过对象槽位、深度与法线检验才参与累积。重排对象时使用上一帧槽位。新对象、顶点数变化和不可逆变换会拒绝历史。邻域滤波也按槽位隔离。
- 未标注表面和前 192 个对象之外的范围只做相机重投影。这个上限让 uniform 保持在 Vulkan 保证的 16 KiB 以内。启用虚拟几何排页后由于顶点顺序会变化，暂时也只做相机重投影。尚未覆盖骨骼、布料、局部顶点变形，动态光照变化仍受时域累积延迟影响。

## 实测与复现

在仓库根目录执行下列命令。截图都来自 Vulkan 读回。测试会覆盖目标目录下的 tracked、replacement、scene 三个同名 PNG。

```powershell
dotnet run -c Release --file tests/Verify-MotionGI.cs -- work/motion
dotnet run -c Release --file tests/Verify-ScreenGI.cs
```

运动测试在 NVIDIA GeForce RTX 4050 Laptop 和 Intel Iris Xe 上通过。961 × 541 画面中，面板向右移动 4 米、旋转 0.37 弧度并改变提交顺序。移动后面板中心 60 × 60 区域中，3600 个像素的累积样本数超过 6，原位置为 0，静止参照为 3600。随后在同一位置仅替换 GUID，旧历史被拒绝。该测试检验重投影命中与失效，不表示所有场景的残影均已消除。

`Renderer.ShowMotionHistory` 仅用于诊断。tracked.png 中绿色表示复用了历史，越亮代表累积越长。replacement.png 中重置对象显示红色。scene.png 显示正常颜色。RTX 4050 另跑原有屏幕 GI 回归，32 帧红通道平均时间方差由 13.2662 降至 0.2255，遮挡、跳切、尺寸变化和探针回退通过。
