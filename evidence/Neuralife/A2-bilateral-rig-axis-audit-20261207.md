# Neuralife A2：Elena 双侧骨骼与旋转轴静态对账

日期：2026-12-07
状态：静态资产审计；未运行 Unity；不构成双侧运动验收。

## 精确版本与来源

| 项目 | 精确标识 |
| --- | --- |
| 生产基线 | `a0fb6473cadd44de2255b57c502783893540dea2` |
| A2 候选代码树（审计时） | `a30e513fd66b4ae4c0473e23356b4dc3c5a99063` |
| Native profile GUID | `4bb3abbb17fc02447b5fbfb277dc3ce0` |
| Imported Elena model GUID | `d408a0916afd87c4ab831e603864d54e` |
| Right prefab GUID | `eb7b1c39537c77148bc2751297aee97d` |
| Left prefab GUID | `714ae2fc76729e34b82899778196734d` |

`FirstPersonHands.prefab` 中右手引用 Right prefab GUID，左手引用 Left prefab GUID。两个 prefab 都引用同一个 imported model 和 `ElenaNativeRig_R.asset`；没有独立 `.L` Native profile。右手 imported model 实例 X scale 为 `+0.10439009` 且 `_isMirrored=0`；左手为 `-0.10439009` 且 `_isMirrored=1`。因此两个实例内的骨骼名称都保留 `.R_` 后缀，左侧由模型实例反射得到。

## 20 控制通道映射

Native profile 有 20 个不同 control 值、21 条 ControlBinding 记录。骨名取自 profile 与 `HandRigDriver.NativeFlexControlForName`。下表把控制器辅助骨、实际指骨以及端点骨都列出；同通道不代表这些骨是独立人体自由度。

| 通道 | 控制语义 | Runtime 驱动的 Elena Transform | 轴来源 |
| ---: | --- | --- | --- |
| 0 | 拇指 CMC 屈曲 | `thumb_base.R_03` | Native clip delta |
| 1 | 拇指 MCP 屈曲 | `thumb_Ctrl_01.R_05`, `thumb_01.R_08`, `thumb_Ctrl_02.R_06`, `thumb_02.R_09` | 两组成对的 Native clip delta |
| 2 | 拇指 IP 屈曲 | `thumb_Ctrl_03.R_07`, `thumb_03.R_010`, `thumb_tip.R_048` | 各骨的 Native clip delta |
| 3 | 拇指对掌 | `thumb_base.R_03` | 当前拇指端点朝食指端点的几何对齐；姿态相关，无固定轴 |
| 4 | 食指 MCP 屈曲 | `index_base.R_012`, `index_Ctrl_01.R_014`, `index_01.R_017` | Native clip delta |
| 5 | 食指 PIP 屈曲 | `index_Ctrl_02.R_015`, `index_02.R_018` | Native clip delta |
| 6 | 食指 DIP 屈曲 | `index_Ctrl_03.R_016`, `index_03.R_019`, `index_tip.R_044` | 各骨的 Native clip delta |
| 7 | 食指展开/内收 | `index_01.R_017` | 实例掌平面与相邻指方向求轴 |
| 8 | 中指 MCP 屈曲 | `middle_base.R_020`, `middle_Ctrl_01.R_022`, `middle_01.R_025` | Native clip delta |
| 9 | 中指 PIP 屈曲 | `middle_Ctrl_02.R_023`, `middle_02.R_026` | Native clip delta |
| 10 | 中指 DIP 屈曲 | `middle_Ctrl_03.R_024`, `middle_03.R_027`, `middle_tip.R_045` | 各骨的 Native clip delta |
| 11 | 中指展开/内收 | `middle_01.R_025` | 实例掌平面与相邻指方向求轴 |
| 12 | 无名指 MCP 屈曲 | `ring_base.R_028`, `ring_Ctrl_01.R_030`, `ring_01.R_033` | Native clip delta |
| 13 | 无名指 PIP 屈曲 | `ring_Ctrl_02.R_031`, `ring_02.R_034` | Native clip delta |
| 14 | 无名指 DIP 屈曲 | `ring_Ctrl_03.R_032`, `ring_03.R_035`, `ring_tip.R_046` | 各骨的 Native clip delta |
| 15 | 无名指展开/内收 | `ring_01.R_033` | 实例掌平面与相邻指方向求轴 |
| 16 | 小指 MCP 屈曲 | `pinky_base.R_036`, `pinky_Ctrl_01.R_038`, `pinky_01.R_041` | Native clip delta |
| 17 | 小指 PIP 屈曲 | `pinky_Ctrl_02.R_039`, `pinky_02.R_042` | Native clip delta |
| 18 | 小指 DIP 屈曲 | `pinky_Ctrl_03.R_040`, `pinky_03.R_043`, `pinky_tip.R_047` | 各骨的 Native clip delta |
| 19 | 小指展开/内收 | `pinky_01.R_041` | 实例掌平面与相邻指方向求轴 |

