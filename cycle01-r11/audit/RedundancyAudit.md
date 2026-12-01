# R11 冗余审计

| 检查点 | R11 处理 |
| --- | --- |
| 26 关节样本构建 | 复用 TrackedJointSourceSeam。声明数组保留来源顺序，旧 pose 数组仍为 ID 索引的诊断视图。没有第二个 Builder。 |
| 从位置造 JointId | 从 HandTrackingFrame.TryGetLegacyJointTable 去掉隐式 i+1 构造。直接 API 仍为显式 typed payload 诊断入口，连接数据源时拒绝它覆盖流内结果。 |
| 滤波 | 只复用 GLM 04f1bd7 的 TrackingStabilityFilter 文件。R11 每手各一个实例，按已接受来源段重置。XRHandsPoseProvider 原来用于校准目标的插值只走未接注入源的支路，回放不再二次插值。 |
| 时间、断流和来源 | SystemHandStreamClock 与 SegmentController 守回放租约。每手高水位仅处理源时间身份，不再创建第二套时钟或租约。现存 HandTrackingValidity 在旧交互路径保留，R11 手势驱动没有再启动一个互动状态机。 |
| 20 通道 | 只用原 FillControls。替代直接调用重复的回放路径未引入；无 IK/FK 代码。 |
| 写入者 | 显式接线的 HandInputRouter 获得每手现有 HandRigDriver 的独占权。老的直接 SetControls、UpdateControls、ResetControls 在这两只手上都会拒绝。ControllerHandPair 旧模式继续维护自己的腕部和 grip。 |
| 抽象与资源 | 工程代码未新增管理器、ProviderRegistry、过滤算法或新资产。上线接线待独立验收。 |
| 测试算法 | 测试只制作原始合成样本，比较用生产 FillControls 与真实 Transform 读回。测试的 PlayMode 自动路径未手工轮询。 |
