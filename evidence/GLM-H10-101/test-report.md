# GLM-H10-101 — R3 测试报告（R17 基线， fingertip-to-palm transfer）

> 本报告取代 6/6 时代（R15 基线 8c053ab）的旧 tracked 报告。当前分支 `agent/glm-h10-101-r17`，基线 **259ea61（R17）**。

## 实现要点（r3 定稿）

- **规范样本复用**：轨迹存储 R17 `PalmRelativePoseSample`（经 `TryCreate` 构造，身份/正 SourceEpoch/有限性校验），平行类型 `TransferPoseSample` 已删除——符合 MSG-CODEX-R17-ASTRA-READY-DELTA（零重复几何/记录）。
- **单调轨迹时间**：`FeedTranslation` 拒绝 `time <= 上一已收养样本 TimestampS` 的采样；拒绝是事务性的（Travelled/相位不动）。
- **锚点误标修复**：`OnDown` 不再用调用方坐标系的 `e.Point` 伪造锚样本；轨迹从第一个正确标注的 Feed 样本开始。
- 非拥有型场景层：只消费已验收 H08 接触事件 + 调用方平移观测，只产日志——零接触事件发射。

## 测试结果（实测）

- 定向 EditMode `Neuralife.VirtualHand.Tests.GLMH10101Tests`：**10/10 PASS**（Unity 2022.3.62f3c1 batchmode exit 0）
- 结果 XML：`evidence/GLM-H10-101/targeted-r3.xml`（tracked）
- XML SHA-256：`2aa72525fd8e26cb0847e0404fbe56a69cd0d9c941487d327571b5427fb5bf7b`（与 evidence/GLM-H10-101-r3-results.json 记录一致；同一文件、无重跑）
- 提交：`dc99aaa`（r3 实现+测试）+ `ac43d19`（H10 folder meta）+ 本报告/XML 跟踪提交

## 用例清单（10）

Acquire_OnFingertip_ThenSlideToPalm / BothHands_IndependentScenarios / CancelMidSlide_IsDrop / InvalidConstruction_AndNonFiniteTranslation / PassOff_BetweenFingers_ResetsTravel / R2_FeedWithWrongObjectId_IsRefused / R2_StaleForeignObjectCancel_DoesNotDropActiveCarry / R2_Trajectory_RecordsCoordinatePoseSamples（R17 语义重写）/ **R3_NonMonotonicFeed_IsRefused** / TranslationOnEmptyHand_IsRefused

## 局限

headless batchmode 无视觉证据；平移为调用方观测输入（非物理仿真）。
