# A3 与 D 订单兼容性复核

**现有 WinA3 的 B、K、L 鼠标练习和合成录像不经过外部抓取路径。AwaitingClear 缺失的重抓拦截不影响这三条演示。** 外部手接入前需要修复。录制、人工操作、外部抓取证据分别统计。

## 结论依据

- A3 基线为 [106fce62](../WinA3/base.txt)。使用 [发行清单](../WinA3/Windows文件.csv) 中的 Neuralife.GooseCove.Breakfast.dll，SHA256 为 `96673f5573b42ddb8088e6900daf209179b9c70168b2d8cd087b939663efdaf7`。D 对照来自 [5fb7dae2 的增量](../../GooseD-Evidence/WeeklyD/D-02dc8841-to-5fb7dae2.patch)，核对了 Order、Facts、Dock 三个源码文件的补丁目标哈希。
- [A3 车旁入口](../../A-Sim-1229/Assets/VirtualHand/Experiments/R6/Shared/BreakfastStation.cs) 在车辆停稳、授权已释放、车票有效时调用 BindStationPointer。B 为 5/Clear，K 为 2/Blocked，L 为 3/Side。[BreakfastTable](../../A-Sim-1229/Assets/GooseCove/Breakfast/Runtime/BreakfastTable.cs) 的 stationPointer 为真，人工使用 Mouse，显式演示参数启用 Synthetic。只有共享摄像机且不走站点指针时才创建 External 与 BreakfastFacts。
- [BreakfastOrder](../../A-Sim-1229/Assets/GooseCove/Breakfast/Runtime/BreakfastOrder.cs) 的 AwaitingClear 只在 External 开始抓取、有支撑且未张开时置真。鼠标松手以 open=true、supported=false 发出 Release。L 首件落稳后 Count=1、目标为吐司，仍有未完成订单，C 继续锁车。Esc 中止保留一件确认，重新驻车并领取新 epoch 后从零开始。正常结束仍需两件确认，清手后重新握杆才能倒车。
- [C 站点](../../A-Sim-1229/Assets/Neuralife/Wheelchair/Runtime/E50Station.cs) 收到中止时清理站点，未完成订单不会触发正常交付。真实失焦可先走车端 Suspend → Interrupt → interrupted，也可先走桌面 Pause → focus_lost。两条路径都终止订单，首个终态生效。恢复焦点后须重新驻车接单。离线探针仅注入订单层中止，未测试 Windows 焦点事件顺序。

| 边界 | A3 预期和观测 |
|---|---|
| 45 ms 指针年龄 | 车旁观察者直接判 stale 并中止。订单层过期样本取消本次抓取。 |
| 150 / 151 ms 观察间隔 | 在许可仍有效时，150 ms 仍持有，151 ms 取消。Mouse、Synthetic 可接受新按下。External 要求新鲜、跟踪有效、张开且无支撑的 Open。 |
| 200 ms 驻车许可 | 许可达到期限即撤销，中止不可补发。C 站点另有 120 s 总时限，超限关闭站点。驾驶输入超时和订单间隔属于不同判定。 |
| L 的 1/2 | 首件落稳后不再 Busy，仍 Pending。失焦、Esc 或失去许可均保留计数 1 并中止。A3 无 D 新增的 1/2 按 P 暂停恢复。 |

## 同输入离线复验

使用 [OrderProbe.cs](OrderProbe.cs) 和 [run_order_probe.py](run_order_probe.py)，.NET 10 直接引用 A3 已发行 DLL。D 仅编译上述三个原样源码。接收许可为合成 DockFrame，订单调用采用固定样本，无 Unity、真人、外设或实际车辆运行。[逐项数据](order-probe.csv) 保留失败，运行脚本返回 2 表示仍有失败。

