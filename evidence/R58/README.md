# R58 验证记录

## 代码范围

- 已验证代码提交：`26752f6cb073be1956c46d040db3b8ff73681c12`。
- 本分支基于 R57 的 Game04 分支提交：`262e37b37f75a164c8ab4360aee48dd4b0deacaf`。
- 解剖坐标系与关节映射源码取自 Game03 R75：`30000d3882f77efc10efe8992165a6f40cf9bfaf`。该 SHA 是 Game03 当时已同步的分支头。
- 新增解剖标志点坐标系构造、肩/肘/前臂/腕关节映射和对应 EditMode 覆盖；扩展十关节弧度输入帧契约。
- 将近伸直 PlayMode 回归测试的输出从 `evidence/R57` 改到 `evidence/R58`，避免覆盖已归档的 R57 结果。

## 测试结果

| 检查 | 结果 | 证据 |
| --- | --- | --- |
| 解剖坐标系与弧度输入契约 EditMode | 21/21 通过 | `editmode-focused.xml` |
| 批处理 PlayMode | 1/2 通过；近伸直测试子进程在 180 秒超时 | `playmode-rig.xml`、`playmode-rig-unity.log` |
| Unity Test Runner 交互式近伸直测试 | 1 项通过、0 项失败；左右侧均完成并通过各自断言 | `playmode-near-extension-unity.jpg`、左右侧 JSON/NDJSON/PNG |
| 全量 EditMode 尝试 | Unity/Mono 在既有 `BlueStyleRendersSceneOcclusionAndRestoresOriginalMaterial` 渲染测试中崩溃，未形成完整 XML；不能视为通过 | `editmode-unity.log` |

批处理 PlayMode 的前臂旋前/旋后骨骼测试通过。近伸直测试在批处理中的 180 秒子进程超时，通过 Unity 编辑器 Test Runner 单测复跑后通过；因此同时保留批处理超时结果和交互式通过证据，不用一项覆盖另一项。

## 近伸直实际骨骼结果

测试目标由已保存 Elena 手臂几何计算，并通过现有 `BilateralUpperLimbController` 作为软件输入提交。5 mm 是该工程回归测试继承的奇异区间阈值，不是临床 ROM。

| 侧别 | 奇异姿态肘部径向距离 | 最大骨段长度漂移 | 最大腕目标误差 | 最大实际腕到 FK 误差 | 对侧肢体漂移 | 恢复方向点积 | 结果 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| 左 | 1.263e-7 m | 1.639e-7 m | 0.000915 m | 2.737e-7 m | 0 m | 0.9999994 | 通过 |
| 右 | 7.138e-8 m | 8.941e-8 m | 0.000970 m | 1.991e-7 m | 0 m | 0.9999995 | 通过 |

左右各执行 3 条命令，均接受并稳定；奇异姿态的 IK 肘屈曲解为 0°，恢复目标回到相同肘部运动分支。输入为模拟软件输入，`hasMeasuredInput` 为 false；这些数据不是患者数据或真实设备效果。

## 元数据与适用范围

- 原测试夹具 JSON 字段 `sourceBaselineCommit` 是遗留硬编码值 `b37e91da3302b8ab2c724442a2b3580a6c91436b`，不是本次执行的代码版本。本次执行使用 R58 工作区中的上述已验证代码，报告以代码提交 SHA 为准。
- Unity 文本日志已将本机用户/项目绝对路径规范化，并脱敏授权状态行；测试结果与堆栈内容保留。
- 本次变更未接入 `NeuralifeDemoHub` 或生产 `FirstPersonFullBody.prefab`。新映射器与实验室测试仍属于隔离的 R58 研发增量，不能称为完整 `UpperLimbRuntime` 或生产级肩—肘—腕—手控制。
- R56、R57 已归档证据保持不变。
