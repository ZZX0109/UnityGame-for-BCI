# R3C 训练与复现说明

## 目标与结论先行

本轮（R3C）在冻结基线 `b85b5a74` 上优化脑电运动意图识别的**决策层**：
静息误启动、张手/握拳方向混淆、连续控制稳定性、个体差异。

**结论：在本轮候选家族（因果双阈值状态机、OOF 正则方向融合）内，
没有任何候选通过预登记保护条件，最终选择保留原版（upstream）解码器。**
机制诊断（见 `KNOWN_ISSUES.md`）表明瓶颈在冻结特征分数流的信号质量，
而非决策策略。以下流程完整可复现，负结果同样保留。

## 数据与划分（与 R3A 完全一致，未改任何评价口径）

- 数据：Ofner2017 运动想象 15 名受试者（S01–S15），每人 10 run。
- 划分：R01–R06 训练；R07–R08 验证（仅用于选候选）；R09–R10 测试
  （冻结后一次性回归，历史已反复查看，不是全新盲测）。
- 冻结根目录需包含：`bank/Sxx/{1..10}.npz` + `dev.json`/`test.json`、
  `base{s}.npz`、`ref{s}-{7,9}.npz`、`ref-7.json`/`ref-9.json`、
  `margin.json`、`locked/protocol.json`、`test/summary.json`。
  本机副本：`D:\Neuralife-R3C\root`（由原始 GDF 重建，150/150 npz 与冻结清单逐字节一致）。

## 环境

- Windows + Python 3.12 + 锁定依赖 `Tools/R3A/requirements.txt`。
- 建议独立 venv（本机：`C:\Users\Ait\AppData\Local\Neuralife\R3_20261221\C\env`）。

## 复现步骤（自上而下）

```bash
export PYTHONPATH=<repo>/Tools
PY=<env>/Scripts/python.exe
ROOT="D:/Neuralife-R3C/root"                       # 冻结根
OUT="C:/Users/Ait/AppData/Local/Neuralife/R3_20261221/C/results/r3c-20261222"

# 0) 单元测试 + 八类合成反例（不依赖真实数据，秒级）
$PY -m unittest discover -s Tests/R3C -v
$PY -m Tools.R3C selftest --out $OUT/selftest

# 1) 数据校验（核对冻结清单与基线代码摘要）
$PY -m Tools.R3C validate-data --frozen-root $ROOT

# 2) R07–08 预登记搜索（约 31 s；只打开验证折）
$PY -m Tools.R3C search --frozen-root $ROOT --out $OUT/search

# 3) 冻结（要求 --source-commit == 当前 HEAD；先提交代码）
$PY -m Tools.R3C freeze --frozen-root $ROOT --search $OUT/search \
    --out $OUT/freeze --source-commit <40位SHA>

# 4) R09–10 一次性冻结回归（最重一步：需从 bank 重算测试折预测）
$PY -m Tools.R3C retest --frozen-root $ROOT --lock $OUT/freeze/frozen.json \
    --out $OUT/retest

# 5) 报告
$PY -m Tools.R3C report --search $OUT/search --test $OUT/retest --out $OUT/report
```

## 预期结果（本机已跑出的真实结果）

- 单测 28/28 通过；合成反例 8/8 通过。
- 基线对齐：`verify_historical` 使统一评估器在 R07–08/R09–10 对
  original/upstream 与冻结 R3A 摘要逐指标相等，否则 fail-closed。
- 搜索：`selection.json` 中 `direction_candidate=null`、
  `continuous_candidate=null`、`primary_method="upstream"`。
- 复测：`summary.json` 含 original/upstream 两套指标、逐人配对自助区间
  （`intervals.json`）、逐 trial/段明细（CSV）与预览决策流（ndjson）。
- 报告：`report/RESULTS.md` 结论为"保留原版"。

## 训练发生在哪

R3C 不重新训练 EEG 特征模型；它消费 R3A 冻结的折外（OOF）预测与参考分数。
R3C 自身的拟合只有：`DirectionFusion`（在 R01–06 折外预测上拟合
pooled/personal 逻辑回归）——本轮未入选；`pair_timing` 对比模型由
R3A 冻结管线在加载时按基线代码重算（输入摘要受 locked/protocol 约束）。

## 常见失败处理

- `historical mismatch ...`：统一评估器或数据与冻结基线不一致，禁止继续，先查数据根。
- `corrupt bank` / `features changed`：bank 文件或提取代码与清单不符；用基线
  `Tools/R3A/pair_signals.py` 从原始 GDF 重建（`np.savez` 字节确定，可逐字节对齐）。
- `R3C source differs from frozen lock`：冻结后改了源码；重新走 freeze。
- `Use a new or empty output directory`：输出目录必须为空（`fresh` 约束，防覆盖历史）。
