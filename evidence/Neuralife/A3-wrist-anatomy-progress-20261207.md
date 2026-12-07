# Neuralife A3：双侧腕部解剖姿态进展

状态：**进行中，尚未通过阶段验收**。

## 基线与分支

- A3 精确基线：`48cbfc1a76da440c8b58ec41e2a9e7c8106bf73c`（A2 双手候选路由提交）。
- 隔离分支：`codex/neuralife-a3-wrist-20261207`。
- A3 原始候选实现提交：`776e486ac83c2613057ff329c5ffd092e2186215`；本次场景修正、轨迹导出与验证证据提交：`ecb5b161bb355e3b5cccbb327acfcf2366015920`。
- Unity：`2022.3.62f3c1`。
- 已验收来源：H06-111 `681bc06dfa2c37c940b2ae8c7591e00cfaf15ab9`；H06-122 `388d041128765b27f35d47ac33fcbdbd5b3bd6be`。候选及其原始测试 XML 的审计记录见 [A1 基线审计](A1-baseline-audit-20261207.md)。
- H06-122 精确候选父提交 `b9f3d2f62112909373cf05134703d2189667ba78` 的抓握场景改动已核查；最终没有保留其刚体参数修改。最终场景从 A3 基线 Blob `29dc7c59edd8be454b3ddf40e52db644cacac800` 恢复，仅把三个物理体根节点移出隐藏组，最终 Blob `b7c70a8620d9be09854a0fad1e3807f7107256b4`。

## 本阶段文件差异

- 新增 `AnatomicalWristMotionMapper`、13 项 EditMode 测试、双侧腕部实验控制器、实验场景构建器和独立程序集。
- 新增 `AnatomicalWristLab.unity`，PlayTests 程序集增加腕部实验程序集引用，Build Settings 增加该诊断场景。
- 更新 `PhysicalGraspLab.unity`，把三个 `PhysicalGraspBody` 根节点从 `ReusableContactTargets` 移到场景根层，保持世界姿态；恢复 A3 基线抓握刚体参数。
- 扩展 `AnatomicalWristLabTests`，导出四条软件腕部命令的授权快照与 Elena 腕骨读回 CSV；测试只暂停 demo 自动保持输入以便采样，仍经 `SubmitWrist → Host → Router → HandRigDriver`。
- 没有改动受保护的 `NeuralifeDemoController`、`VirtualHandHost`、`HandInputRouter` 或 `HandRigDriver`。

## 控制与骨骼映射

| 侧别/通道 | 参考系与单位 | 方向约定 | 写入目标 |
| --- | --- | --- | --- |
| 左腕 PS（前臂旋前/旋后） | 左侧独立校准；右手系前臂局部轴；UI 度数转弧度 | 默认软件参考轴 `+X`；右手中立坐标中正值为旋前 | 左 `ElenaHand_L` 的腕节 `hand.R_02`，通过授权 `SubmitWrist` |
| 左腕 FE（屈曲/伸展） | 同上；neutral quaternion 为单位四元数 | 默认轴 `+Z`；正值屈曲（掌侧） | 同上 |
| 左腕 RU（桡偏/尺偏） | 同上 | `Cross(+X,+Z)=+Y`；正值尺偏 | 同上 |
| 右腕 PS / FE / RU | 右侧独立状态与校准；同一明确标注的 `software-reference` 默认约定 | 与左侧共用轴约定；尚未用左右 Elena 骨骼读回确认符号 | 右 `ElenaHand_R` 的腕节 `hand.R_02`，通过授权 `SubmitWrist` |
| 20 个手指控制通道 | 沿用 A2 的 0–19 控制向量与 Elena 目标骨映射 | 本阶段腕部提交保留同一授权输入通道中的手指控制 | A2 映射表见 [双手重定向进展](A2-retargeting-progress-20261207.md) |

四元数组合顺序固定为 `NeutralLocal * PS * FE * RU`，每个通道 ROM 为 ±135°，分解残差上限 `1e-3 rad`。控制器按左右侧分别维护校准与读回状态；命令经 `SubmitWrist` 提交，代码未增加 Transform 直写链。当前生产资产缺少可验证的前臂骨读回，因此来源标签是显式 `software-reference`，不代表骨骼实测轴。

## 场景故障与修正

最初 10 项定向 PlayMode 都在共同 SetUp 中失败，路径为 `_lab.demo.EnterMode(JointControl) → ClearModeState → PhysicalGraspLabDriver.ResetLab → RestoreBodies → PhysicalGraspBody.ApplyProfile`。原因是 `NeuralifeDemoController.ApplyDemoPresentation()` 会禁用 `ReusableContactTargets`，而 `object-202-cube`、`object-303-cylinder`、`object-101-sphere` 三个物理体根节点当时位于该组下；它们运行时 `activeInHierarchy=false`，导致 `Collider.attachedRigidbody` 为空并被判为 `MissingCollider`。

