# R24 键帽文字遮挡

R24 基线为 `c83627f9`。核对了 GLM-H12-020、H12-022、H12-151 和 H13-101 的场景与渲染改动，实际 R24 场景的键帽材质由本次集成修复。

现有 `TextMesh` 共用一个按世界深度渲染的字形材质。键帽字面贴合键面，材质以微小深度偏置防止字形和键面闪烁。材质读取字体图集的透明度和现有文字颜色。字体图集重建时，实验场景驱动会更新共享材质的纹理。[Unity 2022.3 深度测试](https://docs.unity3d.com/2022.3/Documentation/Manual/SL-ZTest.html) · [字体图集重建事件](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Font-textureRebuilt.html)

## 实际场景验证

Unity 2022.3.62f3c1 Direct3D 11。两版均加载同一十指实验场景并使用场景自带相机。像素对照通过切换键面深度标记的颜色识别完全被手覆盖的像素，手的轮廓处仍可见的部分按实际采样保留。初始版本复现失败，修复后 **6/6** 通过，退出码 0。

| 视角 | 修复前穿透像素 | 修复后穿透像素 | 修复后可见字形像素 | 截图 |
| --- | ---: | ---: | ---: | --- |
| 第一人称 | 2521 | 0 | 4620 | [修复前](first-person-before.png) · [修复后](first-person-after.png) |
| 第三人称 | 774 | 0 | 3520 | [修复前](third-person-before.png) · [修复后](third-person-after.png) |

十个指尖各按一次 Q，双手并发输入得到 `al`。左中指和右食指联动时，两种视角下裸露腕掌最大实测接合间距约 0.000182 毫米。[基线复现 XML](baseline-expected-failure.xml) · [测试 XML](playmode.xml) · [十指输入](ten-finger-input.json) · [双手输入](bilateral-input.json)
