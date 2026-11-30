# GLM-H08-023 — 接触状态机差分契约对齐（P2-CONTACT-DIFFERENTIAL-ALIGNMENT）

- 任务：`GLM-H08-023`（H08 / P2 / P0优先级，owner: glm）
- 基线：`agent/glm-h08-023` @ `3f7536e`（GLM-H08-014 验收核心），差分 fixtures 取自 CODEX-H08-002 @ `e62b907`
- 路由：`new-provider/glm-5.3-flash` max，零成本

## 三大语义分歧修复（CODEX-H08-002 实证）

| # | 3f7536e 行为 | 差分契约（DS-H08-001） | 修复 |
|---|---|---|---|
| 1 | PendingDown 发 Contact | Contact 镜像只属确认态 | pend 静默；Down 触发时**一并**发 Contact 镜像 |
| 2 | PendingUp 静默 | Held 锁存至释放确认 | �个出界帧即发 Held，逐帧持续到 Up 触发 |
| 3 | 对象切换发 Up | Cancel(reason=OBJECT_SWITCH) | 三条切换路径全改 Cancel，老对象永不被指"已释放" |

新增 `FingerContactCancelReason`（None / ObjectSwitch）挂到 `FingerContactEvent.CancelReason`。

## 结果

| 检查 | 结果 | 退出码 |
|---|---|---|
| 既有套件（FingerContactStateMachineTests） | **20/20 PASS** | 0 |
| Full EditMode（合并 185 测试） | **185/185 PASS** | 0 |

指标（spec）：两条 canonical 场景 0 comparator divergences；0 grammar violations；0 duplicate Down；每个 Down 至多一个 terminal。

## 边界覆盖

进入去抖 1/2、释放回弹（不伪造 Up/重复 Down）、确认态对象切换、pending 态对象切换、pending exit 期间跟踪丢失（Cancel reason=None）、同时间戳重复、十指并发（10 Down + 10 mirror + 唯一序列号）。

## 迭代（诚实披露）

6 轮：5 轮花在把 20 个既有测试从旧分歧语义迁到新契约（断言迁移，非实现回退），2 处实现补充（Down→PendingUp 转换帧的 Held 锁存）；1 轮 grammar 断言把"合法的 loss 后重 Down"误数成重复。实现侧对契约的收敛一次到位。

## 局限

本任务的 comparator 是类型化事件流对参考语法的等价断言；直接消费 CODEX-H08-002 的不可变 JSON fixtures 属 Codex 侧复核。Held 现逐帧触发，按旧节奏消费 Held 的下游需调整。`CancelReason` 是事件结构的增量字段，持久化序列化器需跟进。

## Commit

单一本地提交（git log 首行）。回滚：revert 该孤立提交。

## 返工第 3 轮（Codex 独立 comparator → REWORK → 本轮修复）

Codex 中立 comparator 在两个 ed422bf 导出上均 exit 1：Unity 喂样与冻结输入不符（t3 应为 -0.03 迟滞带内而非 +0.02；cross-object 多喂一帧致 5 vs 3 事件与未终结 Down）。要求「单一不可变输入工件（samples + debounce 配置）被两个真实导出器消费，保留参考哈希与门限，双模式运行，fixture 不匹配时比较必须失败」。修复：

1. **不可变输入工件**：`H08-023-input-press-hold-release.json`（5 样本：入区×2、t3=-0.03 迟滞带、出界 t4/t5）与 `H08-023-input-cross-object.json`（101→202 四样本），vendored 于 DifferentialFixtures；
2. **双导出器同源**：Unity 导出器由解析自工件的冻结样本驱动实际状态机——测试体不再硬编码喂样；comparator 直接对冻结 DS 参考运行 full 与 edge-only 双门，均零分歧；
3. **不匹配防护**：cross-object 输入冒充 press-hold-release 参考必产生分歧（`Rework3_InputArtifactMismatch_FailsTheComparison`）；同工件重驱字节一致；
4. **comparator 揭示的语义对齐**：确认态的 in-zone 帧也须带 Held+Contact（DS canonical）——Down 分支 in-zone 处理器补发镜像；既有 Hysteresis 测试从旧分歧语义迁移到对齐契约。

迭代：内嵌 JSON 解析器 `StartsWith("true")` 误查字符串开头而非解析位置（Python 逐字符移植定位）→ 改为 pos 处子串匹配；full-gate 分歧揭示输入工件 t3 值错误 + in-zone 镜像缺失 → 双修。终版 targeted **3/3 PASS**、Full EditMode **188/188 PASS**，退出码 0。

## 返工第 4 轮（Codex comparator v11 → REWORK → 本轮修复）

Codex comparator 确认 press/hold/release 双模式通过（7/7、4/4 事件），但 cross-object 双模式失败：冻结 Python 生成器只用 101/101/202 三样本且 exit debounce=1；vendored Unity 输入多附加了 202 的 t4、用 exit debounce 2 并指向错误参考；测试断言了多余的 Down/Contact 而非与参考比较。修复：

1. **输入工件改为冻结 3 样本 + exit debounce 1**；
2. **expected_events 嵌入工件并以执行冻结 oracle 验证**——实际运行 DS-H08-001 `contact_oracle.py` 于这 3 个样本，权威输出为 3 事件（Down, Contact, Cancel(OBJECT_SWITCH)）：切换样本只开启新 pending episode，**不**确认新对象的 Down；
3. **测试改为 comparator 驱动**——双门与嵌入参考比对，替代对多余事件的断言；终止语法断言保留（Cancel 带 reason、新对象无 Down、旧对象永不报释放）；
4. **同源保证**——同一工件被导出器与 comparator 共同消费，永不漂移。

迭代：跨场景参考尝试（错误）→ 嵌入 expected_events（首猜含 202 的 Down+Contact，与 oracle 矛盾）→ **执行冻结 oracle 取权威输出**（3 事件）→ 全绿。终版 targeted **3/3 PASS**、Full EditMode **188/188 PASS**，退出码 0。
