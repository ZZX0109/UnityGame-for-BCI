# VR 裸手自由度测试

`BareHandFreedomLab.unity` 是一个单场景测试。它在支持 `XR_EXT_hand_tracking` 的 OpenXR 运行时中读取左右手的实测关节，用它们驱动共用模型中带皮肤的手掌、手指和裸露腕部。手部离开追踪范围时，该侧模型会隐藏，角度和手势读数继续根据头显数据独立更新。

1. 连接头显，启用头显的裸手追踪并启动其 OpenXR 运行时。
2. 启动 `BareHandFreedomLab.exe`，或者在 Unity 的 **Neuralife → Bare Hand Freedom → Open Test Scene** 打开场景后播放。
3. 每次只动一根手指的一个指节，观察基部、中节、末节和展角。再分别做张手、握拳、捏合、指向，最后把一只手移出视野，确认该手的读数清空。

腕位置和腕旋转采用头显追踪空间。指节角度来自相邻关节位置，展角相对于掌面方向。拇指三列显示腕至拇指基部的相对角、掌指角和指间角。捏距是拇指尖到食指尖的距离。

Windows 测试包可通过 **Neuralife → Bare Hand Freedom → Build Windows OpenXR Test** 生成。PCVR 串流时需要由电脑端 OpenXR 运行时实际提供手部关节扩展；界面会显示运行时和关节接收状态。

PICO 一体机版可通过 **Neuralife → Bare Hand Freedom → Build PICO APK** 生成。该构建使用 Android ARM64 的 OpenXR 裸手模式，应用 ID 是 `com.neuralife.barehandfreedomlab`。
