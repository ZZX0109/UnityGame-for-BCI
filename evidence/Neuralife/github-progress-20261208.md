# Neuralife GitHub 进度快照 — 2026-12-08

## 范围与固定基线

本页汇总本轮对公开候选分支和对应证据的只读核对结果，方便后续研发从精确提交继续。它不是阶段验收，也不代表候选已进入生产。

- 生产基线：`codex/virtual-hand-r20-demo-integration` @ `a0fb6473cadd44de2255b57c502783893540dea2`
- 人体追踪参考：`codex/game03-integrated-repair` @ `50a69610f9e31c1f588e11db49360a1c883a38ef`
- 管理基线：`codex/virtual-hand` @ `1cb689992dc5201bf4270dc0ecc9c94c66c58833`
- 远端核对：2026-12-08 使用 `git ls-remote` 检查下表各分支；列出的公开头与对应本地报告提交一致。

## 阶段与候选分支

| 阶段 | GitHub 分支 / 精确头 | 当前记录 | 验收边界 |
| --- | --- | --- | --- |
| A1：基线与资产对账 | [`codex/neuralife-a1-audit-20261207`](https://github.com/ZZX0109/UnityGame-for-BCI/tree/codex/neuralife-a1-audit-20261207) @ `3672c3de2c3e6ea19f8c629be7e0fdd3f12e033e` | 基线、候选 SHA、Elena 资产与路由链静态审计已推送；并补充 A3/A6 风险审查。 | 静态审查不等于实际双手运行验收；没有新增真实人体或设备测量。详见 [A1 审计](A1-baseline-audit-20261207.md)。 |
| A2：26 关节到 20 通道 | [`codex/neuralife-a2-geometry-flexion-20261207`](https://github.com/ZZX0109/UnityGame-for-BCI/tree/codex/neuralife-a2-geometry-flexion-20261207) @ `ebd2e4a35addded2f0c39869f3ca4f599b08f37d` | 仍为部分完成、尚未验收。候选进展记录 EditMode 714 项通过，PlayMode 与生产基线有相同的 17 项失败；单通道证据为合成追踪。 | MissingCollider 等基线失败阻碍完整 Elena 场景证明；不代表真实光学输入。见 [A2 进展报告](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a2-geometry-flexion-20261207/evidence/Neuralife/A2-retargeting-progress-20261207.md)。 |
| A3：双侧腕部与解剖姿态 | [`codex/neuralife-a3-wrist-20261207`](https://github.com/ZZX0109/UnityGame-for-BCI/tree/codex/neuralife-a3-wrist-20261207) @ `70f0622aca253539f93d33585505488cb205bdda` | 仍在进行。候选记录腕部定向 PlayMode 10/10、全量 PlayMode 119/130（11 项失败）及软件轨迹。 | 静态复核发现共享 held-wrist 状态可把一侧最后姿态持续发给双手；PS 仍写入腕部复合姿态，没有独立前臂旋转输出。软件轨迹不是人体/光学测量。见 [双侧状态审查](A3-bilateral-wrist-state-review-20261208.md) 与 [解剖腕路径审查](A3-H06-anatomical-wrist-path-review-20261208.md)。 |
| A6：逐帧质量评价 | [`codex/neuralife-a6-frame-trace-20261208`](https://github.com/ZZX0109/UnityGame-for-BCI/tree/codex/neuralife-a6-frame-trace-20261208) @ `864b1f8996e290ec7d01e6421c2ad177d207cdc3` | 有较完整的软件轨迹实现，尚不能判为完成。 | 指尖/IK 残差、可达率和通用目标关节旋转误差缺失；没有与该候选 SHA 对应的 PlayMode XML 或运行轨迹。见 [A6 覆盖审查](A6-motion-trace-coverage-review-20261208.md)。 |

A4 多指 IK、A5 多模式统一、A7 抓握/接触接入和 A8 完整运行时，本快照没有找到足以关闭阶段的统一双手验收证据；后续应按阶段补齐精确基线、新提交、通道映射、XML、Elena 场景左右对照、未预设输入负例及轨迹 SHA256。

## H02 集成所有权与本次变更

CODEX-H02-110 当前工作树由另一执行者使用，检查时位于 `b454bd60ea0d13323f372c9654fc060ba555802b` 且含未提交改动。本次没有改动、暂存、提交或推送该工作树，也没有修改 `NeuralifeDemoController`、`VirtualHandHost`、`HandInputRouter` 或 `HandRigDriver`。

本次只新增本状态快照到 A1 审计分支；没有运行 Unity 测试、没有合并候选代码、没有更新生产分支。
