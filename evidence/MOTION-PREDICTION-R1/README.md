# MOTION-PREDICTION-R1 — 上肢预测制动验证

验证日期：2026-12-09。范围仅为双侧上肢关节运动规划；`bodySpace` 是固定参考，不包含躯干或全身运动。

## 验证内容

共享 `UpperLimbMotionPlanner` 用有限加速度约束下的离散停止距离计算期望制动速度，并在到达关节目标前减速。本轮为该现有逻辑补充说明与定向验证，没有改变运行时数值行为，也没有增加骨骼写入端。

新增用例从 0 rad 向 1 rad 目标运动，速度上限 1 rad/s、加速度上限 4 rad/s²、步长 0.01 s。它逐步检查速度和加速度界限、单调运动、目标前制动、停止距离关系、无越界和最终静止。

## 定向结果

Unity 2022.3.62f3c1。Game03 与 Game04 都对同一共享规划算法分别运行该定向 EditMode 用例；历史冻结套件未重跑。

| 项目 | 结果 | 证据 |
| --- | ---: | --- |
| Game03 | 1/1 passed | `game03-motion-prediction-editmode-r2.xml` / `.log` |
| Game04 | 1/1 passed | `game04-motion-prediction-editmode-r2.xml` / `.log` |

两条运行轨迹均记录：128 步收敛；开始减速时距目标 0.130001 rad、速度 1.000000 rad/s；对应连续停止距离 0.125000 rad；最终位置 1.000000 rad、速度 0 rad/s。测试断言整个轨迹未越过目标。

这是数学规划器的确定性软件测试，不是 XR 设备、患者或临床验证，也不提供实际骨骼残差。本轮没有改动 Game03/Game04 Adapter、Prefab、Elena 资产、蒙皮或 BindPose。实际骨骼回读证据见各项目已有 `evidence/SHARED-MOTION-R4` 与 `evidence/SHARED-MOTION-R6`。

此处的“预测”指规划器根据停止距离提前减速；本测试不代表对 XR 采样做未来姿态外推。

## 版本与保护状态

- Game03 HEAD：`3066e1d52f2a983b8c293f1adbae4f990add3b85`；Game03-Repair 基线 `50a69610f9e31c1f588e11db49360a1c883a38ef` 仍为祖先。
- Game04 HEAD：`1369549cc5722f6937110519369be06ede48e3c8`；Game04 生产基线 `a0fb6473cadd44de2255b57c502783893540dea2` 仍为祖先。
- 两项目共享包仍为 `com.neuralife.upper-limb-core` 0.4.0；修改过的配对源码 SHA-256 见 `SOURCE-SHA256SUMS.txt`。
- SAFE_STOP 继续有效：没有提交、合并、推送或发布。