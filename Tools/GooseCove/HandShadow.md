# 单杯虚拟手只读计分

这项离线试验只读一段抓持记录。PowerShell 7.4 及以上版本在内存中加载本分支的 `BreakfastFacts`、`BreakfastOrder` 和 `BreakfastDock`，创建独立的 B 单杯订单，使用种子 74、无遮挡布局和记录中的手侧。工具没有场景引用，不发驻车许可，不改正式订单、鼠标入口或 A 的原始记录。

在 GooseLink 根目录运行。第二条命令的输入是本机 A 的既有桌面仿真记录。可追加 `-OutFile` 和全新的 `*.shadow.jsonl` 路径单独保存一行结果。工具拒绝覆盖旧文件。

~~~powershell
pwsh -NoProfile -File Tools/GooseCove/test_hand_shadow.ps1
pwsh -NoProfile -File Tools/GooseCove/hand_shadow.ps1 -IndexPath ../Opt/evidence/HOI/free-065437/index.ndjson
~~~

输出含输入类型、试验标识、判定、原因、各阶段帧数和独立计分事件。只保留汇总，不输出姿态、会话标识或轨迹。已观察到充分证据时，`success` 表示完成落稳，`failed` 表示过早松手、撞盒、放偏或掉出托盘。失追、抓持中断、缺帧、来源不明、缺少支撑、落稳时间不足等均为 `unknown`。

## 现有记录与待核对的输入

A 的 `DeskGraspIndex` 记录了物理绑定及其结束原因。`free-065437` 和 `free-033005` 两份杯 601 索引分别读出 1 次开始、94 帧持有、0 次主动释放、1 次绑定结束。它们均标为 `SyntheticDesktop`，世界坐标为物件中心，缺少后续杯底支撑与落稳帧。两份结果均为 `unknown / binding_ended`。独立夹具验证覆盖左右手、正确放置及异常情况。尚无可核对的真实虚拟手完成记录。

下表是供 A 核对的单杯输入约定。`VirtualHand` 标记、桌面映射与两项接触事实仍需采集端提供。来源标记仅供筛选，工具无法单独证明来源。只读已确认来历的本地文件。

| 检查 | 约定 |
|---|---|
| 文件 | 每行一个 JSON 对象，一份文件仅含一次杯 601 抓持。沿用 `DeskGraspIndex.Fact`，`source=A`、`version=1.0`、`kind=grasp`、`input=VirtualHand`。桌面仿真仅在内存测试中允许走计分路径。 |
| 身份与时钟 | `runId`、`session`、`epoch`、`sourceEpoch`、`generation`、`holdId` 和手侧不变。`seq`、`sourceSeq`、`physicsStep` 分别逐帧加一。`sourceTime` 与 `receivedTime` 同属 `UnityRealtime` 秒，按采集时的时差判新鲜度，帧龄小于 45 毫秒，接收间隔至多 150 毫秒。 |
| 姿态 | 采集端映射为 `frameId=table-m`，`pose` 为直立杯底的三维位置和四元数。禁止直接更名 `world-m` 或从掌心猜测杯底位置。 |
| 开始与持有 | 依次发送 `start`、连续 `hold`。保持追踪，`supportMask` 与 `supported` 一致，同一物件的接触解算确认 `confirmedContact=true`，保持至少 80 毫秒，在托盘外抬起至少 25 毫米并进入杯垫区。 |
| 释放与落稳 | 一次 `release` 后连续发送 `rest`，保持同一抓持标识、`explicitOpen=true`、`supported=false`。每帧 `rest` 都需独立的 `bottomSupported=true`。正式规则复核位置、速度、偏移和至少 240 毫秒的落稳过程。`cancel` 或丢失绑定均不能代替松手。 |

下一次联调需要 A 提供一段具备上述事实的记录，并与同一操作的原有判定核对。当前保留鼠标练习，虚拟手预测没有接管游戏。
