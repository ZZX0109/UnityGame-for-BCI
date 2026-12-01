# R12 冗余审计

| 位置 | 检查和决定 |
| --- | --- |
| ControllerHandPair 与 HandInputRouter | 移除前者的 SetControls 调用。控制器腕部、标定和单侧镜像还在原组件。所有手指写入由路由器实施。镜像和追踪腕部共享经过标定的腕位入口。 |
| HandRigDriver | 保留未接管的独立手模直接控制能力。已接管实例拒绝 SetControls、UpdateControls、ResetControls、重复 CacheBones 和外部手套拇指校正。平滑共用原代码，只有路由器持有运行期控制授权。 |
| 追踪来源和时间 | 复用 TrackedJointSourceSeam、XRHandsPoseProvider、SegmentController、单调时间和既有稳定滤波。新增可选的每侧声明纪元，同时锁定每侧输入与纪元。 |
| 骨骼和控制 | 沿用一条 26→20 FillControls 路径、一套 Elena 绑定。Kimi 审计每侧 20 通道、69 根真实骨骼，所测非目标指局部串扰及对侧串扰均为 0°。 |
| Kimi 同指跟随 | 复核 HandRigDriver.NativeFlexControlForName。普通手指的 _tip 和 _03 取同一 DIP 通道，拇指 thumb_tip 和 _03 取同一 IP 通道。报告保留这些跟随记录，生产映射继续按现有设计。MCP 与 Spread 在同一骨骼上分别使用不同旋转轴，掌面也有已明确的骨骼资产耦合。 |
| 接触事件 | VirtualHandHost 仅承担输入授权、去重、撤权和再进入门槛。接触迟滞、去抖、事件序列和 Cancel 都由现有 FingerContactStateMachine 产生。公共 H18 帧保持兼容。 |
| 现有演示 | 独立的 Replay、Guidance 和 Task 手模仍走现有入口。标准 FirstPersonHands 的唯一写入由驱动所有权实施。 |

Kimi 发布只包含独立测试、可复算矩阵和证据。R12 生产代码在本地集成分支。
