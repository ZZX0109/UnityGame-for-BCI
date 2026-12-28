# 开工时的复用边界与接通清单

本表记录改动前状态，当前结果见 [交接页](CURRENT.md)。

缩写 E 指 Assets/VirtualHand/Experiments。原分支及场景逐项沿用 [入口表](../FEATURE_INVENTORY.md) 和 [设备表](../DEVICE_SUPPORT.md)。同级证据目录的各 SHA.txt 列出逐路径 blob 结果。

|功能|判定与已有实现|缺口或检查|
|---|---|---|
|入口|需接通 E/R6/Editor/ProjectDashboard.cs、Shared/UnifiedDesk.cs、Tools/R6/ResearchHub|分支、导出、对照与真实点击分开|
|人体|已复用 Scripts/Runtime/Tracking/HandJointRetargeter.cs、HandRigDriver、HandInputRouter|有效 ID 1..26，0 为哨位，旧布局先换腕掌，20 通道取 HandSyncTrial.Channels|
|接触|需修复 E/PhysicalGrasp/ManualGraspDesk、ElenaSkinContactSampler、GraspConstraintCommandMapper、PhysicalGraspExecutor|保留真实绑定与物体代次，见 REGRESSION.csv。FunctionalAssessment 和 HoiRecorder 保留原记录|
|回放|已复用 E/InspireG2/Runtime/MotorProtocol.cs、MotorReport.cs 与 Tools/BCIMotorLab/protocol.py|motor/1 只读，250 ms 边界。R4 快照与评分不能反写输入|
|助力|已复用 Tools/R6/coupled.py、exo.py、links.py。E/R5Rehab12/Core 的 M02、03、05、08、11、12，E/R6 的 A、D、E、F、X04、X05 和 Unlock 独立保留|缺失可重建穿戴参数和两路同源实验。6cee4d00 支撑负载另算，不套用到上肢|
|机器人|需接通 E/InspireG2/Runtime/HandSyncTrial.cs、Retarget、Bench、FK，64d84f03 的 ArmDrive 和 DexArm 统一版确实缺失|M11 仅单协同，M08 平面、R5.2 六轴、DEX 七轴分开；G2 代理网格，详细模型留在授权位置|
|设备修订|独立保留 04cc2351 手套导出隔离、e2d604c1 PICO 立体 UI，分别对照 E/RehabGlove 和 E/InspireG2|不移植既有发布链及场景覆盖。禁止构造实体端口|
|信号|独立保留 Tools/EEGHand、EyeTracking、R3A、R3C、SDK04 和 R6 A|缺测不补零，眼动不授权。授权文件留在原处|
|反馈|需接通 E/R4Interaction 和 Tools/R4Interaction/report.py|逐物体、丢步断段。笔帽仅校验 dd37fb1d 的固定点和迭代设置，其余仍查 6ffc1f05|
