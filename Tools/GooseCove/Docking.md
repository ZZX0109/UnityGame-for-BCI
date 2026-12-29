# 早餐单杯与 E50 驻车许可

独立第 5 关使用 D 键模拟许可。C 的旧版 `3d60510d` 尚无通用任务契约，`4a546c67` 增加 `IStationTask`。车旁版本在专用 `feature/goose-station-1229` 工作树上基于 `7c639b0f` 编写，调用 C 的 `TryEnterTask`。C 的 `phase=table` 需要同时核对车型、会话、代次、新鲜、已停稳和驾驶锁定，才映射成 D 的有效驻车帧。C 向 D 下发票据，D 只上报结果。D 的 ended 在 C 端映射为 completed。D 不发布运动或解锁指令。

## 调用顺序

1. A 在游戏主线程为一局指定唯一 `runId`、同一 `session` 和映射后的 `epoch`。建 `new BreakfastDock(runId, session, epoch, simulated: false)`。有待完成动作时保留当前实例。复位时先取消旧动作并上报中止，再以新标识建实例。独立模拟建 `simulated: true`，逐步明确传入 `Simulate(parked, now)`。两种入口互斥。
2. 外部模式每步先把 C 映射后的 `DockFrame` 交给 `Receive(frame, now)`。再查 `Allowed(now)`，包括没有新消息的步。只在允许时处理拿取和确认。收到重复帧时 `Receive` 返回 false 且不续期，实际许可看 `Allowed`。同一步全部许可消息必须先于判分。
3. 首次未许可可以继续等待。若 `Revoked`，立即取消持有和待确认，禁止本局再次拿取或得分，调用 `Finish(..., abort: true)`。会话切换、失焦、断开等事件由宿主主动中止，不能靠另一个会话的许可接续旧局。
4. 正常结束调用 `Finish(now, handsFree, pending, layout, seed, attempt, objectId, holdId, reason)`。它仅在许可仍在、双手空闲、没有待确认时成功。异常中止也要报告实际的空手和待确认状态。仅在返回 true 时向 A 传一次 `JsonUtility.ToJson(dock.Result)`。D 的局部序号为 1，合入统一时序时由 A 映射。任务结果不具备驾驶授权含义，回中、重新握杆与离桌条件仍由 C 判断。

## 数据与边界

字段沿用 A 1.0 的 `dock` 和 `result`。C 限定 `vehicleId=E50`，阶段为 `DOCKED` 或 A 样例的 `parked`，必须同时具备 `docked`、`driveLocked`、`fresh`。D 保留 `task=cup`，`status` 取 `ended` 或 `aborted`，另标 `mode=standalone`、`simulated=true` 或 `mode=linked`、`simulated=false`。D 只接收许可，不用它推断任一手的接触、侧别或姿态。

`now` 与 `receivedTime` 为同一单调时钟的秒。C 的 `sourceTime` 在自己的固定时钟域内严格递增，固定单位为 `ms` 或 `s`。A、C 需要先根据源时钟检查 `fresh`。D 额外要求距上次可信接收小于 0.2 秒，数值参考 C 默认输入超时，边界按 D 的保守规则拒绝。停更后即使直接收到新许可也必须重开。不同局、不同会话、旧代次和倒序消息不续期，同会话新代次立即废止当前实例。同一序号的撤销优先于授权。

## 离线复验

在工程根用 PowerShell 7 运行下列两行，成功时没有异常。用例覆盖未停车拒绝、解锁、撤销、重复与乱序、超时、旧票、落稳前退出、单次终态和模拟与外部通道隔离。联合工程另用 BreakfastStationRoundTrip 检查虚拟车体位移及离桌时的授权状态。

```powershell
Add-Type -Path @('Assets/GooseCove/Breakfast/Runtime/BreakfastDock.cs', 'Tools/GooseCove/tests/DockChecks.cs')
[DockChecks]::Run()
```
