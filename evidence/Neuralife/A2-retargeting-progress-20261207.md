# Neuralife A2：26 关节到 20 控制通道

日期：2026-12-07
状态：**部分完成，尚未验收**。独立逐关节算法已加入显式候选模式；旧映射保持默认。EditMode 714 项通过；PlayMode 与生产基线的 17 项失败完全相同。真实 Elena 场景、真实光学追踪、左右手运动质量仍未通过验收。

## 固定版本与审计边界

| 项目 | 精确版本 |
| --- | --- |
| 生产基线 | `ZZX0109/UnityGame-for-BCI` `a0fb6473cadd44de2255b57c502783893540dea2` |
| 人体追踪参考 | `ZZX0109/UnityGame-for-BCI` `50a69610f9e31c1f588e11db49360a1c883a38ef` |
| 管理基线 | `ZZX0109/BCI-Game` `1cb689992dc5201bf4270dc0ecc9c94c66c58833` |
| A2 工作分支父提交 | `a0fb6473cadd44de2255b57c502783893540dea2` |

A1 的精确提交对象、历史 XML 和当前 refs 对账见 [A1-baseline-audit-20261207.md](A1-baseline-audit-20261207.md)：公开 H06-122 ref 精确指向验收 SHA，H06-110/111 是其祖先；这组提交仍未进入 R20。H05-104 精确候选仍不在公开 H05 分支历史。未导入候选提交。

## 变更范围

- `Assets/VirtualHand/Scripts/Runtime/Tracking/HandJointRetargeter.cs`：原 `FillControls` 及原辅助函数已逐字恢复为生产基线实现；新增 `FillIndependentControls` 和 `HandJointRetargetingMode`，用于对照逐关节候选。
- `Assets/VirtualHand/Scripts/Runtime/Tracking/XRHandsPoseProvider.cs`：新增序列化模式选择，默认 `LegacyPerFingerCurl`。两种模式每帧只选择一个 20 通道向量，并沿现有 Provider → Router → Driver 链写入。
- `Assets/VirtualHand/Tests/Editor/HandJointRetargeterChannelTests.cs`：同一合成输入下逐通道比较旧、新映射，并输出逐帧轨迹。
- `Assets/VirtualHand/Tests/PlayMode/R12FirstPersonRuntimeTests.cs`：验证候选模式下单个追踪关节到单个通道的 Provider/Router 路由。
- 没有改动 `NeuralifeDemoController`、`VirtualHandHost`、`HandInputRouter` 或 `HandRigDriver`，没有增加第二写入链。

## 20 通道与骨骼映射

表中“候选测量”说明 `IndependentJointAngles` 的几何输入；生产默认映射仍按基线 `FillControls` 行为产生数值。目标骨名来自 R20 Native Rig ControlBinding。R20 资料对左右侧导出的路径均含 `R` 后缀；实际左侧轴向、符号和姿态误差尚未在 Elena 场景确认，故此表是资产声明映射，不代表左右实测通过。

| 通道 | 控制量 | 候选输入关节/几何 | 声明的 Elena 目标骨 |
| ---: | --- | --- | --- |
| 0 | 拇指 CMC 屈曲 | Palm–ThumbMetacarpal–ThumbProximal（CMC 代理） | `thumb_base.R_03` |
| 1 | 拇指 MCP 屈曲 | ThumbMetacarpal–ThumbProximal–ThumbDistal | `thumb_01.R_08`、`thumb_02.R_09` |
| 2 | 拇指 IP 屈曲 | ThumbProximal–ThumbDistal–ThumbTip | `thumb_03.R_010` |
| 3 | 拇指对掌 | ThumbMetacarpal→ThumbProximal 相对 ThumbMetacarpal→IndexMetacarpal | `thumb_base.R_03` |
| 4 | 食指 MCP 屈曲 | IndexMetacarpal–IndexProximal–IndexIntermediate | `index_01.R_017` |
| 5 | 食指 PIP 屈曲 | IndexProximal–IndexIntermediate–IndexDistal | `index_02.R_018` |
| 6 | 食指 DIP 屈曲 | IndexIntermediate–IndexDistal–IndexTip | `index_03.R_019` |
| 7 | 食指展开 | Index 与 Middle 近端指节方向的掌平面有符号夹角 | `index_01.R_017` |
| 8 | 中指 MCP 屈曲 | MiddleMetacarpal–MiddleProximal–MiddleIntermediate | `middle_01.R_025` |
| 9 | 中指 PIP 屈曲 | MiddleProximal–MiddleIntermediate–MiddleDistal | `middle_02.R_026` |
| 10 | 中指 DIP 屈曲 | MiddleIntermediate–MiddleDistal–MiddleTip | `middle_03.R_027` |
| 11 | 中指展开 | Palm→MiddleMetacarpal 相对中指近端指节方向 | `middle_01.R_025` |
| 12 | 无名指 MCP 屈曲 | RingMetacarpal–RingProximal–RingIntermediate | `ring_01.R_033` |
| 13 | 无名指 PIP 屈曲 | RingProximal–RingIntermediate–RingDistal | `ring_02.R_034` |
| 14 | 无名指 DIP 屈曲 | RingIntermediate–RingDistal–RingTip | `ring_03.R_035` |
| 15 | 无名指展开 | Middle 与 Ring 近端指节方向的掌平面有符号夹角 | `ring_01.R_033` |
| 16 | 小指 MCP 屈曲 | LittleMetacarpal–LittleProximal–LittleIntermediate | `pinky_01.R_041` |
| 17 | 小指 PIP 屈曲 | LittleProximal–LittleIntermediate–LittleDistal | `pinky_02.R_042` |
| 18 | 小指 DIP 屈曲 | LittleIntermediate–LittleDistal–LittleTip | `pinky_03.R_043` |
| 19 | 小指展开 | Ring 与 Little 近端指节方向的掌平面有符号夹角 | `pinky_01.R_041` |

