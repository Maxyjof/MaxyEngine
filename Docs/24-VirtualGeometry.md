# 虚拟几何体与实时 GI 的边界

**早期设计评估。** 当前实现与验证见[虚拟几何与六阶段联测](31-VirtualGeometry.md)。 Maxy 当前无需开启虚拟几何体即可使用实时 GI。本次没有引入第三方代码或新依赖。建议先优化静态网格的存储和提交方式，等高面数场景实测显示几何处理成为瓶颈后，再引入按簇选择细节和流式加载。

## 当前代价

[Renderer.Draw](../src/Maxy.Graphics.Vulkan/Renderer.cs) 接收按三角形展开的世界空间顶点。每个顶点含位置、颜色、金属度、粗糙度和法线，共 44 字节。常规动态绘制将这段数据复制到映射缓冲区，静态快照可以复用，主视图和开启的阴影通道通过非索引绘制复用它。若一次提交一百万个三角形，仅这次顶点复制就约 132 MB。此处是数据量估算，未测得对应的帧耗时。

[实时 GI](../src/Maxy.Graphics.Vulkan/Environment.cs) 也使用这份几何数据。未来若只把相机可见的三角形交给 GI，转动相机会让屏幕外的墙突然失去遮挡作用，反弹光也会随视角跳变。阴影、间接光和相机应分别选择各自需要的几何。

## 建议验证顺序

1. **复用静态网格。** 导入时生成局部空间顶点、索引、包围盒和内容版本，显存常驻基础网格。多个实例只更新各自的变换。保留现有动态顶点流，供程序生成几何使用。让导入器自动维护可重建缓存，移动灯光或调整曝光不触发网格重建。
2. **先测普通索引绘制。** 使用普通 Vulkan 索引绘制和实例视锥剔除建立基线。单独记录 CPU 组装、上传字节数、主通道和阴影耗时、GI 更新次数、最终图像回读耗时。用同一场景、相机路径和分辨率比较中位数与 P95。
3. **再试按簇选细节。** 将静态三角形分成小簇，导入时按组简化并记录保守误差。运行时按投影后的像素误差选择层级，非等比缩放要放大误差上界，组边界要防止裂缝。先用 CPU 选簇验证结果，再测计算着色器剔除和间接绘制。轻量模式保留普通索引绘制，两种路径共用资产和材质。
4. **独立维护光照几何。** 给每个网格保留稳定、较粗的光照代理，优先保留薄墙和开口。实例移动时标记新旧包围盒影响的区域。测试镜头转离彩色墙时反弹光是否稳定、屏幕外遮挡物移动后阴影是否更新。只有在显存预算确实不足时才评估分块流送，缺页期间保留常驻的粗层级。

## 公开资料和许可

| 参考 | 对 Maxy 的价值 |
| --- | --- |
| [Epic 官方概览](https://dev.epicgames.com/documentation/en-us/unreal-engine/nanite-virtualized-geometry-in-unreal-engine) · [SIGGRAPH 2021 深入讲解](https://advances.realtimerendering.com/s2021/) | 了解从导入、层级选择到细粒度流送的完整过程。仅用于原理研究。 |
| [meshoptimizer](https://github.com/zeux/meshoptimizer) · [clusterlod.h](https://github.com/zeux/meshoptimizer/blob/master/demo/clusterlod.h) | 两者均为 MIT。优先试用网格索引优化与简化，随后用配套的单头文件示例评估簇层级。可在导入工具侧用窄 C 接口封装，C# 播放器只读生成的数据。 |
| [Scthe/nanite-webgpu](https://github.com/Scthe/nanite-webgpu) | MIT。可对照实例与簇两级剔除、软件光栅化和远景替代物。演示模型有独立许可。 |
| [three-virtual-geometry](https://github.com/elad12390/three-virtual-geometry) | [MIT](https://github.com/elad12390/three-virtual-geometry/blob/main/LICENSE)。参考按像素误差调节细节和比较不同视角的测试方法。 |

实际引入库时应锁定版本并保留对应版权和许可文本。WebGPU 示例的性能数据不能推算 Maxy Vulkan 在桌面或移动设备上的帧率。
