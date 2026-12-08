# Elena 裸露前臂和腕部

在 Unity 2022.3.62f3c1 打开 [NeuralifeUpperLimbLab.unity](../../Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity)，进入 Play Mode，使用左右手的关节控制。相机切换可查看第一人称和第三人称。需要显示运动目标时开启「显示诊断标记」。

## 实际资产

- 双手 Prefab 删除原有两个织物袖口节点。全身 Prefab 裁切毛衣所在的单个服装子网格，保留躯干片、原材质、裤子和鞋。
- 裸露轮廓来自现有 MPFB 人体皮肤横截面。模型保留自然收窄和肌肉截面，并在腕部加入约 1 毫米的桡侧与尺侧起伏。原始 Elena GLB、左右手 Prefab 与人体 FBX 保留。
- 切面在附加的 Elena 显示网格里保留原始顶点索引、手指蒙皮、原生骨骼和绑定矩阵。两处接缝精确重用源网格边。腕掌一侧复用 Elena 原始影响骨权重，前臂一侧继续受现有前臂骨控制。裸露部分共用同一皮肤材质，掌面与前臂近景的纹理细度略有差异。
- 带完整骨架的角色可独立控制腕与前臂。仅有手腕输入的双手 Prefab 显示同源的短前臂，随各自现有手腕运动；这个 Prefab 没有额外的肘关节输入。
- 使用 **Neuralife → VirtualHand → Refresh Bare Forearms on Saved Prefabs** 可重建派生网格并保留现有 GUID。源码与输出资产的署名见 [Elena 资产说明](../../Assets/VirtualHand/Models/ElenaFF/ATTRIBUTION.md)。完整输入、授权及手指骨骼控制继续由原有组件提供。

## Unity 验证

2026-12-08 在实际已保存场景中，通过现有上肢控制器、Host 和 Router 投入仿真关节指令，采样 1,322 帧。该轮覆盖左右独立腕部运动、双侧镜像动作、腕屈伸、桡尺偏、前臂旋前旋后、连续切换以及手指联动。

| 读回指标 | 实际结果 |
| --- | ---: |
| 腕掌两侧最大接合边间距 | 0.000862 mm |
| 前臂两侧最大接合边间距 | 0.000578 mm |
| 单侧指令期间另一侧手腕最大位置变化 | 0.181 mm |
| 左右食指相对各自手腕的位移 | 87.14 mm / 87.14 mm |

目标场景的现有第一、第三人称切换均已出图。测试直接对烘焙后的渲染顶点做帧间读回，表中间距描述接合边。视觉检查使用下列真实 Unity 输出。

- [左右手背及掌面、双视角和动作对比](views.jpg)
- [连续动作录屏](motion.gif)
- [实际测量](motion.json) · [测试回执](test-receipt.json)

复现时在 Test Runner 的 PlayMode 运行 `BareForearmSkinPlayModeTests.SavedSkinStaysJoinedDuringAuthorizedBilateralMotion`。如需图片与 JSON，使用有图形设备的 Editor 并设置 `NEURALIFE_BARE_WRIST_EVIDENCE` 指向输出目录。原 Git 锁文件固定的 `com.neuralife.upper-limb-core` 校验 SHA 为 `49143f0b8c3b893e768ac0fb9d17e22c34b61ce3`。本机首次下载连接超时，验证从本机缓存读取并逐文件比对此 Git 对象；提交保留原依赖清单及锁文件。
