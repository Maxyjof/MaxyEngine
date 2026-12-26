# UI 面板关键帧与状态切换

用 `UiAnimator` 控制屏幕面板或世界跟随标记的 X、Y 偏移。坐标使用逻辑像素，正方向为右和下。世界跟随面板保留原有的目标和局部高度，动画只改变投影后的偏移。每个实例使用独立的播放器，多个实例可以共用同一份 `UiClip`。

## 让指南从右侧滑入

[海岸指南](62-UIAssets.md)的游戏会话 `Tour` 已有进入动画。以下代码演示如何扩展状态。修改示例时保留原有的 `CreateSign();` 调用，复用已有的 motion 字段和 Step 中的 Tick。示例假定设计器中指南的初始 X、Y 为 0。

```csharp
private UiAnimator? motion;

public void OnUiReady(GameUI.Root root)
{
    BindUI(root);
    motion = new UiAnimator(guide,
        new UiClip("进入", [
            new UiKey(0, 320, 0),
            new UiKey(.32, 0, 0)
        ], next: "悬浮"),
        new UiClip("悬浮", [
            new UiKey(0, 0, 0),
            new UiKey(.8, 0, -4),
            new UiKey(1.6, 0, 0)
        ], loop: true),
        new UiClip("静止", [
            new UiKey(0, 0, 0),
            new UiKey(.1, 0, 0)
        ]));
    motion.Play("进入");
}
```

在已有的 `Step(Vector2 input)` 顶部每个模拟步调用一次 `motion?.Tick(1d / 60);`。标准模板每秒 60 步。调用者负责传入秒数，因此暂停模拟也会暂停动画。打开指南时可以调用 `motion?.Play("进入");` 重新滑入。若想随时停止浮动并回到原点，调用 `motion?.Play("静止", blendSeconds: .15);`。

## 时间与中断

- 每段动画至少两帧，第一帧从 0 秒开始，时间严格递增。每帧的 X、Y 是相对于面板锚点的绝对偏移。首帧会覆盖面板原有的 X、Y。
- `new UiKey(.2, 0, 12, UiEase.Linear)` 的最后一个参数决定这帧到下一帧的插值。Smooth 平滑进入和退出，Linear 匀速移动，Hold 保持当前值直到下一帧。
- `Play` 立即打断当前状态。不传过渡时长时直接应用新状态首帧。指定过渡秒数时从当前显示位置平滑到新状态首帧，再开始播放。过渡期间也允许打断。
- `next` 表示播完后自动跳转。跨越多段的时间会传给下一段。循环片段用 `loop: true`，末帧和首帧尽量一致以避免回跳。循环片段不允许设置后续状态，自动跳转链不允许成环。
- `Stop()` 立即停止并保留当前位置。播放结束后也会停在最后一帧。停止时 `State` 为 null，`IsPlaying` 为 false。
- `clip.Sample(seconds)` 可计算一轮动画中任意时刻的偏移。超出范围取最近端点，不更改面板。
- 运行时可见性由游戏代码控制，隐藏后如继续调用 Tick，时间仍会前进。已有的 FadeMs 独立负责面板的透明度过渡。移除运行时 UI 实例后，游戏应停止更新它的播放器并释放自己的引用。

目前关键帧在 C# 中创建，未提供时间轴编辑器、任意属性轨道或混合树。

## 测试

在仓库根目录运行 `dotnet run -c Release --file tests/Verify-UiAnimation.cs --artifacts-path work/ui-animation`。覆盖关键帧采样、连续切换、循环、打断、错误配置和不同面板的状态隔离。