另有一个非 20 通道的辅助映射：`hand.R.001_011` 使用控制号 `-2`，由食指/中指/无名指/小指 MCP 通道 4、8、12、16 的平均值驱动。它不是可独立设置的掌弓输入。

## Native 屈曲轴

下表对所有由 0–2、4–6、8–10、12–14、16–18 控制的屈曲骨，以及辅助映射 `-2` 的掌骨，计算 `qDelta = inverse(openLocal) * closedLocal`，并按最短角度解取单位轴。轴分量无量纲；角度是 profile open→closed delta，单位为度。左手复用相同 profile 和骨骼本地 delta；因左 prefab 根 X 缩放为负，实际左手世界轴会随镜像层级、腕姿态和父骨姿态改变。表格没有把静态 profile 轴冒称为真人或运行时世界轴。

| 通道 | 骨骼（相同轴的节点合列） | 本地轴 XYZ | open→closed 角 |
| ---: | --- | --- | ---: |
| -2 | `hand.R.001_011` | `(0.0061, -0.1086, -0.9941)` | 6.93° |
| 0 | `thumb_base.R_03` | `(-0.4844, 0.3946, -0.7808)` | 10.31° |
| 1 | `thumb_Ctrl_01.R_05`, `thumb_01.R_08` | `(0.3201, 0.6388, -0.6997)` | 82.95° |
| 1 | `thumb_Ctrl_02.R_06`, `thumb_02.R_09` | `(0.5039, -0.3621, -0.7842)` | 39.03° |
| 2 | `thumb_Ctrl_03.R_07` | `(-0.0128, 0.2529, -0.9674)` | 27.85° |
| 2 | `thumb_03.R_010` | `(-0.0375, 0.2527, -0.9668)` | 28.33° |
| 2 | `thumb_tip.R_048` | `(-0.0925, 0.6514, -0.7531)` | 10.29° |
| 4 | `index_base.R_012` | `(0.0162, -0.4844, -0.8747)` | 11.55° |
| 4 | `index_Ctrl_01.R_014`, `index_01.R_017` | `(-0.0375, -0.0260, -0.9990)` | 49.12° |
| 5 | `index_Ctrl_02.R_015`, `index_02.R_018` | `(-0.0605, -0.0321, -0.9977)` | 93.21° |
| 6 | `index_Ctrl_03.R_016`, `index_03.R_019` | `(0.0293, 0.0967, -0.9949)` | 81.70° |
| 6 | `index_tip.R_044` | `(0.0809, 0.1462, -0.9859)` | 18.35° |
| 8 | `middle_base.R_020` | `(0.1303, -0.1362, -0.9821)` | 11.54° |
| 8 | `middle_Ctrl_01.R_022`, `middle_01.R_025` | `(0.0315, -0.0133, -0.9994)` | 53.34° |
| 9 | `middle_Ctrl_02.R_023`, `middle_02.R_026` | `(0.0006, 0.0306, -0.9995)` | 94.74° |
| 10 | `middle_Ctrl_03.R_024`, `middle_03.R_027` | `(0.1056, -0.0572, -0.9928)` | 69.87° |
| 10 | `middle_tip.R_045` | `(-0.2368, -0.0163, -0.9714)` | 18.39° |
| 12 | `ring_base.R_028` | `(0.0042, 0.2115, -0.9774)` | 11.54° |
| 12 | `ring_Ctrl_01.R_030`, `ring_01.R_033` | `(0.0944, 0.0645, -0.9934)` | 63.04° |
| 13 | `ring_Ctrl_02.R_031`, `ring_02.R_034` | `(0.0110, 0.0513, -0.9986)` | 77.77° |
| 14 | `ring_Ctrl_03.R_032`, `ring_03.R_035` | `(-0.0385, -0.0766, -0.9963)` | 66.96° |
| 14 | `ring_tip.R_046` | `(-0.6683, -0.0753, -0.7400)` | 18.35° |
| 16 | `pinky_base.R_036` | `(-0.0414, 0.5422, -0.8393)` | 11.55° |
| 16 | `pinky_Ctrl_01.R_038`, `pinky_01.R_041` | `(0.0941, 0.1478, -0.9845)` | 74.55° |
| 17 | `pinky_Ctrl_02.R_039`, `pinky_02.R_042` | `(0.3611, -0.0220, -0.9323)` | 57.31° |
| 18 | `pinky_Ctrl_03.R_040`, `pinky_03.R_043` | `(0.0731, 0.1234, -0.9897)` | 39.42° |
| 18 | `pinky_tip.R_047` | `(0.2019, -0.1866, -0.9615)` | 18.24° |

