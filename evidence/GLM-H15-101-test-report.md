# GLM-H15-101 测试报告

**任务**: 用户自主/按需辅助/全辅助模式及停止和否决（H15, P1, LONG-TERM-V112-101）
**worktree**: `glm-h15-101`（agent/glm-h15-101），基线 @a9c7a0c（H15-020 r4 HEAD）
**运行**: Unity 2022.3.62f3c1 batchmode EditMode, exit 0

## 结果摘要

- 定向 EditMode（`Neuralife.VirtualHand.Tests.GLMH15101Tests`）：**17/17 通过**（终轮 r3；首轮 15/17，两处为测试侧断言计数/字面值错误，实现零改动修复）
- XML SHA-256：`5192e38901a9d5bd3b7559a28ee01093ae350fa8dbdaeb53a47d45d7a82febe2`
- 证据：`evidence/GLM-H15-101-targeted-r3.xml`（终轮）、`-targeted.xml`/`-targeted-r2.xml`（迭代历史，诚实保留）、三个 unity log

## 交付物

| 文件 | 内容 |
|---|---|
| `Scripts/H15/glm-h15-101.cs` | `GLMH15101Runtime`：辅助模式治理器——三档阶梯（UserAutonomous/OnDemandAssistance/FullAssistance）+ 停止/否决权威 + 失追停止 + 分母回执 + 台账重算 |
| `Tests/GLMH15101Tests.cs` | 17 个确定性 EditMode 测试 |

## 三大验收指标

1. **辅助级别不反向**：`SetMode` 只接受升级与同档设置；降级是类型化拒绝 `MODE_REVERSAL_REFUSED` 且模式不变。唯一向下路径是显式用户权威（`RequestStop`/`Veto` → 锁存停止并重置到 UserAutonomous）。停止锁存期间的模式变更也被拒绝（`MODE_CHANGE_WHILE_STOPPED`）。
2. **失追停止**：测量通道缺失/非有限，或输入间隔超时（默认 1 s，构造可配）→ 在调用已接受 arbiter **之前**锁存停止——无命令、无台账条目、无幽灵事件；仅显式 `Resume` 重新武装生产。
3. **每关节 authority 可复算**：`RecomputePerChannelAuthority(entry)` 与 `RecomputePreCommand(entry)` 仅凭不可变台账条目（UserCommand/AssistanceCommand/AuthorityApplied）按与已接受混合完全相同的零捷径 + double 算术 + 0..1 钳制重算，逐通道与录制值逐位一致（测试直接断言）。

## 设计要点（遵循 Codex READY 消息）

- 扩展已接受的 `SharedControlArbiter`（GLM-H15-020）：治理器**不添加第二混合器/路由器**——每条命令都由 `Arbitrate` 标量 API 逐位不变地产出；模式治理仅作用于传入的 authority（自主→0、按需→调用方值、全辅助→1）。
- 测量/意图/辅助/最终输出分离由已接受 arbiter 拥有，治理器不重贴标签。
- 治理器自身事件台账（STOP/VETO/RESUME/LOST_TRACKING）与命令台账分离；VETO 记录其否决的 arbiter 台账索引。
- 显式分母：`StepsArbitrated + StepsRefusedByGovernor = StepsRequested`；`ModeChangesAccepted + ModeChangesRefused = ModeChangesRequested`（均有测试锁定）。

## 场景覆盖（17）

阶梯升级/同档/降级拒绝×2、停止重置阶梯、停止后恢复、失追（null/非有限/超时）×3、锁存阻止与解锁、自主零权威精确复现、按需/全辅助权威、否决（锁存+台账索引+阶梯重置）、停止中模式变更拒绝、逐通道权威重算×2、非有限时间、构造器坏超时、日志完整性、分母一致性。

## 边界说明

- 全部为调用方注入的合成观测（0..1 归一化命令、SI 秒），无 .Time/.Input；无依赖安装；无 push/merge；单 commit。
- 失败注入（失追族）与正常路径共用类型化拒绝通道；台账/日志永不因失败而含幽灵条目。