最终场景修正只移动这三个物理体根节点，并保持世界姿态。H06-122 父提交带来的额外刚体质量/场景参数没有保留；带该组参数的全量回归曾引入 R19 物理抓握失败。恢复 A3 基线参数后，定向腕部与 R19 抓握聚合用例均通过。最终场景 Blob 为 `b7c70a8620d9be09854a0fad1e3807f7107256b4`。

## 验证结果

| 检查 | 结果 | 证据 SHA-256 |
| --- | --- | --- |
| H06-111 EditMode | **13/13 通过** | XML（LF 规范化 UTF-8）：`05FD35169994D9E24D6DBE85B9CBF6028371C979D165D53C25BBB31210903FF9` |
| A3 腕部定向 PlayMode | **10/10 通过** | XML：`DA961DCE81BC3E691C614BE8227A7D9FD566B55F1C21E1C1F4A018C96E0BBC32` |
| 软件轨迹导出 PlayMode | **1/1 通过** | XML：`835EFFE8C0940DBE1EB0C3886730E34CD7857EF0E983B15F30055B809AB7648C` |
| R19 物理抓握场景聚合用例 | **1/1 通过** | XML：`BA34B14762E686135FD17092C72027B513C96FEF61470B71D5A961D5122158F3` |
| 完整 PlayMode | **119/130 通过，11 失败** | XML：`C2A8443828A4E860F5CAC45159F19A043162860E36FE599553CF8E77199DCF6F` |
| 软件腕部轨迹 CSV（4 样本） | 已导出 | CSV：`D518221C072794098CD15CAE64374FB25A3C1CE1B49423DDB9ECF23DCE87A651` |

完整 PlayMode 的 11 个失败项与此前回归已知失败相同，没有新增失败：`Carry_CompletesWithContinuousRestInsideDropZone`、`GloveReplay_IdentifiesAssistedDisplayAndRestoresPreview`、`Handoff_LToR_TransfersOwnershipWithoutDrop`、`Handoff_RToL_TransfersOwnershipWithoutDrop`、`ManualPinch_BothHandsHaveOpposingPadContact`、`RealReplay_CarriesAndHandsOffThroughSavedButtons`、`SavedDemo_NativeSpreadMovesOnlyItsFingerInBothDirections`、`SavedDemo_PlaysEachGloveClipOnNativeHands`、`SavedScene_WiringSurvivesPlayMode`、`RealUpdateAcceptsBothSidesAndExplicitSameSourceEpochs`、`FingerTransfer_RebasesOnceAndKeepsOneBinding`。此前额外失败的 `PhysicalGraspLabScenePlayModeTests.ProductionScene_AllRequiredScenariosTerminateAndExport` 在基线刚体参数与场景层级修正后通过。

轨迹文件：[软件腕部轨迹](A3-wrist-trajectory-software-20261207.csv)。四条命令覆盖右腕混合角、左腕混合角、右腕复合角和左腕中立位；记录来源 ID、输入/路由 epoch 与 revision、目标/已接受角、API 输入位姿、`hand.R_02` 场景腕骨世界位姿、20 个控制值和控制器原始诊断误差。文件元数据明确为 `real_human=false`、`optical=false`、`tracking_replay=false`。CSV 中输入位置以 API 米为单位，骨骼位置为 Unity 世界单位，四元数顺序为 `xyzw`；原始位置/旋转比较未做人体坐标系标定，不能作为准确率结论。

H06-122 候选自身历史 10/10 XML 属于其原始父树，其中公共 `NeuralifeDemoController` 与当前生产基线不同；本报告只引用本隔离 A3 树实际运行的 XML，不把历史 XML当作当前结果。

## 限制与后续门槛

- 当前腕部角度仍采用显式 `software-reference` 轴约定；没有真实前臂坐标校准，也没有光学或人体追踪输入。CSV 是软件命令与 Unity 场景骨骼读回，不是人体测量。
- CSV 中左右场景手均记录到 `hand.R_02` 实例骨骼，但需完成左右解剖轴校准和坐标原点换算后，才能解释为可比较的空间精度指标。
- 全量 PlayMode 仍有上述 11 个既有失败；报告保留确切 XML，不能视为全套验收通过。
- 本阶段没有修改受保护的 `NeuralifeDemoController`、`VirtualHandHost`、`HandInputRouter`、`HandRigDriver`。A3 仍需与公共控制器集成的精确验收 SHA 对齐，并完成实际追踪输入、坐标校准、左右骨骼对照和其余阶段验收，状态保持进行中。
