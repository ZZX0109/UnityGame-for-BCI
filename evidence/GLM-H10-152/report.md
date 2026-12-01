# GLM-H10-152 — 掌内旋转实验室（P2-ISOLATED-CAPABILITY）

- 任务：`GLM-H10-152`（H10 / P1，owner: glm）；基线 `agent/glm-h10-152` @ `97e0e52`
- 路由：`new-provider/glm-5.3-flash` max，零成本
- Worktree：`C:/Users/Ait/Desktop/Neuralife-worktrees/VH72-dev-20261130/glm-h10-152`（独立、干净）
- Astra 交互区：本轮运行期间黑板无 ASTRA-DEV 交付，自主开发。

## 实现

`PalmRotationLab`（Runtime/Interaction/Lab，MonoBehaviour）：`BeginTrial` / `RecordPose` / `CompleteTrial` / `ResetTrial`。相对旋转 `q_rel = R_palm⁻¹ · R_obj` 逐样本从**真实 Transform 读回**计算；净移动角与残差角均用归一化四元数的**测地角距离**（`2·acos|q₁·q₂|`，q 与 −q 符号等价自动成立）。目标姿态为掌局部 `targetLocalRotation`，评分在最后一个接受样本之后进行；离轴标记 `MarkerWorldAxis` 暴露圆柱滚转证明（轴自身不变、标记轴必变）。非法样本（非有限/近零四元数、缺失引用、非单调时间）标记 `valid=false` 并致 `status=rejected`、结果标量 null；每试验恰好一个结果（幂等）。`ExportTrace` 写 `inhand-palm-motion/v1` JSON（与 H10-151 同契约）。`PalmRotationLabTraceExporter`（Editor）经 `-executeMethod` 导出确定性证据。

## 结果

- 定向 PlayMode `Neuralife.VirtualHand.PlayTests.PalmRotationLabTests` **13/13 PASS**，退出码 0（`evidence/GLM-H10-152/targeted.xml`）。
- 规格五实验全过：静掌 90° 物体旋转读数 π/2（±0.001 rad）；掌/物同轴共转→相对移动≤0.001 rad 且 90° 目标不满足（残差≥π/4）；圆柱绕轴滚转 90° 时离轴标记移动≥45°（轴不变滚转可得）；180° 已知转角读数 π；q/−q 等价角 0；错误符号轴目标残差≥π/2 不判成功。
- 首轮 12/13：`InvalidSampleRejectsTheTrial` 失败——Unity `Transform.rotation` setter 拒绝零四元数赋值（引擎层拦截），与 H10-151 同类。修复：有效性门提为公共纯函数 `IsValidSample`（`RecordPose` 同样调用），测试直接验证近零四元数/NaN 分支 + 缺失引用端到端拒绝。终轮 13/13。
- 中途一次 Unity 僵尸实例（PID 44564，20 分钟无输出，Temp/UnityLockfile 残留）被清理后重跑成功；证据时间戳与 13/13 XML 一致。
- `trace.json` 经 Unity 实际运行导出：`synthetic-stationary-90deg`，completed，relative_net_angle_rad=1.57079625，residual_angle_rad=0，JSON 可解析、schema 合规。

## ASTRA-DEV 增补（ASTRA-DEV-GLM-H10-152-V1，采纳）

采纳并合入：① `TryShortestAxisAngle`——atan2 公式（小角比 acos 稳）、整体 q/−q 最短代表选择（绝不逐分量改符号）、不可观测轴类型化返回 false；② `CumulativeAngleRad` 逐段测地累计角——区分往返运动（净角 0 / 累计 π）与保持（均 0）；③ `NetAxisPalmUnit` 掌局部净轴 + `Observability` 诚实溯源标签（marker-assisted / geometry-only，无 marker 圆柱 twist 从外观不可观测）；④ trace 追加 `cumulative_angle_rad` / `net_axis_palm_unit` / `observability` 三字段，冻结契约既有字段不变；⑤ 新增 5 用例：往返净角 0/累计 π、45°+45° 分段 q/−q 不跳变、最短轴角正确性（含 identity 无轴）、geometry-only 声明、marker-assisted 声明。**18/18 PASS**（`targeted.xml`、`unity-targeted-astra.log`）；trace.json 重导出含全部新字段。首轮 16/18 失败为本侧断言错误（往返累计角应 π 而非 π/2；NetAxisPalmUnit 是数学净轴与 observability 标签正交），已按 Astra 用例语义修正。

## 局限

全部为显式合成夹具验证（Unity PlayMode，无设备、无生产运行时路径）；visual 项以测试内姿态/标记断言替代截图（无头 batchmode 无渲染窗口）；90° 共转目标不满足的判定依赖测地残差阈值而非渲染显示；未含接触物理或生产控制路由（按规格禁止）。

## Commit

单一本地提交（`git log` 首行，含实现、测试、trace 导出器与证据）。回滚：revert 该孤立提交。
