# 鹅湾收纳社 · E50 V2.1 车旁早餐

本机 Windows 鼠标练习，使用虚拟 E50、右手标签与固定种子 74。车身未标定。取放以鼠标按住自动抬升，驾驶和订单都在软件内执行。

## 三步开局

1. 双击交付目录里的 `Start-E50-Breakfast.cmd`，确认右上角为 E50 预览。用 Unity 2022.3.62f3c1 开发时可在 GooseLink 选择 **Tools → Goose Cove → Play E50 Breakfast**。仅本次进入车旁早餐，原 E50 和 Orbit 入口保留。
2. 对准右侧杆帽，出现 HOLD LEFT 后按住左键，看到 GRIPPED 再向上拖。车尾过门后向右转，朝桌前标记直行，松开摇杆。可按空格驻车。等停稳约 0.5 秒并显示 DOCKED 后选一单。驾驶视角按 Home 回正。停车未握杆时 H 切 Atlas 和 Iris。
3. 按 **B** 领单杯，**K** 练推盒，**L** 做双件。按住物品约四分之一秒，抬起后把鼠标指针移到对应垫子中心。看到「位置正确」再松开，等落稳。完成后回中重新握杆，向下拖动可倒车离桌。**C** 仍是原来的取杯练习。

| 订单 | 操作与预期 | 失败后怎么试 |
|---|---|---|
| B 单杯拿铁 | 将咖啡放到有杯形图案的圆垫，落稳 240 毫秒计 1 件 | 快点或过早松手记 early，放到吐司垫记 wrong_area。计数不变，松手后再取。未落稳前中断不计分 |
| K 推开蓝盒 | 按住蓝盒向右拖，移开至少 145 毫米，松手后再送咖啡 | 蓝盒挡住时取杯记 blocked。只推一点仍然被挡，继续右拖后再取杯 |
| L 咖啡与吐司 | 先放稳咖啡显示 1/2，再将黄油吐司放到方垫，确认 2/2 后结束 | 先拿吐司记 wrong_item，重复交杯记 duplicate。两种情况都不加分，松手后按提示取正确物品 |

未停稳、仍握杆、鼠标按住或刚松开的当帧都不能接单。接单后驾驶锁定。独立版 D 模拟许可和 R 重开不适用于车旁订单。

## 双件单中途休息与重开

- 想保留进度时，等数字变为 **1/2**，松开左键，按 **P** 暂停。不要切出窗口。再次按 **P** 继续送吐司。暂停时无法拿取物品，操作时间停止累加，驻车检查及 120 秒整单时限仍生效。
- 要从头再做时按 **Esc**。失焦、离窗、失去许可、整单超时或输入冲突也会中止。将指针移回窗口，松开所有按键，按空格重新驻车，等 DOCKED 后按 **L**。旧局留下 1/2 的中止记录，新局以 0/2 开始，前一局的松手不会提交新订单。
- 右下提示显示扣除暂停后的用时和失误次数。每次拒绝或取消一次操作记 1 次，归位和整单中止不重复计数。持物时失去许可会取消该次操作，核对原因时请区分设备中断和选错物品。

## 复现与记录

- Windows 启动参数为 `GooseStation.exe -nlScene WheelchairIndoor --e50 --goose-station`。保持整个程序目录。使用 `GooseCove.Station.StationBuild.Windows` 构建时传入 `-batchmode -quit -gooseOutput` 和全新目录中的绝对 exe 路径。唯一场景为 `Assets/Neuralife/Wheelchair/WheelchairIndoor.unity`。
- Test Runner 的 EditMode 筛选 `Neuralife.Wheelchair.Tests`，PlayMode 筛选 `Neuralife.Wheelchair.Tests;BreakfastPlayTests`。仅跑早餐可选 `Breakfast`。传入 `-stationEvidence` 和新的绝对 PNG 文件名，会同时在同名加 `-evidence` 的目录保存配对日志。合成键鼠使用独立的 Synthetic 标识，无法替代真人操作和头显验收。
- 本机订单写入 `%USERPROFILE%\AppData\LocalLow\DefaultCompany\Game04-VirtualHand\GooseBreakfast\order-*.jsonl`。每局另有同名 `.result.json`。按 session 和 epoch 对照轮椅试次的 `station-index.ndjson`。源事件保留单调毫秒与扣暂停毫秒，位移为毫米，初始快照为米。对比时按来源、手侧、关卡、布局、种子和构建分组。编辑器构建号为零，需另记提交。
- B、K、L 对应 level 5 / 2 / 3，layout 分别为 Clear / Blocked / Side。三者都要求 linked 许可。D 终态分别为 cup / blocked_cup / cup_toast。C 沿用 breakfast 作为任务总类，按布局区分。中途确认的单件保留在日志里，只有最后一个槽落稳才能结束整单。
- 结果里 `durationMs` 为整单时间，`activeMs` 扣除主动暂停，`confirmed/goal` 为进度，`errorCount` 统计 reject 与 cancel。紧接同一会话中止单重试同一关时，`retryOf` 指向上一局 runId。详见[订单核对和时间线](StationAudit.md)。
- [单杯虚拟手只读计分](HandShadow.md)单独读取 A 的记录。来源、抓持、明确释放、杯底支撑或落稳证据不足时输出未知。正式车旁计分仍使用鼠标练习。

## 版本边界

已同步 E50 专项的 `317aa9990f4dab7499db6002f538f2d6929a07fa` 快照。沿用整合版 `4316ccfd` 的 IStationStep 接口。输入先入队，C 的固定步先判断驻车、时效、超时和中止，再让 D 处理一次鼠标样本。D 仅交回结果，复用原相机和车桌，退出恢复 C 的取杯标记。未修改独立版、共享驾驶控制或实体设备。
