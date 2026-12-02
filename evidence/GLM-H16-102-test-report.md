# GLM-H16-102 — 镜像、推断、实测及不同辅助条件的具身测试场

## 交付摘要

`Assets/VirtualHand/Scripts/H16/glm-h16-102.cs`：在**已验收**的 H15
governor（`GLMH15101Runtime.Step`，glm-h15-101）与 H16-101 cue 交付
（`GLMH16101Runtime` + `RecordingDeliverySink`）之上，构建确定性条件
运行器与 append-only 试次记录。**不创建第二个 arbiter、反馈调度器或
接触/测量源**。

- 3×3 条件矩阵：UserAutonomous / OnDemandAssistance / FullAssistance ×
  SyntheticMeasured / InferredIntent / MirroredDisplayOnly，九个唯一
  条件 ID（`H16-102:<mode>:<source>`）
- 标签纪律：
  - SyntheticMeasured = 合成夹具，**非**真实传感器测量
  - InferredIntent = 推断，永不改标为 measured
  - MirroredDisplayOnly = 仅镜像显示，**从不进入 measured 命令路径**、
    永不授予接触权限（StepTrial 直接拒绝，governor 0 步进）
- 每条记录分离保留：用户命令、辅助命令、authority、最终输出、
  mode/stop/veto 事件、cue 通道、source/requested/injected/observed
  时标、拒绝原因——全部从已验收不可变账本读取，不从终位姿态重建
- stop 锁存 / lost tracking / 无效源 / 非有限时钟 → 无新命令或反馈
  事件；resume 显式且在账本中单独记录（STOP / RESUME 事件族）
- 无 FES/触觉/真机输出；全部输入为合成/回放夹具并如实标注

## 冻结验收项 → 测试（8/8 EditMode，exit 0）

| 验收项 | 测试 |
| --- | --- |
| 九条件唯一 ID + 正确源/模式标签 | NineConditions_UniqueIds_CorrectLabels |
| 推断永不改标、镜像永不进 measured 路径 | SourceLabels_NeverRelabelled + MirrorCondition_NeverDrivesGovernor（governor.StepsRequested==0） |
| stop 锁存抑制输出 + 显式 resume 单独记录 | StopLatch_SuppressesOutput_UntilExplicitResume（STOP/RESUME 均在账本） |
| lost tracking 抑制 + 恢复 | LostTracking_SuppressesOutput_AndLaterResumeWorks |
| 延迟/抖动 cue 的 requested/injected/observed 分离 | CueDeliveries_KeepRequestedInjectedObservedSeparate |
| append-only 不可变记录 | TrialRecords_AppendOnly_Deterministic（快照引用不变） |

## 复现命令与证据

```
Unity 2022.3.62f3c1 batchmode EditMode
  -testFilter Neuralife.VirtualHand.Tests.GLMH16102Tests
  -testResults evidence/targeted.xml -logFile evidence/targeted.log
```

- 退出码 0；8/8 passed / 0 failed
- targeted.xml SHA-256：
  `d3813fa88384312551bb773c32f912c0dcd5f35da7be1d27717fa400d33e83d2`
- 基线：`agent/glm-h16-102 @84ff3626d0eb055c2b77213877fd695b3fb3579f`
  （已验收 H15-101/H16-101 依赖头，Codex 冻结文档
  `evidence/task-freezes/GLM-H16-102-v1.md`）

## 边界与限制

- 全部为合成/回放软件仿真；无参与者、无临床结论、无真机/FES 输出
- 镜像条件的 cue 仅 Visual 通道（display-only），音频/FES 不发
- 边界用例覆盖：missing/invalid/stale 输入安全取消（governor 自身
  typed 拒绝 + 测试钉死零幽灵事件）；左右手与交叉手身份由 H15 已验收
  arbiter 账本承载（本层不重建）
