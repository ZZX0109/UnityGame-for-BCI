# A3 H06 解剖腕路径审查 — 2026-12-08

## 范围与精确来源

本记录只读审查已验收 H06 候选是否符合 A3 运动要求。生产基线为 `a0fb6473cadd44de2255b57c502783893540dea2`。已核对 H06-110 `b454bd60ea0d13323f372c9654fc060ba555802b`、H06-111 `681bc06dfa2c37c940b2ae8c7591e00cfaf15ab9` 的祖先关系，以及 H06-122 `388d041128765b27f35d47ac33fcbdbd5b3bd6be`（公开 H06-122 分支头）。本审计没有导入或修改候选运行时代码。

## 已确认的路由路径

H06 的 `NeuralifeDemoController.SubmitWrist` 会把逐侧腕部位置和四元数写入授权手动帧（H06-122 的 `NeuralifeDemoController.cs:415-440`）。R20 基线的 `HandInputRouter.ApplyAuthorized` 合成手指控制，只将 `composition.Controls` 交给 `HandRigDriver.ApplyRoutedControls`；腕部姿态则单独发布到最终输出通道（`HandInputRouter.cs:998-1046`）。Router 的授权输入 Provider 暴露该最终腕部姿态，`TryGetTrackedWrist` 可将它读出（`HandInputRouter.cs:259-293, 725-766`）。随后 `ControllerHandPair.RenderMeasured` 把姿态交给 `FirstPersonWrist.ApplyCalibratedWristPose`（`ControllerHandPair.cs:160-180`），其 `ApplyPose` 调用 `transform.SetPositionAndRotation`（`FirstPersonWrist.cs:31-77`）。

因此软件腕部帧会经 Router 管理的最终输出到达场景腕部显示变换。`HandRigDriver.ApplyRoutedControls` 仍是 20 通道手指写入器（`HandRigDriver.cs:533-540`）。

## A3 解剖运动缺口

H06 的 `AnatomicalWristMotionMapper.ComposeCommand` 把 PS 扭转、FE 摆动和 RU 摆动合成为一个四元数（H06-122 的 `AnatomicalWristMotionMapper.cs:115-131`）。`AnatomicalWristLabController.SubmitNext` 将完整四元数作为 `SubmitWrist` 的腕部旋转提交（`AnatomicalWristLabController.cs:166-207`）。下游将结果写入 `FirstPersonWrist.transform`；在审查的路径中，没有向 Elena 前臂骨骼或手臂求解器单独提交 PS 的指令。按当前实现，PS 改变的是腕部位置的手部根姿态。这不符合项目要求：旋前/旋后应表现为前臂旋转，而非腕部自由度。

实验场景序列化的 `axisProvenance` 为 `software-reference`。`AnatomicalWristCalibration.Neutral(side)` 对左右手都使用 `TwistAxis = +X`、`FlexionAxis = +Z`（`AnatomicalWristMotionMapper.cs:37-48`）；这不是逐侧测得的前臂轴。

r3 PlayMode 测试会解析实例化的 `hand.R_02` 骨骼并采样骨骼与输入之间的误差，但只断言位置误差、旋转误差为非负值（H06-122 的 `AnatomicalWristLabTests.cs:365-408`）。它没有验证目标 PS 角是否引起前臂旋转，也没有规定输入到骨骼的误差上限。断开 Driver 的负例检查的是手指骨骼，不是前臂 PS 响应。

## 已保存的测试证据

H06-122 提交中保存的 PlayMode XML 为 10/10 通过，EditMode XML 为 722/722 通过。这些是候选提交中的历史结果，本次审查没有重新运行 Unity。H06-122 中对应 XML 文件的 SHA256：

| Evidence | Result | SHA256 |
| --- | ---: | --- |
| `evidence/GLM-H06-122/results-r3-playmode.xml` | 10/10 | `798abf8634847abc4c10ef196d2d84a0f67e15563bb41dc6f74f9b4e9c28d539` |
| `evidence/GLM-H06-122/results-r3-editmode.xml` | 722/722 | `144c999695715ee910573d68ccbfb1755fc63d202a4782a3b636709a3d3661b7` |

## 审查结论与后续验收证据

H06 上游任务状态仍为 `ACCEPTED`；本次静态审查不修改该记录。A3 仍未关闭：已验收的腕部命令路径没有单独驱动前臂 PS，现有历史测试也未确立左右手解剖轴和目标到骨骼的误差限值。

关闭缺口时，应在现有 Router 授权下将 PS 路由到前臂/手臂旋转输出，并让 FE/RU 保留在腕部输出。随后使用未预设的单独 PS 输入和混合角度输入验证 Elena 左右手，在同一坐标系记录前臂/腕部目标值和实际变换，定义误差上限与负例；待获得下一次 Unity 验证周期授权后，保存新的 EditMode/PlayMode XML 和轨迹 SHA256。
