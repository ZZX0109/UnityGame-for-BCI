# GLM-H10-101 测试报告

**任务**: 指尖与掌之间平移、指间传递（P2, LONG-TERM-V112-101）
**基线**: 8c053ab；worktree `glm-h10-101`（agent/glm-h10-101）
**运行时间**: 2026-12-01 14:14:23Z（Unity 2022.3.62f3c1 batchmode, EditMode）

## 结果摘要

- 定向 EditMode（`Neuralife.VirtualHand.Tests.GLMH10101Tests`）：**6/6 通过**（exit 0）
- XML SHA-256：`49ee70a1e744fdf48553f47af780376032c8d129c1d97f1d4ae834740b8763fb`

## 交付物

| 文件 | 内容 |
|---|---|
| `Scripts/H10/glm-h10-101.cs` | `GLMH10101Runtime`：指尖→掌平移与指间传递场景层（OnFingertip→SlidingToPalm→InPalm→PassedToOtherFinger/Dropped 状态机）+ `TransferLogEntry` 日志 |
| `Tests/GLMH10101Tests.cs` | 6 个确定性 EditMode 测试 |

## 场景覆盖

1. 指尖获取 → 平移滑动 → 到达掌心（到达只记一次；travel 累计精确）
2. 指间传递：第二指 Down 完成 pass-off，行程按新指归零重计
3. 滑动中 Cancel → dropped 终态
4. 空手/已终结 episode 上的平移输入被拒绝（false）
5. 双手场景独立；负向平移不贡献行程
6. 构造校验（palm 距离必须正有限）与非有限平移拒绝

## 关键实现决策

- **只消费 H08 事件**：本层不产生任何接触事件（无 ghost terminal）；Up（carrier_released）与 Cancel（dropped）分记。
- **行程语义**：travel 是调用方注入的模拟观测（米），沿指长轴累计；达到 palm 阈值即 InPalm，pass-off 后归零。
- 调试记录：一处测试断言笔误（日志行数 4→3）修正后全绿；实现侧无返工。

## 边界说明

- 无 .Time/.Input；无依赖安装；无 push/merge；共享 contact/grasp owner 只读。
- 未引用不存在的 GraspLabGeometry（R16 工件）；与 H10-151 accepted 的 palm-relative 度量保持上游关系，不做第二路由。