| 范围 | WinA3 | D 5fb7dae2 |
|---|---:|---:|
| Mouse，B/K/L 正常、失焦中止、45 ms、150/151 ms、200 ms 和 L 半途三项 | 18/18 | 18/18 |
| Synthetic，同组 | 18/18 | 18/18 |
| External，直接输入及经 Facts 转换 | 4/6 | 6/6 |

两条失败路径均为 External。先建立 ticket 1，间隔 151 ms，随后发送仍有支撑的张开样本。AwaitingClear 仍为真，但 A3 错误接受 ticket 2，进入 Holding，确认数为 0。直接 Feed 和通过 Facts.Read 都复现。若中止，A3 能正确报告 pending=true、handsFree=false。收到真正空手的新样本后，两版均能重抓。

## 现场范围与版本选择

[WinA3 合成运行记录](../WinA3/recordings.csv) 中 B、K、L 三次及 [L 半途取消再接单](../WinA3/Restart/e50-check.json) 均完成。启动前先松开鼠标，在窗口内接单，失焦后按撤权流程重新驻车并接单。A3 接单没有 D 新增的 EmptyPointer 检查，A3 只拦截同批松开后再次按下，D 另拦截连续按下和按住再按。避免把这些尚未合入的保护作为演示能力。

建议保留现有 A3 演示包、入口、C 许可、runId=session、epoch 和 permit=C.station。D 的新入口和独立 runId/retryOf 日志协议不可直接覆盖 A。只有 External 防重抓建议独立移植。原 [A3 EditMode 记录](../editA3/tests.xml) 有四项早餐权限测试通过，覆盖模拟许可和超时后清手，缺少未清手就重抓的反例。

## A3 可选补丁和验证

[A3-AwaitingClear.patch](A3-AwaitingClear.patch) 保留为独立补丁，未应用到任何工程。SHA256 为 `0e358cc8e916eda3fbca9667bef1fac466b30b595f02659bb3725438b219cb43`。

1. BreakfastOrder 在等待态先处理有效空手证明，若仍 AwaitingClear，则拒绝推盒和开始新抓取，不推进票号及尝试次数。
2. BreakfastFacts 在 start 入口先拒绝未清手状态，避免过早替换 Holder 或消耗新的 holdId。清手后同一新 holdId 可正常使用。
3. 新增 [BreakfastAwaitingClearTests.cs](BreakfastAwaitingClearTests.cs) 及其 .meta。现有四项权限测试、阈值、D 的其他差异、桌面入口、许可和日志协议均保持原状。

运行 `python -B -X utf8 A-Week-1229/Drive/check_order_patch.py`。脚本核对 A3 文件哈希，在 Drive 的临时目录编译，所有验证通过后才生成独立补丁。

| 证据 | 基线 | 临时副本 | 范围 |
|---|---:|---:|---|
| [相同 42 项订单输入](order-patch-42.csv) | 40/42 | 42/42 | .NET 10，A3 实际 DLL 与 A3 三个源文件逐行结果一致。 |
| [原 4 项权限方法](order-patch-edit.csv) | 4/4 | 4/4 | 原项目 NUnit，直接调用原方法。 |
| 新增 4 个反例 | 0/4 | 4/4 | 5 级、3 级错误重抓，未清手推盒，错误消耗 holdId。附带验证清手后正常抓取、推盒和沿用先前被拒的 holdId。 |
| 新增 2 个正例 | 2/2 | 2/2 | 鼠标及合成指针超时后可接受正常新按下。 |

项目自带的 net35 NUnit 使用 CallContext，[首次 .NET 10 兼容性错误](order-patch-dotnet10-incompatible.csv) 属于测试环境问题。改用 Windows .NET Framework 和原 NUnit 库直接执行补丁前后的测试方法。该框架不支持发行 DLL 的 netstandard 2.1 引用，因此十个测试方法使用原始 A3 源码及它的临时副本。此结果不能代替 Unity Test Runner，正式整合后仍应复跑 Unity EditMode、PlayMode 和实际播放器。
