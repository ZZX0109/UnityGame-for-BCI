# GLM-H10-103 测试报告

**任务**: 换指、finger gaiting、重抓和失败恢复（P2, LONG-TERM-V112）
**基线**: 8c053ab；worktree `glm-h10-103`（agent/glm-h10-103）
**运行时间**: 2026-12-01 14:17:17Z（Unity 2022.3.62f3c1 batchmode, EditMode）

## 结果摘要

- 定向 EditMode（`Neuralife.VirtualHand.Tests.GLMH10103Tests`）：**6/6 通过**（结果 XML 判定 Passed）
- XML SHA-256：`5629afa54623f88c34ca0cb99dcc2827722e32160836da6dd83b42c992305745`
- 注：Unity 进程在测试完成、XML 落盘后收尾缓慢，运行壳被手动停止（测试结果已完整写入）。

## 交付物

| 文件 | 内容 |
|---|---|
| `Scripts/H10/glm-h10-103.cs` | `GLMH10103Runtime`：换指/重抓/失败恢复场景层——持指切换（switch）、Cancel 后恢复窗口（默认 1s 可配）内同指重抓（Regrasp）/异指恢复步态（recovered_gait）、窗外判定 dropped+Reset |
| `Tests/GLMH10103Tests.cs` | 6 个确定性 EditMode 测试 |

## 场景覆盖

1. 新持握 → 第二指 Down 触发 finger gait switch（from/to 指记录）
2. Cancel 后同指窗口内返回 → regrasp（Regrasp 策略）
3. Cancel 后异指窗口内返回 → recovered_gait（FingerGait 策略）
4. 窗口过期返回 → dropped + Reset，迟到的 Down 作为全新持握重新开始
5. 非持指的 Cancel 被忽略（防御性去重，不扰动 episode）
6. 双手场景独立；ResetHand 显式复位

## 关键实现决策

- **恢复窗口**: Cancel 后进入 AwaitingRecovery 并冻结 ObjectId/Carrier；窗口内 Down 按同指/异指分派 Regrasp/FingerGait；窗外一律 dropped+Reset 后新 Down 重新开场景。窗口时长可配置（测试用 0.5s 验证过期路径）。
- **零 ghost**: 本层只消费事件、只写日志，从不产生 Down/Up/Cancel；非持指终端防御性忽略。
- 双手独立状态（每手一个 Carry），与 H10-101/H10-102 同构的只消费模式。

## 边界说明

- 无 .Time/.Input；无依赖安装；无 push/merge；共享 contact/grasp owner 只读。
