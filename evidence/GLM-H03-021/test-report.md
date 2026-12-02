# GLM-H03-021 — Windows CPU MediaPipe 手部地标适配器（21→26 显式推断与标定边界）

## 交付

`Assets/VirtualHand/Scripts/Runtime/Tracking/MediaPipeJointSource.cs`：

1. **21→26 映射**（`MapLandmarks`，纯静态）：
   - **测量集（20，DEVICE_ESTIMATE）**：MediaPipe landmark 0→Wrist(1)、
     2-4→拇指 3/4/5、5-8→食指 8-11、9-12→中指 12-15、13-16→无名指
     16-19、17-20→小指 20-23；
   - **推断集（声明，KINEMATIC_INFERENCE）**：Palm(2) 由 Wrist + 中指
     MCP 刚性补全（Lerp 0.35）；landmark 1（拇指 CMC）仅作推断锚点，
     **不冒充**关节测量（`LandmarkProvenanceMap` 显式标注）；
   - MediaPipe 世界地标是米制但**相机坐标系**——非房间尺度 VR 真值；
     显式 `cameraToTracking` 刚性变换 + 正的有限 `scale` 由调用方声明，
     本类从不自造。
2. **标定**（`Calibrate`，纯静态）：在映射结果上应用声明刚体变换
   （位置偏移 + 旋转），无效槽位原样保留。
3. **接缝**：实现已验收的 `ITrackedJointSource`（H03-011）——
   `TryGetJoints`/`Timestamp`/`IsRunning`/`TrackingOriginId`/
   `InputSource`；landmark 由调用方 delegate 供给（软件回放与真实 CPU
   推理同路径），**零包安装**、零硬件声明。
4. **许可证边界**：不捆绑 MediaPipe 模型/包；Apache/MIT 注意事项与
   模型条款由实际集成方另行携带（本层只定义消费接口）。

## 测试（10/10 EditMode exit 0）

| 测试 | 覆盖 |
| --- | --- |
| MapLandmarks_Produces26Slots_WithMeasuredJointsValid | 26 槽、腕/食指 MCP/拇指 tip 测量有效 |
| Palm_IsKinematicInference_FromWristAndMiddleMcp | Palm 刚性补全公式逐分量 |
| ProvenanceMap_NeverClaimsInferenceAsDevice | 推断/测量边界不被混淆 |
| Scale_AppliesExplicitMetres | 显式米制缩放 |
| WrongLandmarkCount_IsRejected | 20/1 元组拒绝 |
| NonPositiveScale_IsRejected | 0/NaN scale 拒绝 |
| Calibrate_AppliesDeclaredRigidTransform | 标定刚性变换逐点验证 |
| Source_ServesMappedSamples_ThroughTheSeam | 接缝全字段 |
| Source_UntrackedHand_ReturnsFalse_WithoutThrowing | 未跟手 false |
| Stop_EndsTheStream | 停流语义 |

复现：`-testFilter Neuralife.VirtualHand.Tests.MediaPipeJointSourceTests`

- 退出码 0；10/10 passed / 0 failed
- targeted.xml SHA-256：`a785f103922ec36a9eeb4299ef93633f443feddd19738ea9e58258ec1296de2e`
- 日志已脱敏（residual Ait: 0）

## 边界

- 无 MediaPipe 包安装/Unity 升级/依赖引入；landmark 经 delegate 注入
- 全部软件合成/回放；无设备、患者或临床性能声明
- 仅任务自有文件；共享源零编辑；worktree 从 glm-h03-source-seam
  （H03-011 已验收接缝头）新建独立分支 agent/glm-h03-mediapipe
