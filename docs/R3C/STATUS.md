# R3C 状态（EEG 单 Agent 独立优化）

分支：`r3/c-eeg-optimization-20261222`，基线 `b85b5a7444626b720f655940af14c8d78920bcfc`。
独立工作树：`C:\Users\Ait\WorkBuddy\2026-12-22-15-54-24\Neuralife-R3C-20261222`（仅此目录写入）。
只允许写 `Tools/R3C`、`Tests/R3C`、`docs/R3C`；不碰 Unity、设备控制、其他分支，不合并不发 PR。

## 任务拆分（对应任务清单）
1. 核验基线、独立工作树与数据环境 — 已完成
2. 复现基线并建立统一评估器 — 已完成
3. 研发并验证连续控制与方向候选 — 已完成（负结果 + 机制诊断）
4. 执行冻结复测与统计验收 — 已完成
5. 完成测试、文档与独立交付 — 已完成
6. 提交并核验 GitHub 独立分支 — 进行中

## 已完成
- 固定基线核验：远端 `r3/a-analysis-20261221-1709` 与 `b85b5a74` 一致；独立分支与工作树已建。
- 数据根重建：冻结 bank npz 已不在本机，从原始 GDF（摘要与缓存清单逐一核验一致）用
  基线相同代码重建于 `D:\Neuralife-R3C\root`；150/150 npz 与 30/30 清单摘要逐字节一致。
- 统一评估器基线对齐：`verify_historical` 在 R07–08 对 original/upstream 与冻结 R3A 摘要
  逐指标完全相等（`load_split` 解包与 numpy 空判两处实现修正已修并回归 28/28 单测）。
- R07–08 预登记搜索完成（31 s）：
  - 方向融合家族（40 配置：2 特征集 × 4 正则 × 5 个体权重）：direct 最好 205 < upstream 222，
    open/close 也全面落后 → 无候选通过 `direction_eligible`。
  - 因果双阈值状态机家族（32 策略 × 3 模式 = 96 次）：0 通过 `trace_guard`；
    强阈值把 rest_affected 84→5 但 open/close 命中崩塌（0–1/64/95）。
  - 诊断（R07–08，非评分口径变更）：运动头在静息 vs 动作评分窗几乎不可分
    （中位 0.639 vs 0.683）；最强帧方向正确率 52.5%；
    训练折外基础模型逐 trial 方向准确率 流 48.1% / 提示 55.1%（个体差异 36–57%）。
  - 结论：静息误启动与方向混淆是冻结特征分数流的信号瓶颈，决策策略与线性融合层
    无法在不摧毁命中的前提下修复。按预登记回退：`primary_method = upstream`（保留原版）。
- R3C 统一评估器源码（Tools/R3C 14 个模块）与 28 项单元测试全部通过。

## 数据环境（重要）
- R3C 根目录：`D:\Neuralife-R3C\root`（C: 只剩 3.4GB，D: 余量 451GB）。
  控制文件复制自冻结 pair-focus 根；bank 由原始 GDF 用基线相同代码重建。
- 冻结 pair-focus 根（只读，另一会话受控数据，绝不修改）：
  `C:\Users\Ait\AppData\Local\Neuralife\R3_20261221\A\results\pair-focus-20261222`。
- 原始 GDF：S01=Desktop EEG-Data/Batch05/Ofner2017/S01_MI；S02=EEG-Data/Ofner2017/S02_MI；
  S03–S15=AppData R3_20261221/A/data/Ofner2017/Sxx_MI；GDF sha 与 direction-20261222 缓存清单逐一核验一致。
- `np.savez` 字节级确定（zip 时间戳固定 1980），重建文件与冻结清单摘要 150/150 一致。
- R3C 实验输出：`C:\Users\Ait\AppData\Local\Neuralife\R3_20261221\C\results\r3c-20261222\`
  （search/ 已生成；freeze/、retest/、report/ 待生成）。

## 进行中
- 推送分支 `r3/c-eeg-optimization-20261222` 到 GitHub 并核验远端 SHA；
  推送后停止两小时复核任务。

## R09–10 冻结回归要点（2026-12-22）
- 提示/540：original 245、upstream 288（交叉 99/89，静息判动作 37/31）。
- 连续：两者静息启动均 65、受影响段 74；反向段 146/145；无反向命中 97/98。
- 逐人配对：upstream 提示正确数 +43 [24, 61]，12/15 人改善；
  方向 direct 差 +1 [-10, 12]，6 改善 6 退化——方向层面无实质优势。
- 修复一处复测自助簿记索引（per_subject 方法键控误用），已重冻结重测（abeb220f）。

## 约束复述
R01–06 只训练；R07–08 只选候选；R09–10 冻结后一次性回归。
不泄漏、不改评价口径、负结果如实保留；每小时不做 human-in-the-loop。
