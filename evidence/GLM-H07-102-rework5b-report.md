<!-- rework 5b (v20 kimi-k3 review fix), 2026-12-02 -->

## 修复（`H07/glm-h07-102.cs`）

审查指出的缺陷：epoch-refusal rollback 只覆盖 Down——Up/Cancel 在 switch
里先执行 `_activeEpisodes.Remove(e.Finger)`（:315-316），随后才到 epoch
比较（:322），而回滚（:326）要求 `e.Type==Down`。因此一个 epoch 被拒的
Up/Cancel 会**静默杀死**活 episode。

**修复**：回滚按 switch 各臂的实际突变方向精确还原——
- 被拒 **Down**：移除其添加的 episode（原行为保留）；
- 被拒 **Up/Cancel**：**恢复**其移除的 episode（`_activeEpisodes[finger]
  = e.ObjectId`）；
- **Held** 无 ledger 突变（只验证），无需回滚。

## 新增回归（3 个）

- `Rework5_EpochRefusedUp_EpisodeSurvives`：被拒 Up 后 episode 存活，
  且后续真实 Up 在权威 epoch 下正常终止（恰好一次）
- `Rework5_EpochRefusedCancel_EpisodeSurvives`：被拒 Cancel 后 episode
  存活，后续 Held 照常转发
- `Rework5_EpochRefusedDown_NoPhantomEpisode`：被拒 Down 无幽灵 episode
  （原回归保留），后续匹配 epoch 的 Down 正常准入

## 测试证据

**27/27 通过，EXIT=0**（`evidence/GLM-H07-102-rework5b.xml`，2026-12-02）；
v20 审查已验证的 6/7 项（authoritative epoch 绑定、Submit 后置比较、
loss/stale 不重绑、old-epoch-after-recovery）全部保留。

## 诚实范围说明

一次回滚方向错误被自己的测试当场捕获（首版对被拒 Up/Cancel 也执行
Remove——那是 switch 已做过的突变，等于拒绝后再杀一次 episode）；
修正为按突变方向精确还原。审查第 7 点（evidence-chain defects：
ignored logs not committed 等 5 项）属另一会话已领取的 H08-021 kimi-k3
审查范围，不在本任务。
