# SHARED-MOTION-R11 — arm-only integration readiness audit

审计日期：2026-12-09（Asia/Shanghai）。范围遵从后续修正：**只开发上肢和手**。`bodySpace`/躯干只作固定参考锚点及几何代理，不开发躯干、腿或全身运动。

## 当前隔离原型

| 项目 | 工作树 HEAD | 保护基线关系 | 共享包 |
| --- | --- | --- | --- |
| Game03 | `3066e1d52f2a983b8c293f1adbae4f990add3b85` | Game03-Repair `50a69610f9e31c1f588e11db49360a1c883a38ef`、R75 `30000d3882f77efc10efe8992165a6f40cf9bfaf` 均为祖先 | `com.neuralife.upper-limb-core` `0.5.0`, embedded |
| Game04 | `1369549cc5722f6937110519369be06ede48e3c8` | 生产基线 `a0fb6473cadd44de2255b57c502783893540dea2`、R58 `08d0671a501b4901a88250905bb5eced9299e75b`、Forearm R1 `262e37b37f75a164c8ab4360aee48dd4b0deacaf` 均为祖先 | `com.neuralife.upper-limb-core` `0.5.0`, embedded |

两项目嵌入包包含相同文件集合，逐文件 SHA-256 相同，见 `PACKAGE-SHA256SUMS.txt`；两份 `packages-lock.json` 都将其标为 `source: embedded`。适配器没有互相替换；实际骨骼写入仍由各项目既有 `FullBodyPoseController` 负责。研发分支 `codex/upper-limb-game04-shared-core-r1-20261208`（`44da4744cfcfa815b1c7bd6f454285876bdfd18f`）和 `codex/upper-limb-runtime-r1-20261208`（`f153bdbe04e492d6b46560f406959fce6875550a`）当前不是两个原型 HEAD 的祖先；本审计不改写它们的历史。

本轮逐项复核了两个适配器和嵌入包的源码责任边界；`RUNTIME-OWNERSHIP.md` 记录精确哈希，确认输入水位、失追状态和动态规划都由同一共享运行时管理，而项目适配器继续调用各自原有骨骼写入端。

## 需求与证据状态

