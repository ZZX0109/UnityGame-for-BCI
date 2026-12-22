# R3C 输入输出接口文档

## 1. 核心推理接口（决策层，与 Unity/设备无关）

### `Tools/R3C/state_machine.py`

```python
Policy(enter_threshold=0.375, hold_threshold=0.375, enter_streak=1,
       exit_streak=1, direction_streak=1, mode="hold" | "single")
CausalController(policy).step(sample, raw_command, confidence,
                              valid=True, expected_hop=128) -> int
```
- 输入（全部为因果量，不允许标签或未来样本）：
  - `sample:int` 决策右缘采样点索引（512 Hz；相邻差必须为 `expected_hop`，
    回拨/跳变自动复位并输出 REJECT）。
  - `raw_command:int|str` 上游硬判决 {0 CLOSE, 1 OPEN, 2 REST, 3 REJECT}。
  - `confidence:float∈[0,1]` 未校准置信分；NaN/越界/无效输入 → REJECT 并复位。
  - `valid:bool`、`expected_hop:int`。
- 输出：`0 CLOSE | 1 OPEN | 2 REST | 3 REJECT`（250 ms 决策节拍）。
- 语义：进入触发与保持分离；`hold` 模式持续输出，`single` 模式单次触发后
  等待真实释放；方向切换需 `direction_streak` 帧确认。
- 单步耗时实测：中位 0.0001 ms / P95 0.0002 ms（R09–10 全部 39k 决策）。

### `Tools/R3C/interface.py` — `OfflineCandidate`

预览适配器（offline-only，`preview_only=True`，绝不调用主机/Unity/硬件）：

```python
adapter = OfflineCandidate(policy, source_commit="<sha>", run_id="session-x")
row = adapter.step(sample, raw_command, score, valid=True, input_ref="<溯源>")
adapter.reset("session_reset")
```
- 输入同 `CausalController.step`；`raw_command` 可传字符串标签。
- 输出：r3/1 decision 行（字段经 `Tools/R3A/contract.check` 校验），含
  `command`、`score`、`reason`（状态机转移原因）、`seq`、`decision_id`、
  `ref`（输入溯源）、`missing=["gaze","hand_motion"]`、`preview_only=True`。
- 缺口声明：不接注视、不接手部运动；不接真实 EEG 原始流（只接受上游判决+分数）。

## 2. 批量评估接口

### `Tools/R3C/evaluate.py`

```python
predict_record(record, method, policy=None, cue_models=None, stream_models=None)
score_records(records, method, ...) -> ({"cue":..., "trace":...}, cue_rows, stream_rows)
by_subject(records, method, ...)
verify_historical(records, split, root)   # fail-closed 基线对齐
```
- `method ∈ {original, upstream, original_detection, detection, detection_single,
  direction, original_direction, both}`。
- `record` 由 `Tools/R3C/data.load_split(root, split)` 提供（含冻结分数表、
  参考分数、trials、grid、OOF 原始分；输入文件 sha 全程校验）。

### 指标（`Tools/R3C/metrics.py`）

- `cue_metrics(actual, command, direct)`：混淆矩阵、覆盖率、接受后准确率、
  cross（张/握互判）、rest_active（静息判动作）、direct（运动 trial 原始方向命中）。
- `continuous_metrics(samples, commands, trials, fs=512, hop=128)`：每 trial 只评
  (0.5, 2.5] s 的 8 个评分 hop；输出静息启动次数/受影响段/活动秒、逐类命中、
  正确启动、反向段、无反向命中、首次命中延迟中位/P95、单步耗时。
- `paired_bootstrap(base_by_subject, candidate_by_subject)`：逐人配对重采样
  10,000 次（种子 20261222），输出差值、95% 区间、改善/退化人数、最大退化、逐人排除敏感性。

## 3. 训练接口（`Tools/R3C/direction.py`）

```python
DirectionConfig(c=0.05, personal_weight=0.5, features="primary" | "compact")
DirectionFusion(config, kind="cue" | "stream").fit(oof, subject)
model.predict_open(raw_scores)  # -> float∈[0,1]，OPEN 概率（未校准）
model.fingerprint()             # 64 hex，权重+配置摘要
```
- `oof`：`Tools/R3C/data.load_oof(root)` → {subject: {"c","z","y"}}（R01–06 折外）。
- 约束：onset 特征仅诊断用，不进入 `primary`/`compact` 特征集。

## 4. CLI（`python -m Tools.R3C <command>`）

| command | 必填 | 作用 |
|---|---|---|
| `selftest` | `--out` | 八类合成反例 + 接口示例（无需真实数据） |
| `validate-data` | `--frozen-root` | 校验冻结清单/协议摘要 |
| `search` | `--frozen-root --out` | R07–08 预登记搜索与选择 |
| `freeze` | `--frozen-root --search --out --source-commit` | 锁定源码+数据摘要 |
| `retest` | `--frozen-root --lock --out` | R09–10 一次性冻结回归 |
| `report` | `--search --out [--test]` | 生成 RESULTS.md 对照报告 |

- 输出目录必须为空；`search/freeze/retest` 之间有进程锁，不干扰其他会话。

## 5. 失败语义（全部 fail-closed）

样本回拨/跳变/缺失/NaN/越界 → REJECT 且全部证据复位；
冻结数据或源码摘要不一致 → 抛错终止；测试折在 freeze 前被打开 → 拒绝冻结。