候选屈曲由关节旋转方向与下一段骨方向的夹角得到，默认 90° 映射到 0..1。展开以 0.5 为中立，默认映射 ±10°；对掌以 0.5 为中立，依据拇指第一段朝向食指掌骨的几何关系估算，不表示指尖接触。缺测关节保留对应 fallback 通道。以上角度、方向和中立点仍需用实际双手骨骼校准。

## 验证结果

### EditMode

最终代码按 Unity 测试程序集分别运行，完整覆盖 714 项；三份原始 XML 均为全通过：

| 程序集 | 结果 | XML |
| --- | ---: | --- |
| `Neuralife.VirtualHand.Tests` | 664/664 | [A2-editmode-main-final.xml](A2-editmode-main-final.xml) |
| `Neuralife.VirtualHand.Editor.Tests` | 49/49 | [A2-editmode-editor-final.xml](A2-editmode-editor-final.xml) |
| `VirtualHand.AvatarMeshRegionBuilder.Editor.Tests` | 1/1 | [A2-editmode-avatar-final.xml](A2-editmode-avatar-final.xml) |

**合计 714/714。** 主程序集包含 5 个候选通道 EditMode 测试。

### PlayMode

当前完整回归在提交 `2e8ae0ea651c3714a3f2a95d14b921f775239d27` 上执行（Unity 2022.3.62f3c1，PlayMode 全程序集）：119 项，102 通过、17 失败。生产基线 `a0fb6473cadd44de2255b57c502783893540dea2` 为 117 项，100 通过、17 失败；失败用例名称集合 SHA256 均为 `84f7d609d67691430a0d41e226f471d5e0cb6b0782ca9e199774d2197f98e449`（将失败用例 fullname 按字典序以 LF 拼接、不附加末尾换行后计算），新增/消除失败均为 0。新增双手候选路由与单关节候选路由用例均通过。结果见 [A2-playmode-full-rerun-20261207.xml](A2-playmode-full-rerun-20261207.xml)，基线见 [A1-playmode-baseline.xml](A1-playmode-baseline.xml)。

相同的 17 项基线失败为：9 项 Demo 未注册 Build Settings；1 项 R12 source epoch 预期状态不符；1 项 R19 `FingerTransfer_RebasesOnceAndKeepsOneBinding`；6 项 R20 场景因 `MissingCollider` 无法完成初始化。特别是 `JointControlAuthorizedInputMovesRealElenaBone` 受相同 `MissingCollider` 阻塞，故本轮没有证明真实 Elena 场景下的骨骼驱动验收。

R20 PlayMode 的堆栈将异常定位在 Hub 启动复位路径：`NeuralifeDemoController.Start → EnterMode → ClearModeState → PhysicalGraspLabDriver.ResetLab → RestoreBodies → ApplyProfile`。EditMode `PhysicalGraspSceneTests` 已验证 3 个序列化刚体/碰撞体 profile 有效；尚未确认为什么运行时复位阶段的 collider/Rigidbody 校验失败，因此不把它描述成已定位的静态场景引用缺失。

### 候选算法的同输入对照

