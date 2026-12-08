# R24 裸露腕部场景迁移

在 Unity 2022.3.62f3c1 打开 [DexterousInputLab.unity](../../Assets/VirtualHand/Experiments/DexterousInputLab/Scenes/DexterousInputLab.unity)。此场景把双手 Prefab 展开保存，因此它单独迁移了原来的两个袖口节点和掌面渲染引用。新增的裸露前臂使用同一套 Elena 皮肤、网格和骨骼路径，沿用当前场景内两只手的腕部输入。此交付不增加键盘、钢琴或手势功能。

定向 PlayMode 检查 2/2 通过。两只手仍由原 Host 和 Router 管理，两个场景采样器仍能解析 Elena 指尖。从原有回放路径单独弯曲食指后，采样器读到了相应指尖的运动。

[测试回执](r24-test-receipt.json)
