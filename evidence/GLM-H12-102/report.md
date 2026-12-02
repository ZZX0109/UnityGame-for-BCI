# GLM-H12-102 — 十指输入覆盖、同手/双手连续按压、多指冲突处理（LONG-TERM-V112-102）

- 任务：`GLM-H12-102`（H12 / P0，owner: glm）；worktree `C:/Users/Ait/Desktop/Neuralife-worktrees/VH72-dev-20261130/glm-h12-102`（独立、干净）
- 路由：`new-provider/glm-5.3-flash` max，零成本
- ASTRA 交互区：黑板无本任务 ASTRA-DEV 交付，自主开发。
- 本报告为 r6 提交时的最新版本（v19 kimi-k3 审查后全面刷新；旧版描述的 10/10 与 ab60ab5 基线已过时）。

## 实现（r6 现状）

`Scripts/H12/TenFingerInputArbiter.cs`——H12-101 Keyboard Lab 之上的键盘输入仲裁器（纯 C#），经 `TypeGrantedPresses` 桥接真实场景调用方 `KeyboardContactIngress`：

1. **指覆盖**：`Press(finger, key, probe, time)` 对共享 8 指布局枚举（`KeyboardLab.Finger`，字母-only）+ 未定义枚举/未知键/非有限时间类型化拒绝；granted press 记录指/键/episode id/探针位置。
2. **Episode 终端身份**：每次释放按 episode id 校验；迟到/过期终端是 `StaleEpisode` 类型化拒绝且不伤现持；非有限/先于获取的终端是 `InvalidTerminalTime`。
3. **多指冲突处理**（冻结规则）：一指恰持一键（`FingerAlreadyHolding`）、一键恰被一指持（`KeyHeldByOtherFinger`）——被拒请求类型化、计数、**零状态扰动**。
4. **显式分母回执**：`GrantedCount + RefusedCount + StaleReleaseCount + ReleasedCount` 覆盖全部请求事件。
5. **桥接（r6 核心）**：`TypeGrantedPresses(ids, ingress)` 把每 granted episode 的记录探针作为定位接触 Down 转发给 ingress；**确认接受成功后才标记 typed**（commit-after-acceptance）；`BindIngress(ingress)` 绑定后 arbiter 释放 typed episode 时自动向 ingress 转发 Up（`Release`/`ReleaseAll`）；未 typed/abort 的 episode 不转发。

## r6（v19 kimi-k3 审查）修复

1. **commit-before-acceptance 消除**：v19 在 `ingress.HandleContactDown` 前先 `typedEpisodes.Add` 且丢弃返回值——事务性被拒的 Down 也被标记 typed，此后每次重试被当作 replayed 静默跳过，同指连按（FF）永久黑洞。r6 改为**仅当 Down 返回 true 才标记**，重试路径保持开放。
2. **Up 转发**：`Release`/`ReleaseAll` 对 typed episode 向绑定的 ingress 转发 `HandleContactUp`，ingress 活跃指状态镜像 arbiter 真值；不需要（也不允许）测试侧手工 `HandleContactUp` 补偿。
3. **InvalidTerminalTime 分母对齐**：先于获取的终端原落 `staleReleaseCount`，NaN 落 `refusedCount`——同一拒绝原因两个分母。r6 统一为 `refusedCount`（`StaleEpisode` 才是 stale 语义）。
4. **report.md 刷新**：即本文件（旧版停留在 10/10 与 ab60ab5）。
5. **十指标签 vs 8 指枚举**：任务标题"十指"对应共享 `KeyboardLab.Finger`（8 指，标准打字布局、无拇指字母键）是 H12-101 接受的共享类型；扩展到 10 会波及已接受代码与冻结键盘几何。已在类文档中显式说明（r6 note），仲裁器对枚举范围 generic。

## 结果

- 定向 EditMode `Neuralife.VirtualHand.Tests.TenFingerInputArbiterTests` **13/13 PASS**，exit 0（`evidence/GLM-H12-102/rework6.xml`，sha256 `46b35446f483dcf96685c13f8488a423430b338e60a31a95127d9d1858077455`）。
- 新增回归：
  - `Rework6_FFConsecutivePresses_TypedWithoutManualUp`——press→type→release→press→type 全桥接链路，无任何手工 Up，FF 成功产出。
  - `Rework6_RefusedDownNotMarkedTyped_RetrySucceedsAfterFingerFrees`——同批混合接受/拒绝：被拒 episode 不标记 typed，指释放后重试成功（v19 下此重试被永久跳过）。
  - `ReleaseRejectsNonFiniteAndPreAcquisitionTimes` 追加分母断言：两次 `InvalidTerminalTime` 均在 `RefusedCount`（=2），`StaleReleaseCount`=0。

## 迭代（诚实披露）

6 轮：本轮修复中首次编写的 `BridgePropagatesAdmissionRefusalWithoutInflatingCount` 改版存在自相矛盾的桥接顺序（绑定前释放导致 Up 永不转发），实现侧重读桥接语义后重写为全绑定流；r6 生产修复本身一次通过（13/13，含 2 个新回归）。

## 局限

纯仲裁+桥接语义验证：无物理按压时序（hold 时长/帧边界留给消费端）、无真实手指跟踪数据；冲突规则为冻结的"后到拒"（非"后到胜"）；`KeyboardContactIngress` 的文本缓冲语义（Aim/Confirm）属 H12-101/151 接受范围，本任务不改动。

## Commit

单一本地提交（`git log` 首行：arbiter + 测试 + rework6 证据 + 本报告）。回滚：revert 该孤立提交。
