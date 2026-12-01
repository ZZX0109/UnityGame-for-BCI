# K13 接入指南

- Kimi 交付提交 `910ba99d96def92b6d5da760223e959782fe614d`，原始基线 `34457cc`。
- 本分支从 R12 `cbf1bd3` 继承标准 FirstPersonHands，并接入 K13 的两个模块。
- [协同解码 API](SynergyDecoderAPI.md) · [抓握与交接 API](GraspCoordinatorAPI.md) · [代码审计](../audit/RedundancyAudit.md)

## 正常宿主路径

在 Unity 主线程，已有上游模型产生有效低维样本时，调用 `VirtualHandHost.ConfigureIntent` 安装与模型配套的冻结基，再调用 `TrySubmitIntent`。标准预制体复用控制器腕位，手指预测优先于 Grip 预设，已授权光学追踪优先于预测。低维输出由 R12 的唯一写入者送到 Elena。配置默认关闭，样本最大保留 250 ms。局部预测只负责显示输入，接触仍由 R12 的设备授权门处理。

宿主用 `TryGetContactFrame` 获取当前可用帧后提交世界空间的接触观测。完成整批观测后，调用 `TryGetGraspOwner` 或 `DrainGraspTransitions` 消费当前批次。常规 Unity 循环会在 LateUpdate 提交批次。Source Epoch 更换或失追由宿主关闭对应手的抓握，不需要上游再发送一个跟踪判定。

## 边界

本分支附带一份明确标记为合成的 H15 基及离线参考输出。接入点已经过标准预制体验证。项目现有 EEG 演示读取预设的预测/标签记录，待实际 BCI 上游提供同基的低维向量后才能联调。碰撞观测仍由业务宿主提供，所有权事件可交给业务对象处理，当前阶段不添加 Rigidbody 吸附约束与握力模型。
