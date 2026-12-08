# R24 裸露腕部场景迁移

在 Unity 2022.3.62f3c1 打开 [DexterousInputLab.unity](../../Assets/VirtualHand/Experiments/DexterousInputLab/Scenes/DexterousInputLab.unity)，进入 Play Mode。此场景将双手 Prefab 展开保存，因此已迁移场景中的两个袖口节点和掌部渲染引用。重新生成十指实验时，现有生成器会从更新后的 `FirstPersonHands.prefab` 读取裸臂资产。

R24 集成沿用 GLM-H06-120 的生成器入口和默认选项。默认生成使用裸露 Elena 皮肤，旧袖口只由显式诊断选项生成。实验场景的 Host、Router、控制输入和键盘、钢琴接线沿用原 R24 实现。

## 实际场景验证

2026-12-08，Unity 2022.3.62f3c1 Direct3D 11 PlayMode 运行三项定向检查，3/3 通过，退出码 0。双视角验证通过现有软件回放控制层同时旋转左右腕并弯曲左中指及右食指，直接对两个腕掌接合边的蒙皮顶点配对读回。

| 视角 | 两腕最大接合间距 | 左中指相对腕位移 | 右食指相对腕位移 | 实际相机截图 |
| --- | --- | --- | --- | --- |
| 第一人称 | 0.000135 mm | 75.5 mm | 69.7 mm | [初始](first-person-rest.png) · [联动](first-person-flexed.png) |
| 第三人称 | 0.000134 mm | 73.3 mm | 67.7 mm | [初始](third-person-rest.png) · [联动](third-person-flexed.png) |

两个视角下左右腕各转动约 12°。前臂和掌部的纹理在近景中可辨认轻微过渡。原 Host 接线及独立食指采样通过同一批测试。

[R24 集成测试 XML](r24-integration-playmode.xml) · [首次迁移回执](r24-test-receipt.json)

在 Unity Test Runner 运行 `R24BareForearmScenePlayModeTests.BothSceneViewsShowJoinedWristsDuringBilateralFingerMotion` 可复核。如果需要输出原始相机截图，在启动带图形设备的 Editor 前将 `NEURALIFE_R24_BARE_WRIST_EVIDENCE` 指向输出目录。
