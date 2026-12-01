# GLM-H16-101 测试报告

**任务**: 视觉和声音反馈、延迟/抖动/空间偏移实验参数（P2, LONG-TERM-V112）
**基线**: 8c053ab；worktree `glm-h16-101`（agent/glm-h16-101）
**运行时间**: 2026-12-01 14:30:18Z（Unity 2022.3.62f3c1 batchmode, EditMode）

## 结果摘要

- 定向 EditMode（`Neuralife.VirtualHand.Tests.GLMH16101Tests`）：**6/6 通过**（exit 0，一次通过）
- XML SHA-256：`552e6ce28c6b7736674169bc984aa9aa56d3aea55b8a369f8eb23e257df7e8bf`

## 交付物

| 文件 | 内容 |
|---|---|
| `Scripts/H16/glm-h16-101.cs` | `GLMH16101Runtime` + `FeedbackExperimentParams`（延迟/抖动/空间偏移/双通道增益）+ `FeedbackCue`（调度时间 = 源时间+延迟+抖动采样；视觉位置加空间偏移；音频不带空间偏移） |
| `Tests/GLMH16101Tests.cs` | 6 个确定性 EditMode 测试 |

## 实验参数行为

1. **延迟**: cue 调度时间 = 源时间 + 延迟（0.15s 验证）
2. **抖动**: 种子化可复现（同种子序列一致），有界 [-J,+J]，跨 cue 实际变化
3. **空间偏移**: 只作用于视觉 cue 位置
4. **增益**: 视觉/音频分别缩放强度（0..1）
5. **守恒**: 负延迟/负抖动/NaN 偏移/越界增益全部拒绝且保留先前配置（可继续正确出 cue）

## 关键实现决策

- **种子化抖动**: `System.Random(seed)` 显式注入，实验可复现；ApplyParams 换种子时重建随机源。
- **反馈单向性**: 本层只加工出站 cue（时间/强度/位置），从不读取或改写测量、控制、接触状态——实验干扰只影响反馈呈现，不污染上游数据链。
- 参数校验失败返回 false 并保留原配置，与 H07-101 调参守恒同款纪律。

## 边界说明

- 无 .Time/.Input（cue 时间由调用方注入）；无依赖安装；无 push/merge；不触碰任何共享 owner。
