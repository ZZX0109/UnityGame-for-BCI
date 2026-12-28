# 集成边界

工程保留原场景和各自的数据拥有者。导航负责选场景和运行方式。不同模块共享可证实的输入与权限接口，各实验仍有独立物理假设。

## 从输入到记录

- 桌面和跟踪。TrackedJointSample、TrackedJointLayout、HandJointRetargeter 接收关节与有效性信息。VirtualHandHost、HandInputRouter 和 HandRigDriver 分手授权。授权帧、时钟、会话和有效性是接触前提。VR 完整关节蒙皮路径有独立启用条件，避免二次写骨。26 个输入关节与每手 20 个屈伸、对掌和张合控制通道的含义不同。
- 上肢与下肢。上肢复用现有骨长、腕形、前臂扭转和双侧控制。LL01 的 LegChain、HumanSkin、HumanPosture 保留各自绑定，轮椅共享 Motion 资源。R6 三、四、六点重建是稀疏观测算法，不会把估计关节记作硬件测量。局部骨架、Unity 场景、URDF 和追踪空间保留明确的转换边界。
- 物体。ElenaSkinContactSampler 提供皮肤几何，接触状态和抓握转换通过 GraspConstraintCommandMapper 进入 PhysicalGraspExecutor。后者管理单一物权、刚体约束和释放。桌面双侧托盘每步复核左右支撑，在一次绑定内固定腕局部参考点，避免最近顶点跳动变成搬运命令。笔帽在原对准、插入深度与卡合条件满足后才建立卡扣，调整锚点和求解迭代数。生活任务、手动输入与预设输入保留各自来源。
- 头显。DailyInput → DailyInteraction → DailyWorld → 各任务判定。失追取消、开放手势正常释放和非抓取道具分开处理。桌面 ADL 与 VR 各有场景，不共用试次成绩。
- 研究。R6 D 的 NativeTransfer、RailContacts、RailTrial 是隔离的物理世界。R4 的工具求解、虚拟反馈和 RH5 自有受力模型均保留，互不作为对方的传感证据。Hub 聚合本地索引、合成信号和诊断样例，不取得控制权。
- 信号和设备。EEGHand、R3A、R3C、BCIMotorLab 分担时间对齐、数据质量、意图、共享控制及离线复核。RH5 Sample、Feedback、MotionFrame，手套运行时，轮椅控制和 AssessmentTrial、HoiRecorder 继续使用各自的数据结构。未为统一命名增加并行控制链。跨模块边界需保留手别、来源、辅助、有效性、时间和原次序。没有一个已经贯通所有设备的实时总线。

## 运行入口

ProjectDashboard 在 Editor 程序集。打开实验前通过 SessionState 保存有限的选择。UnifiedDesk 仅加入专用 Windows 构建的首场景，跨场景处理 F1、F5。UnifiedBuild.Windows 在独立副本临时生成启动场景、R6 与 R5 入口，结束恢复桌面 XR 列表并清理临时资源。显式 -nlScene 命令维持旧版入口。编译目标不同的 PICO 应用另行构建。
