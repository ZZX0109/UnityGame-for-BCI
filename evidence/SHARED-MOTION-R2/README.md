# Neuralife 上肢共享动态运行时 R2

## 范围

本轮只覆盖肩部至手部的上肢控制。躯干和身体坐标系只作为固定校准/碰撞参考，不新增躯干或下肢运动控制，也不开发全身动画。碰撞结果代表几何代理检测，不表示真实人体组织接触。

## 改动

- 左右臂关节速度、加速度状态移入共享 UpperLimbRuntime。
- 双侧动态步进统一调用既有 UpperLimbMotionPlanner，两侧结果通过有限值检查后一起提交。
- 暂停、单侧重置、双侧取消和碰撞制动统一更新共享动态状态。
- Game03 与 Game04 各自保留自己的场景绑定、关节映射、碰撞代理和 FullBodyPoseController 骨骼写入端；没有增加第二套骨骼写入器。
- Game04 验证原型内嵌与 Game03 完全相同的共享包文件，以本地源码验证同一实现。

## 固定基线

- Game03 固定人体参考：50a69610f9e31c1f588e11db49360a1c883a38ef
- Game03 原型基线：3066e1d52f2a983b8c293f1adbae4f990add3b85
- Game04 固定生产参考：a0fb6473cadd44de2255b57c502783893540dea2
- Game04 原型基线：1369549cc5722f6937110519369be06ede48e3c8
- 本轮修改前共享包来源：49143f0b8c3b893e768ac0fb9d17e22c34b61ce3
- Unity：2022.3.62f3c1

本轮原型没有创建提交，记录的 Git SHA 是各自修改前的 HEAD。Game03-Repair、Game04 生产参考、分支合并及远端发布均未触碰。

开始改动前复核的研发分支 HEAD：

- codex/upper-limb-forearm-r1：262e37b37f75a164c8ab4360aee48dd4b0deacaf
- codex/upper-limb-game04-r58-anatomical-jcs-20261207：08d0671a501b4901a88250905bb5eced9299e75b
- codex/upper-limb-game04-shared-core-r1-20261208：44da4744cfcfa815b1c7bd6f454285876bdfd18f
- codex/upper-limb-game03-r75-posture-matrix：30000d3882f77efc10efe8992165a6f40cf9bfaf
- codex/upper-limb-runtime-r1-20261208：f153bdbe04e492d6b46560f406959fce6875550a

Game03 修复基线是其原型基线的祖先；Game04 生产基线是其原型基线的祖先。Game03 与 Game04 原型历史没有共同 merge-base，因此本轮没有把两个项目历史合并。

## 定向验证

| 项目 | 测试 | 结果 |
| --- | --- | --- |
| Game03 | UpperLimbRuntimeBilateralMotionTests EditMode | 2/2 通过 |
| Game03 | ArmOnlyPrefab_OpticalInputRemainsMeasuredWhileArmPoseIsInferred PlayMode | 1/1 通过 |
| Game04 | UpperLimbRuntimeBilateralMotionTests EditMode | 2/2 通过 |
| Game04 | ArmOnlyRuntime_HoldsPoseOnLossAndResumesRealBoneReadback PlayMode | 1/1 通过 |

没有复跑冻结的 R57、R58、B6、B7 测试。

## 实际骨骼回读

以下是 Unity 软件模拟夹具的运行数据，不代表真实设备、患者或临床结果。

- Game03：36 帧；腕目标残差 0.0055970065 m；肘部位移 0.0050132331 m；对侧腕漂移 1.1921e-7 m；身体锚点位移/旋转漂移均为 0；骨骼写入器数 1；共享上肢运行时数 1。输入来源标记为 SensorMeasured（测试模拟输入），求解输出标记为 KinematicInference。
- Game04：新鲜输入腕部移动 0.07028975 m；失追保持漂移 0 m；恢复移动 0.02161682 m；最大骨段长度残差 1.19e-7 m；FK 腕残差 8e-8 m；对侧手臂及身体锚点漂移均为 0；记录了 4 个轨迹阶段。

## 证据文件

- game03-shared-motion-editmode.xml / .log
- game03-arm-runtime-playmode.xml / .log
- game03-arm-runtime-trace.json（36 帧逐帧轨迹）
- Game04 对应原型的 evidence/SHARED-MOTION-R2/ 下保存 EditMode、PlayMode 结果和四阶段轨迹。
- SHA256SUMS.txt 与 PACKAGE-SHA256SUMS.txt 用于校验源码和测试证据。