- 单通道路由：PlayMode 合成追踪将 IndexIntermediate 旋转输入送入候选 Provider，断言仅 Index PIP 通道变化、其余 Index 屈曲通道不动，且场景只有一个 Router。该测试通过；它验证注入数据的软件链路，不是光学设备或真人测量。
- 双手候选路由：定向 PlayMode 用例加载 `Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab`，用合成输入同时驱动左 IndexIntermediate 45° 与右 MiddleIntermediate 36°。同一 `XRHandsPoseProvider → VirtualHandHost → HandInputRouter → HandRigDriver` 链路中，左通道 5 输出 0.50 并使实际 `index_02` 骨骼转动，右通道 9 输出 0.40 并使实际 `middle_02` 骨骼转动；跨侧目标通道为 0，每侧每帧最多一次 Router 写入，场景仅有一个 Router。定向 XML 为 1/1 通过。输入是 Unity 合成夹具，不是真人、光学设备或完整 NeuralifeDemo 场景测量。
- R19 `FingerGaiting` 隔离回放：生产基线 1/1 通过；早期候选替代默认映射时 0/1，通过同一 Unity replay 输入的回放轨迹显示姿态控制数组改变并触发 `FingerGaiting_TwoCyclesKeepOneBindingAndExactMasks` 失败。此结果促使保留旧映射为默认；当前候选实现保留为显式模式，尚未证明通过该场景验收。
- R19 `CylinderRotationX` 候选隔离测试 1/1 通过。

R19 文件的 `source_type=REPLAY`、`physics_source=UNITY_SIMULATION`，坐标为 `WORLD_AND_RIGID_PALM_LOCAL`，长度/角度/时间单位分别为 m/rad/s；均为 Unity 合成回放，不是人体测量。

## 逐帧轨迹、单位与 SHA256

主对照轨迹 [A2-synthetic-control-trace.ndjson](A2-synthetic-control-trace.ndjson) 有 19 行。每行包含 26 个追踪关节（1..26；0 是 Invalid 哨兵）、有效位、有效关节位置和 xyzw 四元数、同一帧旧/新映射各 20 个控制值。位置单位为 `synthetic_unity_unit`，输入扰动角为度，控制值为归一化 0..1。来源字段为 `Unity EditMode synthetic fixture`。这不是人体测量数据。

| 文件 | SHA-256（GitHub 文件内容；按仓库 LF 规范化） |
| --- | --- |
| `A1-baseline-audit-20261207.md` | `26a71822f9e6e339127d4b00ea2ecb28c8d6eae1f270cad4e004c1824cc534c5` |
| `A2-editmode-main-final.xml` | `03029fef473a07a86c97b0319cad26675957da4e62e360191a9f3f759b0d5816` |
| `A2-editmode-editor-final.xml` | `d7c4c6baba850807e8eb9f8ec27dae3afe35c7e21f3d822f4734b9773f6e04a0` |
| `A2-editmode-avatar-final.xml` | `c434cd29722115fc70e19c92c8ac2376ccd7669c7cd0ac40e928bc089e6e9208` |
| `A2-playmode-ab-verified.xml` | `1d626ae44f3d7e99181f44c8d1f3299fb93d076f415718c47ff26d5353fc5dbd` |
| `A2-playmode-full-rerun-20261207.xml` | `dcb8d7f77171318849c736daad738f4857ca7790f55593c54cbfad213ea3ac8f` |
| `A2-synthetic-control-trace.ndjson` | `857bb2fb0ae3dbc36d37be4992d65004cb7efbe4cdf42d0d6b5db19e9f6c054a` |
| `A1-fingergait-isolated.ndjson` | `5facfcfa12d4816f427acae41c3675035cae52b00d71335ff87250a89df8a4b1` |
| `A2-fingergait-isolated.ndjson` | `0598e946ca81583de55aa22e51437f6c8c0993ac1dd8ab339a56ea8bfb950e51` |
| `A2-isolated-CylinderRotationX.ndjson` | `13983e8fd07f998dbfa47d4e4fb2d4e7833c3b2d30cbf1638db8836d8681547f` |
| `A2-r19-gait-isolated.xml` | `220bed2902927ce098b30f9c2e9d09f90710699f41ddbf2f214e3dc994e42bbe` |
| `A2-candidate-route-isolated.xml` | `1698788f1c3a4955191ae97b595b07fe5b95ea18107aca51bc960b44b9695d0d` |
| `A2-bilateral-candidate-playmode.xml` | `1bb360c770b3eb2fce1b06900150dcff319b9b07405d56248f272a8a93399830` |

## 运动质量指标状态与口径

本阶段尚未实现逐帧质量采集器。下表固定后续口径，当前值均为“未测”；不得从合成回放推断真人结果。左右手分别统计，除非该指标注明双侧比较。

