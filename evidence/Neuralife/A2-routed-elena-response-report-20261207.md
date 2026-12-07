# Neuralife A2：R20 路由控制响应补充验证

## 范围与状态

- 生产代码基线：`a0fb6473cadd44de2255b57c502783893540dea2`（`codex/virtual-hand-r20-demo-integration`）。
- 验证分支：`codex/neuralife-real-elena-response-20261207`，从上述生产基线创建；本报告不代表合并或生产验收。
- Unity：`2022.3.62f3c1`。
- 本结果补上 20 通道经 R20 单一路由后的实际骨骼读回证据。A2 总体验收仍未完成：本次只测 MANUAL 软件输入，不覆盖 26 关节光学输入、Synergy/IK 或人体追踪。

## 变更

- 新增 `ElenaRoutedControlResponseMatrixPlayModeTests.cs`：在 `NeuralifeDemoHub` 的实际左右 Elena 实例上调用 `NeuralifeDemoController.SubmitManual`，并等待 `VirtualHandHost → HandInputRouter → JointCommandComposer → HandRigDriver` 完成路由后读取 Transform。测试确认场景中只有一个 Host 和一个 Router，不直接写 Transform。
- `PhysicalGraspLab.unity` 带入已验证的场景层级修复：三个物理抓取对象实例移出禁用的 `ReusableContactTargets` 容器并放回场景根级，避免 Hub 加载实验场景时这些对象随调试容器一起失活。
- 没有改动 `NeuralifeDemoController`、`VirtualHandHost`、`HandInputRouter` 或 `HandRigDriver` 的公共实现。

## 验证结果

| 检查 | 结果 | 数据范围 |
|---|---:|---|
| K12 EditMode Elena 控制矩阵 | 6/6 通过 | 40 个手侧/通道记录，左右各 20；每手 69 根骨骼；直接调用测试 Harness，不作为生产路由证据 |
| R20 routed PlayMode 响应矩阵 | 1/1 通过 | 左右各 25 个 MANUAL 命令，共 50；每个命令读回该手 69 根骨骼，共 3,450 行 |
| R20 非有限输入负例 | 通过 | 左手 20 通道输入中 control 0 为 NaN；入口拒绝，拒绝原因为 `InvalidControls`，控制快照、路由修订号与 69 根骨骼姿态保持不变 |

R20 测试对 20 个通道逐个改变输入；资产 Open pose 中 5 个居中通道分别采样 0 和 1，其余通道采样一个相反端点。50 个控制样本的最大请求值到组合输出值误差为 **0.0017725**（归一化控制单位），在测试设置的 0.002 容差内。50 个样本的直接绑定局部旋转读数均大于 0.1°；每个样本的最大直接响应范围为 **9.964722°–94.66601°**。

非直接绑定骨骼的同指、其他手指局部旋转最大值均为 0°。另一只手的局部和世界旋转最大变化均为 0°；另一只手骨骼的最大世界位置变化读数为 `5.50115365e-05` Unity units。受控手骨骼的局部位置与缩放变化最大值均为 0。位置与长度单位是 Unity units，没有校准为米。

K12 EditMode 测试另有 8 项已通过的负控制，包括独立关节、指间安静、对掌端点距离、左右隔离、故意交换绑定的检测和 NaN/Infinity/越界/错误长度拒绝。该 Harness 直接驱动 Elena prefab，记录基线为 `34457cc26c26af2785824053ca2e6cb9390220d4`；这些结果与 R20 routed 数据分开保存和解释。

## 指标定义

| 指标 | 单位与参考坐标 | 分母/测量来源/层级 |
|---|---|---|
| 20 通道误差 | 无量纲，归一化 `[0,1]`；请求值对 routed snapshot 的 `ComposedControls20` | 50 条 R20 命令；Host 快照；输入到组合输出的通道级误差 |
| 关节旋转变化 | 度；局部四元数相对父节点，世界四元数相对 Unity 世界坐标 | 50 命令 × 69 骨骼；实际 Elena Transform 前后读数；骨骼级变化，不是人体关节角真值 |
| 旋转变化轴 | 局部父节点坐标或世界坐标，单位向量 | 与每条骨骼旋转变化同一读数；CSV 同时保留轴角 |
| 位置变化 | Unity units；局部相对父节点、世界相对场景原点 | 同一命令前后实际 Transform 读数；没有物理长度标定 |
| 缩放变化 | 无量纲局部缩放差 | 同一命令前后实际 Transform 读数 |
| 双侧串扰 | 度与 Unity units；未控制手的局部/世界旋转及世界位置变化 | 每条单手命令读取另一手完整 69 骨骼；仅旋转设有 0.10° 失败阈值，位置只记录观察值 |
| 路由时间字段 | 秒；输入快照时间戳 | 每条命令的 MANUAL 软件时间戳；未测输入到显示延迟、抖动或硬件时钟偏差 |

## 证据文件

- `A2-control-channel-independence-editmode-20261207.xml` 与 `A2-k12-editmode-20261207/`：K12 EditMode 结果和矩阵、覆盖、负控制、确定性、对掌、展开及镜像数据。
- `A2-routed-control-response-matrix-20261207.xml`：R20 定向 PlayMode 测试结果。
- `A2-routed-control-response-matrix-20261207.csv`、`A2-routed-control-response-summary-20261207.csv`：逐骨骼轨迹与逐样本汇总。
- `A2-routed-control-negative-20261207.csv`：MANUAL 非有限输入拒绝记录。
- `A2-elena-runtime-bone-inventory-20261207.csv`：左右各 69 根骨骼的路径、父子关系、局部位置/缩放、Open/Closed 轮廓旋转、轮廓轴和世界轴。
- `A2-routed-control-response-matrix-20261207.log`、`A2-control-channel-independence-editmode-20261207.log`：Unity 运行日志。
- `A2-SHA256-20261207.txt`：本目录证据文件以及新增测试源、场景文件的 SHA256。

## 限制

所有 R20 输入均为软件 MANUAL 输入，`real_human=false`、`optical=false`、`tracking_replay=false`。数据只证明当前 Elena 资产上的静态控制响应与路由快照，不是人体测量。此验证未测指尖目标残差、IK 成功率、Synergy 解码、控制延迟、抖动、失追恢复，也没有对真实追踪设备做比较；A2 及之后阶段仍需继续完成这些工作。
