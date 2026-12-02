# GLM-H02-107 — HandJointLab 观测通道扩展 + signed 轴角

## 交付（v3 spec steps 逐条）

1. **保留 30 个操作入口**：`FlexionChannelCount`/`FlexionControlIndices`/
   `ReadDrivenJoint`/`SetFlexionControl`/`SweepOneFinger`/`ApplyPose`/
   preset 全部原样；`CalibrateSide` 扩展为 15+5 通道联合校准，
   观测通道绑定存独立映射，flexion 编号（0..14）不受影响。
2. **每侧 5 个居中通道的选择与操控**：新增
   `SetObservationControl`/`GetObservationControl`/`GetObservationCoupledPaths`
   ——控制索引 {3, 7, 11, 15, 19}（Thumb Opposition + 四指 Spread），
   居中值 `NeutralSpread=0.5`，经既有 `SetControls` 映射驱动。
3. **Signed 轴角**：`ReadSignedJoint(side, channel, referenceAxisLocal)`
   ——同一已绑定 transform + 局部参考旋转（`_restRotations`）+
   **显式参考轴**（骨局部 X）：delta = current·inverse(rest)，其旋转轴
   对参考轴投影定号；⊥ 参考轴或零差时返回 typed 状态
   （`AXIS_PERPENDICULAR_NO_DIRECTION` / `ZERO_DELTA`），**不虚构符号**，
   并记录实际 delta 轴。
4. **非目标骨与另一手区分**：`MaxNonTargetDriftDeg(side)` /
   `MaxOtherHandDriftDeg(side)` 读非目标骨和另一手局部变化。
5. **无先决动作脚本的两侧自选组合观测导出**：
   `HandJointLabObservationExporter.Export`（batchmode executeMethod）
   → `evidence/GLM-H02-107/observation-export.csv`：每侧 5 观测通道
   signed 角、delta 轴、骨路径、耦合数 + 30 路回归行
   （`flexion_targets_moved=15/15` × 2 侧）。
6. **Display**：选中 Spread/Opposition 滑条时显示 signed 角与
   no-direction 类型化注记；flexion 滑条读出不变。

## 真实发现（导出 CSV）

- Thumb Opposition 满行程 **−35.93°**（delta 轴 (−0.870,−0.079,0.486)，
  与骨局部 X 参考轴夹角有效，符号可辨）；
- 四指 Spread 满行程 **±10°**：Index/Middle 为 +10°、Ring/Little 为
  **−10°**——符号由各骨 rest 系下的实际 delta 轴决定，非固定约定；
- 回归：原 30 路（15 通道 × 2 手）全部 >2° 移动，无回归。

## 测试（18/18 EditMode exit 0）

原 10 项 + 新 8 项：观测通道双颌解析、>2° 行程（取幅值，符号可正可负）、
双向符号相反性（不可辨时 typed 注记路径）、flexion 基线不侵蚀居中值、
非目标/另一手漂移界（2°/0.5°）、参数校验、原 30 路回归
（`ValidateBindings` 0 failures）。

```
Unity 2022.3.62f3c1 batchmode EditMode
  -testFilter Neuralife.VirtualHand.Tests.HandJointLabTests
  -testResults evidence/targeted.xml -logFile evidence/targeted.log
```

- 退出码 0；18/18 passed / 0 failed
- targeted.xml SHA-256：
  `60852e226ca33b737e88866654025068b2038c69f5dd43e8a8405e49d4a83156`
- 日志已脱敏（residual Ait: 0）

## 边界

- MANUAL 来源保留，无传感器/预测源引入；既有诊断场景不动
- 观测读数绝不写骨旋转（实验室仍只经 `SetControls` 驱动）
- 全部合成/手动软件输入；无设备/患者/临床性能声明
