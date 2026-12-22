# R3C → 工程整合 HANDOFF

> 本轮为纯算法独立开发：未改 Unity 场景、未碰设备控制、未合并分支、
> 未接硬件。后续由 Codex 做工程整合时，请从本文件开始。

## 交付物位置

- 源码：`Tools/R3C/`（14 个模块，入口 `python -m Tools.R3C`）
- 测试：`Tests/R3C/`（28 项单测，含八类合成反例；`selftest` 命令无需真实数据）
- 文档：`docs/R3C/`（STATUS / REPRODUCE / INTERFACE / KNOWN_ISSUES / 本文件 / RESULTS）
- 实验输出（本机受控目录，不入库）：
  `C:\Users\Ait\AppData\Local\Neuralife\R3_20261221\C\results\r3c-20261222\`
  （search/ freeze/ retest/ report/ selftest/）
- 数据根（本机）：`D:\Neuralife-R3C\root`（由原始 GDF 重建，150/150 摘要一致）

## 本轮结论（整合前必须知道）

**没有可整合的新算法。** 验证集上所有候选未通过保护条件，
冻结选择为 `primary_method = "upstream"`（保留现有解码器）。
整合工作的正确动作是"零改动"：不要为了让 R3C 有产出而绕开保护条件。
机制证据见 `KNOWN_ISSUES.md`。

## 若未来要接入状态机（条件成熟时）

1. 输入契约：每 250 ms 一次 `step(sample, raw_command, confidence, valid)`，
   `raw_command` 来自现有解码器硬判决，`confidence∈[0,1]` 未校准。
   样本索引必须单调且间隔 `expected_hop=128`（512 Hz）；任何回拨/跳变/
   缺失自动 REJECT 并复位——上游必须同步重启其 2 s 信号窗。
2. 候选策略族：`Policy(enter_threshold, hold_threshold, enter_streak,
   exit_streak, direction_streak, mode)`；`mode="single"` 适合"一次指令
   一个动作"的游戏语义。先在合成反例（`Tests/R3C` + `selftest`）上回归。
3. 预览通道：`interface.OfflineCandidate` 输出 r3/1 decision 行，
   `preview_only=True`，已过 `contract.check`；可直接进现有日志/回放管线。
4. 验收门槛：整合前必须重跑统一评估器并在 R09–10 冻结回归中
   通过 `trace_guard`（误启动严格减少、命中不劣化、P95 延迟代价 ≤250 ms）。
5. 性能预算：状态机单步中位 0.0001 ms，无实时风险。

## 若未来要接入方向融合（条件成熟时）

- `DirectionFusion.fit(oof, subject)` 需要 R01–06 折外预测（`load_oof`）。
- 上线需记录 `fingerprint()`（权重摘要）进选择文件，便于冻结复核。
- 同样必须通过 `direction_eligible`（direct 严格提升且两类正确不劣化）。

## 与现有工程的关系

- 与 `Tools/R3A/`：只读复用其冻结数据管路与基线解码器；R3C 不修改任何 R3A 文件。
- 与 Unity/设备：零接触。`OfflineCandidate` 明确声明 `missing=["gaze","hand_motion"]`。
- 分支：只存在于 `r3/c-eeg-optimization-20261222`，未合并、未发 PR；
  基线 `b85b5a74` 无改动。

## 已知遗留

- C: 盘空间紧张（3.4GB）；bank 在 D:。若整合机无 D: 盘，需重新规划数据根。
- 两小时复核自动化任务在最终交付后已停止。
- 数据重建流程见 `REPRODUCE.md`（bank 可由原始 GDF 在约 2 分钟内重建）。
