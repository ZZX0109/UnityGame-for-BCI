# 经典关外部抓放接入

基线为 `codex/vr-goose-sorting` 的 `71da17f29f2a0d90ef6614ad9d1637a9a5cf5ef6`。菜单 **Tools → Goose Cove → Create Playable Scene**。要重跑经典选择，在 Play 前选 Mouse、Practice、Classic、Either，关闭 Auto Select Ray，固定种子 73，开启 Record Events。H 提示、U 撤销最近仍在盘中的一件、R 新局。

## 输入与物权

- Mouse 和 ControllerRay 是选择。PinchPractice 只供练习。ExternalHold 的来源在 Start 前设置。Use W02 开启时只接受内置球体代理，关闭时由外部适配器提供抓放事实。运行中不要改 Use W02。
- 外部物理对象由抓取系统独占。GooseTable 只更新它自己的展示物体。Observe 和 Release 需要对应展示物体脚底锚点的世界坐标，单位米。外部刚体不能与展示物体共用 Transform。复用已有 Rig 时配置 Rig Camera 和 Tracking Origin。
- 在 Unity 主线程读取当前 Epoch。将一次真实持有映射到同一轮内严格递增的正数 ticket，包括被拒绝的开始尝试。手侧 0 左、1 右。BeginHold 仅在持有已确认时传入 fresh 和 confirmed。Observe 只转发该物体新鲜、有支撑的新观测。篮外抬升到 requiredLift（默认 25 mm）后还须观察到入篮。主动张开时才用 Release，首个有效结算消耗票据。
- **同帧先处理异常**。外部端先合并同一物理步的事件，失追、失去支撑或撤销时只调用 `CancelHold(epoch, ticket, id, hand, reason)`。不要先发 Release。返回 false 表示未匹配当前外部持有或原因无效。成功取消后不能再用同一票据上交。暂停、失焦、重定位、停用或重开后需重读 Epoch。

| GooseCancelReason | goose-cove/2 事件 | 作用 |
|---|---|---|
| Aborted（默认） | stale_or_owner_changed | 外部撤销持有权 |
| TrackingLost | tracking_lost | 手部样本丢失 |
| SupportLost | support_lost | 支撑丢失 |

取消沿用原来的 auto_return，练习若启用 Near Retry 可能在返回前记录 near_retry。不会生成 opening_observed，也不计入收纳。经典分数与早餐订单完全分开。

## 核对依据

1. GooseRound 的六类各三件，容量七。第七件入盘先移除任意位置的同款三件，再检查是否满盘。网页用出生位置寻址。仅对 tests/vectors.test.mjs 的固定牌组，Unity 的 `id = 3 * type + copy` 对应网页的 `pos = type + 6 * copy`，均从零开始。真实重排应保留 id 并查当局的 cells[id]，不能套用固定公式。
2. GooseW02.Tick 先按允许手侧、可拿物体与同球两侧指尖筛选，再以 W02SphereGrip.Supported 确认唯一持有。Disturbed 优先于 Opened。复用帧只维持支撑，既不补入篮也不结算。GooseFrameClock 的样本年龄和相邻帧时间差须小于 45 ms，GooseSession 的相邻观测接收间隔最多 150 ms。
3. 新增 GoosePlayTests 中的两个边界参数组及两个协程覆盖上述两道时限、取消字段不匹配、左右手争抢、重复释放、重开、暂停、失焦、重定位和禁用。真实手部、头显与物理抓放体验另验。
4. 对照整合工作树 Opt 在 `9d514379c7e8cd60ac0bef4e1d5932d468585eea` 的源码。双方都有 Neuralife.VirtualHand.Runtime、Neuralife.VirtualHand.BareHandFreedom 和 XR Management 4.4.1。XR Hands 在独立版锁为 1.4.3，在 Opt 锁为 1.4.0。Opt 缺 W02SphereGrip 和 TrackedDesk，GooseW02 与 FreeHandSandbox 直接使用 W02SphereGrip。勾选框只能改变运行时来源，不能解决编译依赖。整合经典关前需先隔离这两处依赖，并用整合版抓放事实对接。不要覆盖项目锁文件。
