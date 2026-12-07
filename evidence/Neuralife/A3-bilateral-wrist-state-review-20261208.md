# A3 候选双手腕部状态审查 — 2026-12-08

## 精确候选与基线关系

审查对象为 `codex/neuralife-a3-wrist-20261207`，候选 HEAD `70f0622aca253539f93d33585505488cb205bdda`；本轮 `git ls-remote` 核验该分支远端头与此 SHA 一致。候选报告将 `48cbfc1a76da440c8b58ec41e2a9e7c8106bf73c` 作为 A3 基线，该提交是尚未验收的 A2 候选。候选和 R20 的 merge-base 是生产 SHA `a0fb6473cadd44de2255b57c502783893540dea2`，因此该分支包含尚未通过阶段验收的 A2 代码和 A3 变更。

分支中的 `Assets/VirtualHand/Experiments/PhysicalGrasp/NeuralifeDemoController.cs` Git blob 为 `5ca29f78e7d40406848ff64922b115ef36b3376d`，与 R20 完全相同；H06-110 已验收候选 `b454bd60ea0d13323f372c9654fc060ba555802b` 中对应 blob 为 `20a05f84aa3ee3c93a05217ffe1671eaf233352c`。所以 A3 分支虽然复用了腕部实验接口，但没有带入 H06-110 的逐侧控制器缓存修复。

## 发现：持续输入会把最后一次腕姿发给双手

R20 控制器用单组 `_wristPosition`、`_wristRotation`、`_wristSet` 保存腕部状态（`NeuralifeDemoController.cs:64-66`）。每次 `SubmitWrist(hand, positionM, rotation)` 接受后都会覆盖这组共享值（`370-385`）。之后 `Update()` 对左、右手都调用 `StreamHeldPose`（`403-417`），而两个 held frame 都从同一组共享值读取腕姿（`426-432`）。

A3 腕部实验控制器虽按左右侧保存角度，并逐侧调用 `SubmitWrist`（`AnatomicalWristLabController.cs:166-207`），但在常规 JointControl 更新中，一侧最后提交的姿态会被重新发给左右两侧。因此候选不能保证目标要求的持续双手 XYZ 与四元数独立性。H06-110 的精确验收提交已有 `_wristPositions[2]`、`_wristRotations[2]` 和 `_wristSetPerSide[2]`，并在每个侧别的 held frame 中读取对应槽位（`b454...:64-71, 415-441, 489-500`）。

现有 `RepeatedSideSwitching_BothHandsIndependent` 测试在 `AnatomicalWristLabTests.cs:105-133` 检查两侧实验控制器的 `AcceptedReadback` 值；它没有在后续 held-pose 更新后再断言 Router 左右最终快照仍保有不同腕姿。`AcceptedReadback` 返回 `SideState.LastAccepted`，而 `RefreshReadback` 只在该侧 `ReadbackPending` 时更新并随即清除 pending（`AnatomicalWristLabController.cs:302-303, 456-486`）。因此该测试读取的是最近一次由该侧提交触发的缓存值，不是持续路由状态的对照。

## 已有证据与限制

候选自己的 [A3 进展报告](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a3-wrist-20261207/evidence/Neuralife/A3-wrist-anatomy-progress-20261207.md)记录腕部定向 PlayMode 10/10、全量 PlayMode 119/130（11 项失败）及四行软件命令轨迹。轨迹标记 `real_human=false`、`optical=false`；其左右轴仍采用相同的 `software-reference` 约定，不能证明真人追踪或左右解剖校准。本次仅做静态源码/分支审查，没有重新运行 Unity。

除本报告指出的持续双手状态复用外，上一份 [H06 腕部路径审查](A3-H06-anatomical-wrist-path-review-20261208.md)记录的 PS 仍作为合成四元数写到 `FirstPersonWrist`、未单独驱动前臂的差距也适用于该 A3 候选。

## 结论

A3 候选不具备可验收的持续双手腕部独立性，也未建立前臂 PS 输出；其 A2 父代码本身仍是未验收候选。H06-110 精确来源已定位，但 `NeuralifeDemoController` 正由 CODEX-H02-110 执行者修改，本审查未并发修改或导入该文件。A3 需在 H02 文件所有权释放后，将已验收的逐侧状态语义纳入唯一授权链，并加入能够检查多个后续 Router 帧左右状态隔离的负例，再按阶段验收流程验证。
