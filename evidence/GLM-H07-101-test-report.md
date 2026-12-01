# GLM-H07-101 测试报告

**任务**: Unity实时One Euro/Kalman候选滤波及参数调试（LONG-TERM-V112-101, P1）
**基线**: 8c053ab（R15 integration 后代，单 composer）
**运行时间**: 2026-12-01 13:47:53Z（Unity 2022.3.62f3c1 batchmode, EditMode）

## 结果摘要

- 定向 EditMode 测试：**8/8 通过**（exit code 0）
- NUnit XML：`Logs/glm-h07-101-editmode-results.xml`
- XML SHA-256：`fd965916d3bb26a3ea920574716bf69717e156c0699e2f9dcd7a44c6afa18e87`

## 交付物

| 文件 | 内容 |
|---|---|
| `Assets/VirtualHand/Scripts/H07/glm-h07-101.cs` | `AxisCandidateFilter`（One Euro + 1-D 恒速 Kalman 双候选并行）+ `GLMH07101Runtime`（jitter/lag 同报 + 差分检查） |
| `Assets/VirtualHand/Tests/GLMH07101Tests.cs` | 8 个定向 EditMode 测试 |

## 测试用例（全部 Passed）

1. `Candidates_Differ_OnTheSameMovingStream` — 同一输入流上两候选输出差分 ≥1e-4（防"纯回显"候选）
2. `Jitter_And_Lag_AreReportedForBothCandidates` — jitter 与 lag 双候选同时上报；噪声正弦流上两候选输出抖动均低于原始输入（平滑生效）
3. `Tuning_HigherBeta_ReducesLagOnFastMotion` — β 0.001→0.5 快速运动 lag 显著下降（live 调参可观测）
4. `Kalman_Tuning_ChangesTheOutput` — 高测量噪声 R 的 Kalman lag 大于信任测量的 Kalman
5. `Tuning_RejectsNonFiniteAndNonPositive` — 非有限/非正参数被拒绝且保留先前配置
6. `NonFiniteSample_IsTypedRefused` — 非有限样本/负时间戳抛 `ArgumentException`（typed refusal）
7. `ContractBounds_OutputsStayInsideDeclared01` — 双候选输出恒在 0..1 声明契约内
8. `Reset_AllowsASeamRestart` — Reset 后首个样本原样直通（接缝重启）

## 关键实现决策

- **双候选并行**: One Euro（自适应截止 `MinCutoff + β·|dx̂|`）与 1-D 恒速 Kalman（predict-update + 阻尼速度学习）跑同一采样流，互不共享状态，可逐样本 diff。
- **契约钳制**: 两候选原始输出可能瞬态越过 0..1（Kalman 预测外推、One Euro 振铃），`Step` 出口统一钳制到声明契约——原始值不落盘。
- **速度学习阻尼**: 初版系数 0.1 会把新息噪声积分进速度估计（抖动反超输入），降为 0.01 后速度仅跟随慢趋势；配合默认 Q=0.001/R=0.1 稳态增益 ≈0.09，实现真平滑。
- **调参守恒**: `TuneOneEuro/TuneKalman` 拒绝非有限/非正参数时保留原配置，live tuning 不会因误输入丢状态。

## 边界说明

- 本任务为候选滤波与调参面（度量+diff+Reset），未接任何生产控制路由——不改动共享生产状态，验收后由 Codex 决定集成点。
- 未使用 .Time/.Input 命名空间；时间戳由调用方注入（`double` 秒）。
