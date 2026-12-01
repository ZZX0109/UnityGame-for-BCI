# R11 双手回放到 Elena 实际骨架

基线为 Unity 已审查提交 d2f74a9，其父提交是 2e317d7。本分支使用仓库已有 ElenaHand_L、ElenaHand_R 及 ElenaNativeRigProfile。输入由 ITrackedJointSource 提供，来源标签为 replay。

左右手都走同一套生产组件。XRHandsPoseProvider 每帧分别读取双手，按声明 ID 和来源段过滤，JointLayoutBridge 提交旧槽，HandJointRetargeter.FillControls 返回 20 通道。配置为回放模式的 HandInputRouter 是两只实例手的唯一写入者。输入停止后保留实际骨骼姿态，控制授权随明确失效或 0.25 秒回放租约超时撤销。

[调用图](audit/ProductionCallGraph.md) · [冗余审计](audit/RedundancyAudit.md) · [未完成项和下轮三项](audit/RemainingBlockers.md) · [测试入口](tests/README.md)

## 验证

| 运行 | 结果 |
| --- | --- |
| Unity 2022.3.62f3c1 EditMode 完整套件 | 371/371，退出 0 |
| R11BilateralRuntimeTests 的 Unity PlayMode | 1/1，退出 0。通过正常 Update 自动轮询及写入，无手工调用轮询 |
| Elena 局部旋转读回 | 左食指 MCP 19.838°、PIP 37.644°，同侧中指和拇指、对侧食指变化 0°。多指阶段右中指 MCP 17.242°、右拇指 MCP 24.582° |

[双手输入及滤波](evidence/BilateralReplayTrace.ndjson) · [20 路写入](evidence/ProductionControls.ndjson) · [驱动前](evidence/ActualRigBefore.ndjson) · [驱动后](evidence/ActualRigAfter.ndjson) · [骨骼对比](evidence/RigDriveComparison.json) · [运行收据](evidence/TestSummary.json)

两次迭代的全量测试最先分别暴露负对照腕部支架缺少必要引用、Bridge 的“本次提交有效”诊断未随拒绝清除。修正后完整 EditMode 和自动 PlayMode 通过。设备、临床和实际游戏交互保留独立验证。