`HandRigDriver.ApplyNative` 在 open pose 上按 0–1 控制值插值这些 quaternion delta。Spread 轴由 `CacheNativeSpreadAxes` 用实例掌法线与邻指“远离”方向求得，再转换到各 MCP 本地坐标；Thumb opposition 用当前拇指/食指端点向量计算 FromTo 对齐。因此 spread 和 opposition 只有运行时动态轴，无法从静态 profile 给出固定每侧数值。

## 双侧与非目标联动限制

- 现有 `FirstPersonPrefabTests.BothAnatomicalWristsReachTheirGripPosesInAHostWithoutTheDemo` 检查左右 `IsMirrored`、腕部目标位置及掌横向方向；该源测试不逐通道比较两侧的旋转误差。
- 已有 A2 定向 PlayMode 证据使用合成追踪，证明左食指 PIP 与右中指 PIP 可经既有 Provider→Host→Router→Driver 链分别驱动实际 Elena 骨骼；它不证明真人测量或两侧所有旋转轴校准。
- 当前 profile 中 `hand.R.001_011` 掌部骨骼映射到 `-2`，由通道 4、8、12、16 的平均值驱动。掌部骨骼没有独立输入通道，不能据此声称存在独立掌弓控制；非目标骨位移仍需逐帧量化。`-3` 是代码对未识别动画骨的全局屈曲回退值，本 profile 的非中性骨未使用它。Driver 在公共所有权冻结中，本轮不改它。
- Unity 管理器当前为 `SAFE_STOP`，未运行本审计新增的测试、构建或实际 Elena 场景，因此此静态对账不替代 EditMode/PlayMode XML 或双手运行证据。

## 文件哈希

| 文件 | SHA-256 |
| --- | --- |
| `Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset` | `B4613801530DFFA5517289BD058E979F6B8EF5109B26BDA4BB15FF3AF9606EF9` |
| `Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab` | `7F68D05E21CC7328574F220DE51426C69F6E9BE1340DA19D6758CCEAF36F7DBB` |
| `Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab` | `5FC52C133B72EC7695EF59C9D4166F39D152A9CF84B0A6615EB94AAA172351E6` |
| `Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab` | `102241BDF56BB22C274E693AFFF45B7DDF3915730F4A8BA4B02D9FF7811DC349` |
| `Assets/VirtualHand/Scripts/Runtime/HandRigDriver.cs` | `A0669AAAAF37C4711E693F0D6ED29B07EF5556A8CEAD10EA80B2C0E1AF2C5059` |
| `Assets/VirtualHand/Scripts/Runtime/ElenaNativeRigProfile.cs` | `37D962C2DDD9F6EC09CC7CBF7E597953397A4CB1C3F49E38C601783C45F3EE83` |
| `Assets/VirtualHand/Tests/FirstPersonPrefabTests.cs` | `FCDC4A5A4C2F297D844842E93C07E2A4DC26DB9CA699B21A9A454A0B9C4C3159` |