| 指标 | 参考坐标 / 单位 | 分母 | 数据来源 | 测量层级 | 当前值 |
| --- | --- | --- | --- | --- | --- |
| 26 关节有效率 | 每手 26 个追踪关节，无量纲/% | 帧内预期 26 关节 | 输入帧 validity 位 | Provider 输入 | 未测真人 |
| 20 通道控制误差 | 控制向量空间，归一化 0..1 的 RMS | 帧内有定义目标的有效通道数，最多 20 | 目标向量与 Router 实际提交向量 | Provider/Router 边界 | 未测 |
| 指尖位置误差 | Palm-local，m | 有效目标指尖数，最多每手 5 | 追踪目标与 Elena 指尖世界变换换算至 palm-local 后的欧氏距离 | 骨骼输出 | 未测 |
| 关节旋转误差 | 关节局部参考系，rad（可换算 °） | 有效且有目标姿态的关节数 | 目标四元数与骨骼实际四元数的 geodesic 距离 | 骨骼输出 | 未测 |
| 手指协同误差 | 20 通道归一化空间，RMS | 有效通道数，最多 20 | Synergy 解码目标与输出控制向量 | Decoder/Router 边界 | 未测；Synergy 未接入此阶段 |
| 非目标关节位移 | Rig-local，m | 未被目标控制关联的有效骨骼数 | 基准姿态与当前骨骼变换 | 骨骼输出 | 未测 |
| 控制延迟 | 输入源时间戳到 Router 提交时间戳，ms | 接收并提交的帧数 | source timestamp 与提交时间 | Provider→Router | 未测；当前注入源无硬件时钟同步 |
| 运动抖动 | Router 控制一阶差分按帧间隔归一，normalized/s RMS | 有效相邻帧通道差分数 | 已提交控制向量及时间戳 | Router 输出 | 未测 |
| 失追恢复时间 | 每侧单调时钟，s | 失追 episode 数 | validity 首次丢失至连续 3 帧有效且重新提交 | Provider/Router | 未测真人 |
| 双侧串扰 | 对侧 20 通道归一化输出差，RMS | 对侧有效通道数，最多 20 | 单侧输入扰动前后另一侧提交向量 | 双侧 Router | 未测 |
| IK 成功率 | 目标空间，无量纲/% | 可达性已判定的有效请求数 | IK solver 的成功/失败状态 | IK 求解器 | 未测；多指 IK 未接入此阶段 |
| IK 不可达率 | 目标空间，无量纲/% | 有效目标请求数 | IK solver unreachable 状态 | IK 求解器 | 未测；多指 IK 未接入此阶段 |

## 限制与下一步

1. A1 后续远端复核（见 [A1-baseline-audit-20261207.md](A1-baseline-audit-20261207.md)）确认 H06-122 精确验收 SHA 已公开，且 H06-110/111 是其祖先；这组提交仍未进入 R20 `a0fb6473`。H05-104 精确候选仍未出现在公开 H05 分支历史，且保持 REVIEW_PENDING。H06 链涉及另一执行者维护的 NeuralifeDemoController，公共文件冻结期间不导入。
2. A2 的独立候选没有在真实左右 Elena Prefab 上校准轴向、符号、角度范围或指尖误差。当前的 Unity 回放/合成输入不能代替光学设备或真人。
3. R20 PlayMode 的真实 Elena 集成测试被基线已存在的 `MissingCollider` 阻断；本阶段没有改动受保护的公共控制器链去规避它。
4. 多指 IK、Synergy、真实光学接入、腕部空间姿态、左右串扰、失追恢复指标和逐帧质量采集尚未完成。A3–A8 仍待实施。
5. 新增的校准 20 通道写入合约及定向用例见 [A2-calibrated-pose-contract-followup-20261207.md](A2-calibrated-pose-contract-followup-20261207.md)，实现提交为 `6255291d034b0c804e7ef1400c652ca9c9d7f43a`。由于调度仍是 `SAFE_STOP`，该用例尚无执行结果或 XML。
6. 独立模式现提供逐通道帧有效性，并在部分关节持续缺失时按已接受帧数渐退到中立姿态；实现提交为 `8f3b684a903e4a3da0dbd06d423195a2a6682c4d` 与 `9502b3e5b7fee17ee1793912fbd6d992a8b2e373`。详情和口径见 [A2-channel-validity-recovery-followup-20261207.md](A2-channel-validity-recovery-followup-20261207.md)。定向测试仍未运行，释放耗时尚未按真实设备时间戳校准。
7. 独立候选现在可逐侧采集输入中立姿态，将屈曲归零并把展开/对掌中心化；参考按通道完整度、source 和 tracking-origin 生命周期管理。代码与未运行的定向用例见 [A2-neutral-pose-calibration-followup-20261207.md](A2-neutral-pose-calibration-followup-20261207.md)，实现提交为 `3b6f27867fe782049d3ad56da6ffd8068a9bfb6e`。这仍是软件候选，尚无 Unity XML 或实际 Elena 场景证据。
8. 对 Elena 原始 GLB 和 Unity 导出的左右手权重做了只读静态审查，记录见 [A2-elena-skin-weight-audit-20261207.md](A2-elena-skin-weight-audit-20261207.md)。每手 16,330 顶点、69 根骨骼，权重归一化与索引有效；每手 3,509 个顶点在多个手指骨骼组有正权重。这是静态分布，不证明动态串扰或权重缺陷，仍需实际双手 Prefab 的受控运动证据。
