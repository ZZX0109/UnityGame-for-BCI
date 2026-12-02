# GLM-H11-101 测试报告

**任务**: 双手交接、稳定手/操作手分账（P2, LONG-TERM-V112）
**基线**: 8c053ab；worktree `glm-h11-101`（agent/glm-h11-101）
**运行时间**: 2026-12-01 14:28:51Z（Unity 2022.3.62f3c1 batchmode, EditMode）

## 结果摘要

- 定向 EditMode（`Neuralife.VirtualHand.Tests.GLMH11101Tests`）：**6/6 通过**（exit 0）
- XML SHA-256：`4a66e8bcb917839f17837ac5906237bda9efc7c21b6f6dfc9265efd3c8b17c01`

## 交付物

| 文件 | 内容 |
|---|---|
| `Scripts/H11/glm-h11-101.cs` | `GLMH11101Runtime`：双手交接分账层——HandRole（Idle/Stable/Operating/HandoverSource/HandoverReceiver）随 coordinator 转换演算 + 每手 `HandAccountingEntry` 日志（含确认指数） |
| `Tests/GLMH11101Tests.cs` | 6 个确定性 EditMode 测试 |

## 复用边界

- **只消费 accepted `BimanualGraspCoordinator` 的 `GraspTransition`**（交接权威归 coordinator，本层零改动共享代码、不决策权威）。
- 语义修正一次：coordinator 的 HandoverCompleted 转换中 `OwnerHand` 是**新** owner（接收方），初版把接收方误标 Stable 导致 2 例失败；改为 previousOwner = 另一只手后全绿。

## 场景覆盖

1. GraspAcquired → 操作手分账（含参与指数）
2. HandoverPending → source/receiver 角色就位；Completed → 接收方 Operating、原持有方 Stable（stable_hold 恰好记一次）
3. HandoverAborted → 原持有方恢复 Operating、接收方回 Idle
4. GraspReleased/Cancelled → 分账清零
5. Reset 清角色但保留证据日志

## 边界说明

- 无 .Time/.Input；无依赖安装；无 push/merge；不伪造任何接触事件；共享 contact/grasp owner 只读。
