# GLM-H14-021 测试报告

**任务**: Provider-neutral EEG/EMG intent stream seam + 确定性重放适配器（P2, P4-INTENT-STREAM-SEAM）
**基线**: 8c053ab；worktree `glm-h14-intent-seam`（agent/glm-h14-intent-seam）
**依赖**: CODEX-H18-001、DS-H14-021 均 ACCEPTED
**运行时间**: 2026-12-01 14:32:03Z（Unity 2022.3.62f3c1 batchmode, EditMode）

## 结果摘要

- 定向 EditMode（`Neuralife.VirtualHand.Tests.IntentReplaySourceTests`）：**8/8 通过**（exit 0，一次通过）
- XML SHA-256：`470bb8d671ef0d2f2f409b3be2894766fa48c34daa32469ccd0b1e345c3a1a08`

## 交付物

| 文件 | 内容 |
|---|---|
| `Scripts/Runtime/Intent/IIntentSource.cs` | 类型化接缝：`IIntentSource`（TryRead/ResetSegment/Validate）+ `IntentPacket`（schema v1，modality MI/ME/MA/AO、EEG/EMG 标签、decoder version、calibration epoch 全程携带）+ `IntentRefusalCode` + `IntentReplaySource`（不可变 fixture 重放） |
| `Scripts/Runtime/Intent/IntentReplaySource.cs` | `IntentReplay.FromFixture` 工厂入口（spec 命名路径） |
| `Tests/IntentReplaySourceTests.cs` | 8 个确定性 EditMode 测试 |

## 边缘案例覆盖（规格全项）

1. **重放确定性**: 两次遍历逐包一致（ResetSegment 后逐字节确定性）
2. **NaN 置信度**: BadConfidence 拒绝，后续有效包继续可读（skip 不卡死）
3. **越界置信度** (1.2): 拒绝
4. **迟到包**: NonMonotonicTime 拒绝
5. **类不匹配**: 未声明类拒绝（零隐式类映射；declared classes 来自 fixture 显式集合）
6. **校准/版本变更**: ProvenanceChanged 拒绝（decoder version 或 calibration epoch 变化）
7. **schema 不符**: SchemaMismatch 拒绝
8. **段源头绑定**: decoder version / calibration epoch / modality label 在构造时绑定并暴露

## 关键实现决策

- **拒绝而非修复**: 所有无效包按类型拒绝（skip+返回 refusal），从不静默纠正——低维意图不得与关节测量/辅助混淆。
- **不可变重放**: fixture 构造时防御性拷贝，外部改动不影响确定性；ResetSegment 仅重置游标。
- **provenance 全程携带**: 每包自带 modality/label/decoder version/calibration epoch，下游无需猜测来源。

## 边界说明

- 仅合成离线 fixture；无患者数据；无硬件/临床声明；无实时解码精度声明。
- 无 .Time/.Input；无依赖安装；无 push/merge；不改 decoder 模型。
