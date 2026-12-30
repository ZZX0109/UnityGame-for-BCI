# C 停车练习与车旁许可的边界

本次核对基于 C 的 `317aa9990f4dab7499db6002f538f2d6929a07fa` 和 A 的 `5e68521ac3fb7b958b3538f706191bc7d68f5cdf`。仅修改 C 的车旁协议和专项测试。A 的早餐适配器、D 的结算逻辑和共享程序集不随本次修改分发。

## 给 A 的接入说明

1. 对比两边 `Assets/Neuralife/Wheelchair/Runtime/E50Station.cs`。A 的 `4316ccfd` 已引入 `IStationStep.ObserveStation(StationState state, float dt)`。C 本轮保留同一命名空间、类型和签名。整合时只保留一份声明和一次固定步调用，勿用旧 C 文件覆盖该接口。
2. A 的 `BreakfastStation` 负责在同一场景创建独立任务根并调用 `TryEnterTask`。C 确认当前试次、已停稳、无驾驶授权和输入有效后才生成新 epoch，锁车后将 `StationState` 值对象交给任务。普通杯任务沿用原路径。练习提示不创建任务、不抬高停车权限，也不调用 D 的评分。
3. 每个有效物理步先检查车旁锁、输入、任务根、组件状态和超时，再通知可选观察者。回调可能导致失焦、模块断联或当前任务被关闭，C 会在读取结果前再次核对活动实例、epoch 与许可。无效时丢弃同一帧中排队的完成结果。A 应继续在回调内将 C 的 table 相位映射成 D 的 docked 帧，维护 D 自己的时钟、序号和指针有效期。
4. C 与 A 的 `ChairCollisionGuard`、`DifferentialDrive`、`E50Selection` 另有差异。按改动点逐项比对，不应整目录替换。实际早餐接单、重开、双物品结算与统一入口测试仍由 A、D 负责。

## 给 D 的只读状态

观察入口为 `IStationReader.Current` 或已进入任务的 `IStationStep`。快照包括 vehicleId、session、epoch、phase、docked、driveLocked、fresh 和以米为单位的 seatToTable。任务内必须匹配当前 session 与 epoch，且 phase 为 table，docked、driveLocked、fresh 同时为真。座椅参考点到桌面的变换不包含抓持权、得分或驾驶授权。

停车合格、取物几何可达、确实完成三个事实分开记录。有效停车不担保可达。即便练习提示显示可以尝试，任务仍要独立检查遮挡、抓持、释放与放稳。结束后下一次进入会产生新 epoch。上一局的完成或中止结果不能影响新局。驾驶仍须回中并明确授权。

## C 的复验入口

PlayMode 筛选 `Neuralife.Wheelchair.Tests.IndoorTests.E50StationPermitPerFixedStep`，并保留原来的 `E50StationRoundTrip`。使用合成鼠标过门、转弯并停到桌边，经过实际车旁状态机。测试替身与正式早餐适配器的验证范围分开。

| 场景 | 断言 |
|---|---|
| restart | 画面刷新零次续期，固定步内先观察再消费结果。同一实例重开后换 epoch，旧结果和异会话结果均不能退出新任务 |
| disconnect | 任务根停用，下一步不得向 D 发送有效许可，也不得获取排队的完成结果 |
| disconnect_in_step | 观察回调将根停用，任务清理，禁止同一步补记完成 |
| focus_in_step | 回调触发失焦，同一步取消。回到窗口不会恢复驾驶 |
| missing_input | 输入无效导致停车丢失，先退出任务，再等待显式授权 |
| timeout | 第一个物理步即超时，观察者和排队的完成结果均不得执行 |

启用 `NEURALIFE_CHAIR_REPORT` 后可在 `StationPermit/<场景>.ndjson` 逐条核对 enter、locked、exit 或 cancel、session、epoch 及车体位姿。locked 是当前步的车体锁定记录，不能据此推算 D 已续期。续期次数、回调与结果读取顺序由测试断言核对。