| 目标 | 当前证据 | 判断与边界 |
| --- | --- | --- |
| 肩、肘、前臂、腕部独立解剖通道；左右校准；肩肘腕协同 | Game03 / Game04 `evidence/ARM-ONLY-CHAIN-R4/README.md`；`evidence/SHARED-MOTION-R4/README.md` | 两项目上肢骨骼回读通过。锁骨可用；两个人体骨架都没有独立肩胛骨，因此没有伪造肩胛通道。 |
| FK/IK、活动范围、不可达拒绝、双侧原子提交 | `evidence/SHARED-MOTION-R5/README.md`（两项目） | 绑定 Prefab 的单侧/双侧读回与拒绝路径通过。 |
| 连续动态控制、速度/加速度界限 | `evidence/SHARED-MOTION-R6/README.md`（两项目） | 180 帧双侧关节及实际骨骼轨迹回读通过；冻结的 R57/R58/B6/B7 未重跑。 |
| 单侧失追、对侧继续、恢复连续性 | `evidence/SHARED-MOTION-R7/README.md`、`R8/README.md`（两项目） | 两侧失追方向均有独立状态、骨骼轨迹与残差证据。 |
| 输入来源区分与 XR Hands 边界 | `evidence/SHARED-MOTION-R4/README.md`、`R9/README.md` | Game03 使用合成 XR Hands 子系统验证回调；肩肘等求解量标为 `KinematicInference`。这是软件探针，不是实际 XR 设备验证。 |
| 双侧手控经 adapter 到真实指骨 | Game03 / Game04 HAND-CHAIN-ROUTE-R1 README 与 runtime-report.json；本轮 Game04 shared-policy route XML/log | 两项目定向 PlayMode 各通过 1/1；[Game04 arm-source boundary PlayMode](../../../Game04-shared-motion-runtime-r2-20261209/evidence/ARM-HAND-SOURCE-BOUNDARY-R1/README.md) 单独通过 1/1，同一 adapter 更新提交肩肘腕目标与开手/握拳输入，并回读真实上臂、肘、腕、指骨。trunkReferenceMode 为 FixedReference。Game03 的 R59 5/5 PlayMode 套件验证双侧输入源切换只取消被切换侧的 held hand controls，另一侧继续；输入仍经过现有 HandInputRouter/UpperLimbHandPoseProvider（[R59 交付与验证](../R59/delivery-report.md)）。Game04 继续使用 AuthorizedHandInputGrant；单独的 source-boundary PlayMode 验证手臂输入源切换后授权与手部写入仍活动（[1/1 结果](../../../Game04-shared-motion-runtime-r2-20261209/evidence/ARM-HAND-SOURCE-BOUNDARY-R1/README.md)）。两项目都保留各自指骨写入链。Game04 右侧近端通道受几何代理限幅，前臂旋前 −12°、腕屈伸 −7°、桡尺偏 −4°仍达到请求值；软件输入，不是患者/临床结果。 |
| 固定躯干参考下的双臂路径限制与恢复 | Game03 与 Game04 evidence/COLLISION-AXIS-PRESERVATION-R1/README.md | G3 shared-policy EditMode 5/5、双侧恢复 PlayMode 1/1；G4 shared-policy EditMode 1/1、双侧代理恢复 PlayMode 1/1、真实骨骼手臂/手部路由 PlayMode 1/1。默认 5 mm 穿透分类容差内的负间隙仍标为 Contact，代表胶囊代理有小幅重叠，不代表零重叠、Unity Collider、真实组织接触或临床安全。 |
| 裸露前臂/手部视觉，原唯一骨骼写入端 | 两项目 `evidence/ARM-ONLY-CHAIN-R4/README.md` | 只启用裸露上肢网格与手部；没有重建 Elena 资产、蒙皮或 BindPose；没有增加第二骨骼写入器。 |
| 共享版本与锁定依赖 | 两项目 `package.json`、`packages-lock.json`；本目录 `PACKAGE-SHA256SUMS.txt` | 两项目均为 0.5.0；lock 均解析为 file:com.neuralife.upper-limb-core、source=embedded、depth=0；manifest 未列显式依赖，package.json 无运行时依赖；逐文件校验见 verify-package-parity.ps1 与 PACKAGE-PARITY-CHECK.txt。 |
| 精确版本、回归、运行轨迹和残差 | 各阶段 `README.md`、`SHA256SUMS.txt`、`SOURCE-SHA256SUMS.txt`、Unity XML/JSON/NDJSON | 有逐阶段原型证据；当前 G3/G4 工作树都是 detached HEAD 且有未提交原型改动。 |

## 尚未关闭的最终门槛

1. 还没有把共享包作为一次正式的跨项目统一集成提交；因此没有运行那一次最终跨项目回归。
2. 真实 OpenXR/XR Hands 硬件、患者或临床结果没有纳入验证；现有设备输入路径测试使用合成子系统，所有姿态结果均为软件模拟。
3. 两个原型工作树仍有未提交变更。没有提交、合并、推送或发布；Game03-Repair 与 Game04 生产参考没有被覆盖。

用户要求的正式周期处于 **SAFE_STOP**，所以最终统一集成回归、合并和发布仍保持停止状态。此记录是当前原型能力与剩余门槛的审计，不宣称整项长期目标已经完成。

## 关键验证入口

- [Game03 arm-only chain audit](../ARM-ONLY-CHAIN-R4/README.md)
- [Game03 shared runtime R4](../SHARED-MOTION-R4/README.md)
- [Game03 shared runtime R6](../SHARED-MOTION-R6/README.md)
- [Game03 hand-chain route R1](../HAND-CHAIN-ROUTE-R1/README.md)
- [Game03 collision-axis preservation R1](../COLLISION-AXIS-PRESERVATION-R1/README.md)
- [Game04 arm-only chain audit](../../../Game04-shared-motion-runtime-r2-20261209/evidence/ARM-ONLY-CHAIN-R4/README.md)
- [Game04 shared runtime R9](../../../Game04-shared-motion-runtime-r2-20261209/evidence/SHARED-MOTION-R9/README.md)
- [Game04 collision recovery R10](../../../Game04-shared-motion-runtime-r2-20261209/evidence/SHARED-MOTION-R10/README.md)
- [Game04 hand-chain route R1](../../../Game04-shared-motion-runtime-r2-20261209/evidence/HAND-CHAIN-ROUTE-R1/README.md)
- [Game04 collision-axis preservation R1](../../../Game04-shared-motion-runtime-r2-20261209/evidence/COLLISION-AXIS-PRESERVATION-R1/README.md)
- [Identical embedded package files and SHA-256](PACKAGE-SHA256SUMS.txt)





