# Neuralife 上肢运动学 A — R61 交付记录

## 本轮范围与基线

R61 将既有姿态平滑功能接入实时双侧骨骼写入链，并保留原 `FullBodyPoseController`、`BilateralUpperLimbController`、Host 和 Router。工作树从 R60 干净提交 `d1fe01d18cf5072c8e3dfc0247d360e70f7d6c5e` 创建；实现提交：`372daeae52683157a2aa099d54df7bf96f7b8b2c`。基线 SHA、源文件 GUID/哈希、受保护资产清单见 `baseline-manifest.json`；源码完整差异见 `source.diff`。

## 算法与调用链

启用 `blendPoseTransitions` 时，`FullBodyPoseController.ApplyPose()` 捕获左右臂当前骨骼旋转，求解目标姿态，并在不改变最终骨骼状态的临时姿态中测量目标中性几何，然后恢复起始旋转。下一帧，现有 `BilateralUpperLimbController.Update()` 继续经 `TryApplyUpperLimbJointAngles()` 驱动 FK；`FullBodyPoseController` 将锁骨、上臂、肘/前臂和腕骨旋转从捕获状态插值到当帧 FK 输出。默认使用 `autoUpdatePoseTransitions` 在 `LateUpdate()` 自动推进；实时驱动缺席时，原有 `BlendTowardCurrent()` 负责已求解腕肘目标的渐近平滑。重复应用同一目标姿态时会从当前中间姿态重启过渡，不回跳。

`poseTransitionDurationSeconds` 默认 0.25 秒并可配置；`blendPoseTransitions` 保持关闭默认值以维持旧场景行为，调用场景需明确启用。该时间是工程参数，不是临床阈值。

## 实际人体 Prefab 验证

PlayMode 用例实例化保存的 `FirstPersonFullBody.prefab` 与 Elena `FirstPersonHands.prefab`，并通过现有双侧驱动器提交合成软件关节输入。坐姿→站姿→坐姿往返及过渡中重复应用同一姿态均通过；双侧输入角度在切换后仍有效。运行数据见 `seated-standing-transition-runtime.json`：

- 站姿过渡第一帧腕部位移：左 `0.0121776 m`，右 `0.0121777 m`。
- 坐姿返回第一帧腕部位移：左 `0.0099828 m`，右 `0.0099829 m`。
- 目标腕部最终残差：四项均低于 `2.6e-7 m`。
- 上臂和前臂长度漂移：四项均低于 `6.0e-8 m`。

这些数据来自 Unity 软件仿真和人工合成关节输入，不代表真实传感器、真实人体或康复效果。一次早期测试夹具使用 `TransformPoint` 对米制坐标重复应用了导入缩放，产生 52 m 的无效目标误差；夹具已改为合同中的刚体米制坐标变换，最终 Unity 运行退出码为 0。

## 定向测试

Unity `2022.3.62f3c1`：

- EditMode `BodyPoseControllerTests`：10/10，`editmode-body-pose-tests.xml`。
- R61 双侧实时姿态过渡 PlayMode：1/1，`playmode-tests.xml`。
- R60 站姿启动回归：1/1，`R60-regression-tests.xml`。
- R59 输入帧回归：5/5，`R59-regression-tests.xml`。
- R58 双侧人体集成回归：1/1，`R58-regression-tests.xml`。

11 项受保护资产 SHA-256 与 GUID 保持不变；当前资产 GUID 清单 736 项，唯一性检查无重复。未修改场景、Prefab、Elena 资产、Host、Router 或原始脏集成工作区。

## 边界与结论

本轮实现的是**上肢**姿态切换连续性。人体根节点、躯干、下肢、坐姿/站姿全身重定位及 VR 场景尚未纳入这条过渡；第一人称手腕连接误差也未在本测试中特别量化。未生成独立截图或视频，本轮视觉证据为实际 Prefab 运行 XML 和左右侧 JSON 测量。未接入真实传感器或进行真人实验。

R61 可作为隔离候选提交代码审阅；**不能进入统一生产版本**。记录的 Blackboard 调度器状态为 `SAFE_STOP`；未启动正式周期、合并、推送或提交 `REVIEW_PENDING`。长期目标 A1–A6 仍在进行。
