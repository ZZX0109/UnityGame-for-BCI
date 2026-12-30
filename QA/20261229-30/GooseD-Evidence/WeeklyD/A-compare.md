# E50 早餐联动对照（2026-12-29）

**A 有 9 个联动和 4 个权限用例的历史通过记录。** [PlayMode](../../A-Verify-1229-1008/station4/tests.xml) 和 [EditMode](../../A-Verify-1229-1008/editStation4/tests.xml) 的 `base.txt` 均指向 `b3bd2025`。从该提交到 Opt `5e68521a`，`Assets/GooseCove`、`Assets/Neuralife/Wheelchair` 和 R6 的 `Shared/BreakfastStation.cs` 无版本差异，两次运行的状态记录也未列出这些源码的改动。本次只核对现有记录，尚无 `5e68521a` 整版复跑结论。

**D 车旁版**以 GooseLink 本地 `5fb7dae2` 为准。[增量补丁](D-02dc8841-to-5fb7dae2.patch) 相对 D 的 `02dc8841` 生成，供 A 对照选取，不能直接覆盖 A 的入口。[本轮 PlayMode](full.xml) 的轮椅和早餐测试通过 143/143 项，其中早餐 29 项，包含 19 项车旁联动及 10 项早餐专项。B 的三项异常和四项同名权限测试均通过。

[订单核对](weekly-audit/audit.json) 覆盖 54 局合成输入，B 12 局、K 5 局、L 37 局。5 局完成、49 局中止，无配对错误。中止含主动取消和故障注入，不能据此推算玩家成功率。

**独立备用版**保留 GooseD `be76f500`。[play4.xml](../play4.xml) 中 6 个早餐用例通过，运行时间早于该提交，仅作历史参考。

## 逐项覆盖

A 联动名称省略 `LinkedBreakfast` 前缀。D 的场景名对应 `BreakfastStationRoundTrip`。下表区分行为相近与逐项复现。

| A 用例 | D 车旁版 | GooseD 备用版 |
|---|---|---|
| Normal | A 默认 5 级带盒。D 的 `blocked` 是 K、2 级带盒，`pair` 检验完成后回中重握倒车 | 2 级推盒后可送杯，不覆盖驾驶 |
| FocusLoss | A 在默认带盒订单持杯时失焦，随后重握倒车。D 的 `focus` 是 B 单杯失焦，另测 L 三阶段失焦 | 无车旁撤权及重新驾驶 |
| Cup | B 的 `completed` 完成单杯，另测快点、错垫及未稳 | 5 级有模拟驻车控件检查 |
| Push | K 的 `blocked` 测被挡、部分推开仍拒绝、完全推开后交杯 | `PointerBlockedRetryAndJournal` 测被挡后重试 |
| Pair | L 的 `pair` 拒绝先吐司和重复交杯，1/2 锁车，2/2 完成 | `PointerLevels` 测双件顺序及摆放 |
| PairDisconnect | `pair_disconnect` 在 1/2 撤权，保留一次确认并中止 | 无 C 许可链 |
| StalePointer | B 的 `stale` 测持杯样本恰好达到 45 毫秒，L 另测超龄松手 | 无相同车旁用例 |
| PointerExit | B 的 `tracking_lost` 测离窗，L 另测三阶段离窗 | `PointerExitOnReleaseDoesNotScore` 实测偏离托盘，不能替代离窗 |
| RepeatedPress | B 的 `ambiguous_edges` 测同一步先松再按，L 另测重复按下 | 无相同车旁用例 |
| SimulatedPermitCannotUnlockLinkedOrders × 2 | `BreakfastPlayTests` 同名通过，2 级 Blocked、3 级 Side 均拒绝模拟许可 | 仅 5 级接受 Dock，无法覆盖 2、3 级有效联动 |
| TimeoutRequiresFreshEmptyHand × 2 | 同名通过，外部抓取超时后检验仍有支撑和确认空手两种结果，增加未清手时拒绝再次抓取 | 无同名权限测试 |

L 的 3 个阶段 × 9 种故障共 27 局。170 毫秒松手间隔只在持物时取消抓取，空闲时忽略，三个场景最后均由测试按 Esc 中止。失焦恢复后需先让 C 处理一次无效输入，再重新驻车。另有连续重入 10 次、1/2 暂停恢复和中止后重开。暂停中撤权仍中止，保留 1 次确认。

两份 D 工程中，仅车旁版有 C 锁车、撤权及重握的验证记录。独立练习的 6 个早餐用例在车旁项目也有通过记录，未发现仅独立版通过的共同用例。未覆盖的项目不记为失败。

## 建议交给 A 的增量

1. 保留 A 的 R6 入口、菜单、驾驶许可和 `E50Station.cs`。该文件含 `IStationStep`，与 GooseLink 内容相同。仅移植 D 的空手接单、重复按下拦截及 L 在 1/2 空手时按 P 暂停恢复。失焦或撤权后重新驻车、重新接单，保留上一局记录。
2. 保留 A 的 `runId=session` 和 `permit=C.station`。D 每单独立生成 `runId`，用 `retryOf` 指向上局。A 以 `session + epoch` 区分订单，另记重试来源的 epoch。按各自序号核对 C 与 D 日志，分别保留物理时钟和操作时钟。票据失效时保留 A 的 `permit_lost` 与 D 的 `dock_lost` 原因。
3. 分别评审 `BreakfastDock` 的件数、时长、错误数，`BreakfastTable` 的暂停及终态日志，`BreakfastHud` 的进度提示。先移植 `AwaitingClear` 防重抓及故障用例，再在 A 上复跑原 13 项。鼠标自动抬升、合成输入、外部空手样本分别统计。虚拟手只读计分须另取接触、释放、支撑及落稳证据。
