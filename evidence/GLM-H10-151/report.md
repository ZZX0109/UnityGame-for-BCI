# GLM-H10-151 — 掌内平移实验室（P2-ISOLATED-CAPABILITY）

- 任务：`GLM-H10-151`（H10 / P1，owner: glm）；基线 `agent/glm-h10-151` @ `97e0e52`
- 路由：`new-provider/glm-5.3-flash` max，零成本
- Worktree：`C:/Users/Ait/Desktop/Neuralife-worktrees/VH72-dev-20261130/glm-h10-151`（独立、干净）

## 实现

`PalmTranslationLab`（Runtime/Interaction/Lab，MonoBehaviour）：`BeginTrial` / `RecordPose` / `CompleteTrial` / `ResetTrial`。每个样本从**真实 Transform 读回**掌/物世界姿态；掌相对位置 `r = R_palm⁻¹·(p_obj − p_palm)`；累计路径长、起止位移、相对净旋转角（测地距离）。目标位移仅作用于可见标记（`ApplyMovementTargetForView`），**观测从不取自目标**。非法样本（非有限姿态、缺失引用、重复/倒退时间）标记 `valid=false` 并致 `status=rejected`、结果标量为 null；每试验恰好一个结果（`CompleteTrial` 幂等返回同对象）。`ExportTrace` 写 `inhand-palm-motion/v1` 版本化 JSON。`PalmTranslationLabTraceExporter`（Editor）经 `-executeMethod` 导出确定性证据 trace。

## 结果

- 定向 PlayMode `Neuralife.VirtualHand.PlayTests.PalmTranslationLabTests` **14/14 PASS**，退出码 0（`evidence/GLM-H10-151/targeted.xml`）。
- 规格五实验全过：静掌 40 mm 直线位移=40 mm（±0.1 mm）；共动 40 mm 相对位移≤0.1 mm；掌移动+旋转且物体保持局部定值→相对位移/旋转≤0.1 mm；往返试验路径长 80 mm、终点回到起点（±0.1 mm）；重复时间样本拒绝、中途 reset 丢弃旧试验。
- `trace.json` 经 Unity 实际运行导出：`synthetic-stationary-40mm`，completed，relative_displacement_m=0.04，JSON 可解析、schema 合规。
- 首轮 13/14：`NonFiniteSampleRejectsTheTrial` 失败——Unity `Transform.position` setter 拒绝 NaN 赋值（引擎层拦截），非有限分支无法经真实 Transform 注入。修复：有效性门提为公共纯函数 `IsValidSample`（`RecordPose` 对每个读回同样调用），测试直接验证该门的 NaN/Inf/退化四元数分支，端到端拒绝路径经缺失引用验证。次轮 14/14。

## 局限

全部为显式合成夹具验证（Unity PlayMode，无设备、无生产运行时路径）；visual 项以测试内可见标记/目标断言替代截图（无头 batchmode 无渲染窗口）；未含接触物理或生产控制路由（按规格禁止）。

## ASTRA-DEV 增补（ASTRA-DEV-GLM-H10-151-V1，采纳）

Astra 指出的 `t_s` 缺陷属实（首样本未查 NaN/Inf 时间，NaN 时间戳可进入 completed trace）。已修：`IsFixtureFrameValid` 公共纯门——finite `t_s` + 掌/物夹具 unit-positive scale（契约"no reflected basis"），`RecordPose` 每样本调用；增 5 测试（NaN 首帧/Infinity 首帧/非 unit scale/反射 scale/纯门直测），**19/19 PASS**（`targeted.xml`、`unity-targeted-astra.log`）。palm-local 算法主体与既有字段保留不动。amend 进单提交（本地审查前历史，未外发）。

## Commit

单一本地提交（`git log` 首行，含实现、测试、trace 导出器与证据）。回滚：revert 该孤立提交。
