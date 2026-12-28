# 功能入口与版本

入口以 Neuralife → 00. Project Dashboard 为起点。来源列表示迁移依据。VR16 为本地已检出的独立快照，Studio Motion 和 ADL 专项修复还含本机未提交的差异，最终源码以整合分支为准。旧场景保留，未替代动作或删除历史分支。

|功能|来源|来源 SHA|实现路径|场景|入口|依赖|处理 / 验收边界|
|---|---|---|---|---|---|---|---|
|双手指控、限位、自接触、手臂 IK 与标定|r3/b-desktop-1710|6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5|Assets/VirtualHand/Scripts/Runtime|Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity|双臂与手指|Host / Router / Elena|基线保留，Edit + Play 详见矩阵|
|球、块、柱、共同搬运与交接|r3/b-desktop-1710|6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5|Assets/VirtualHand/Experiments/PhysicalGrasp|Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity|桌面抓握 → 自由抓握 / 双向交接|ContactGrasp + Executor|保留唯一物权和皮肤采样，见失败表|
|桌面五项生活任务|r3/b-desktop-1710|6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5|Assets/VirtualHand/Experiments/PhysicalGrasp/AdlGuidedMotion.cs|Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity|桌面任务 11–15|BilateralTaskSuite|合入本机 ADL-Repair 与 ADL-Lid 的动作修正，仿真另计|
|五项功能评估与 HOI 轨迹|r3/b-desktop-1710|6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5|Assets/VirtualHand/Experiments/PhysicalGrasp/FunctionalAssessment.cs|Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity|桌面任务 → 评估|HandTaskShelf|桌面原有脚本及 Play 用例|
|掌内平移、旋转、换指|r3/b-desktop-1710|6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5|Assets/VirtualHand/Experiments/InHandManipulation|Assets/VirtualHand/Experiments/InHandManipulation/InHandManipulationLab.unity|掌内操作|几何与物权|回放另列；手动翻骰和调笔在桌面抓握|
|键盘、九宫格、钢琴|r3/b-desktop-1710|6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5|Assets/VirtualHand/Experiments/DexterousInputLab|Assets/VirtualHand/Experiments/DexterousInputLab/Scenes/DexterousInputLab.unity|键盘与钢琴|指尖接触状态机|桌面测试，不代表真人输入|
|LL01 关节、步态、骨盆与坐站|feature/unified-human-ll01-20261224|f4c68351d2f2f33ead0650d0aa91c57c7f0977d4|Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody|Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody/NeuralifeLowerLimbLab.unity|双腿与足部|Studio Motion|本机 Atlas / Iris 增量，需人工观察|
|轮椅、坐姿、摇杆|feature/chair-industrial-20261224|1acf07b1ea805c12077c536a51dc4e0dc6307c40|Assets/Neuralife/Wheelchair|Assets/Neuralife/Wheelchair/WheelchairIndoor.unity|虚拟轮椅 / Orbit|共享 Motion 和 PICO XR|隔离迁移；仅虚拟底盘|
|26 关节与裸手重定向|VR16|3c4222fff14b2c23c701e01ecdc0292e5ee4d712|Assets/VirtualHand/Experiments/BareHandFreedom|Assets/VirtualHand/Experiments/BareHandFreedom/BareHandFreedomLab.unity|VR 场景|XR Hands / OpenXR|本机独立提交，合成帧测试，真机待测|
|双臂腕带、失追恢复|VR16|3c4222fff14b2c23c701e01ecdc0292e5ee4d712|Assets/VirtualHand/Experiments/BareHandFreedom|Assets/VirtualHand/Experiments/BareHandFreedom/BareHandDualArmsLab.unity|VR 场景|XR Hands / OpenXR|本机独立提交，合成帧测试，真机待测|
|五项 VR 物理生活任务|VR16|3c4222fff14b2c23c701e01ecdc0292e5ee4d712|Assets/VirtualHand/Experiments/BareHandFreedom|Assets/VirtualHand/Experiments/BareHandFreedom/DailyTaskLab.unity|VR 场景|XR Hands / OpenXR|本机独立提交，合成帧测试，真机待测|
|双腕连续蒙皮|r3/b-wrist-1710|4b69a062b0a34c90993c6962a20e9cfa52281031|Assets/VirtualHand/Scripts/Runtime/UpperLimbCore|Assets/VirtualHand/Experiments/BareHandFreedom/BareHandDualArmsLab.unity|双臂|前臂资产|按功能适配，未整树采用|
|眼动、校正与比较实验|r3/b-eye-1710|d5572b040a53f6d5877c1ba3de3bef95ad294543|Assets/NeuralifeEyeTracking|Assets/NeuralifeEyeTracking/NeuralifeEyeTrackingLab.unity|眼动实验|VR 输入另需 PICO|桌面不得当作有效眼动|
|ZRH300 手套|r3/b-glove-1710|d75ab368856101cc1589ee74f6ab4e556090281a|Assets/VirtualHand/Experiments/RehabGlove|Assets/VirtualHand/Experiments/RehabGlove/NeuralifeGloveLab.unity|ZRH300 手套|Elena + AirWeave|模拟或离线|
|手功能评估|r3/b-glove-1710|d75ab368856101cc1589ee74f6ab4e556090281a|Assets/VirtualHand/Experiments/RehabGlove|Assets/VirtualHand/Experiments/RehabGlove/NeuralifeHandAssessmentLab.unity|手功能评估|Elena + AirWeave|模拟或离线|
|训练|r3/b-glove-1710|d75ab368856101cc1589ee74f6ab4e556090281a|Assets/VirtualHand/Experiments/RehabGlove|Assets/VirtualHand/Experiments/RehabGlove/NeuralifeRehabTrainingLab.unity|训练|Elena + AirWeave|模拟或离线|
|VR 手套|r3/b-glove-vr-1710|b2babbf684f37a65060b79984e223c1c28750783|Assets/VirtualHand/Experiments/RehabGloveVR|Assets/VirtualHand/Experiments/RehabGloveVR/NeuralifeGloveVRLab.unity|VR 场景|RehabGlove + BareHandFreedom|合成样例，真机待测|
|RH5DG2-E4R-T1|r4/bci-motor-control-lab|83b782c9f05efe8e2665987a83c9a1a5af840d08|Assets/VirtualHand/Experiments/InspireG2|Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity|RH5DG2-E4R-T1|Neuralife.Sdk 1.0.0 + G2Model|模拟，原厂几何不分发|
|三手同步与历史意图|r4/bci-motor-control-lab|83b782c9f05efe8e2665987a83c9a1a5af840d08|Assets/VirtualHand/Experiments/InspireG2|Assets/VirtualHand/Experiments/InspireG2/HandSyncLab.unity|三手同步与历史意图|Neuralife.Sdk 1.0.0 + G2Model|模拟，原厂几何不分发|
|通用交互、工具、触觉模拟|r4/interaction-tool-haptics|c07e3c45806327134ed4778e506af2adf8036dbb|Assets/VirtualHand/Experiments/R4Interaction|Assets/VirtualHand/Experiments/R4Interaction/InteractionLab.unity（由菜单生成）|研究与康复 → R4|PhysicalGrasp + 表面顶点|R4 离线与 Unity 分开记录|
|信号模拟、公开数据与历史回放|r3/b-eeg-1710|aa6f04bca390c73a216f90c03943eb7e79279dc2|Tools/EEGHand|独立工具|python -m pytest Tools/EEGHand|Python + 各模块 requirements|仅离线，详见 TEST_MATRIX|
|多模态意图与运动质量|r3/a-analysis-20261221-1709|05d6921166c53fca5fcf91334c4e680063f6dd00|Tools/R3A|独立工具|python -m pytest Tests/R3A|Python + 各模块 requirements|仅离线，详见 TEST_MATRIX|
|脑电优化与审核|r3/c-eeg-optimization-20261222|9c9fd1dfb487fb735aab58391d3e8743be46f624|Tools/R3C|独立工具|python -m pytest Tests/R3C|Python + 各模块 requirements|仅离线，详见 TEST_MATRIX|
|解码、断流、共享控制|r4/bci-motor-control-lab|83b782c9f05efe8e2665987a83c9a1a5af840d08|Tools/BCIMotorLab|独立工具|python -m pytest Tools/BCIMotorLab|Python + 各模块 requirements|仅离线，详见 TEST_MATRIX|
|坐姿踩踏与步态|r5/rehab12|3fae62b12af3772727d4177a7f3d315ff0f29958|Assets/VirtualHand/Experiments/R5Rehab12/Core|RehabView 临时场景|Neuralife/R5/M01|Neuralife.Rehab|基线保留，云端检查和启动检查分列|
|镜像与双侧协同|r5/rehab12|3fae62b12af3772727d4177a7f3d315ff0f29958|Assets/VirtualHand/Experiments/R5Rehab12/Core|RehabView 临时场景|Neuralife/R5/M02|Neuralife.Rehab|基线保留，云端检查和启动检查分列|
|躯干与伸手轨迹|r5/rehab12|3fae62b12af3772727d4177a7f3d315ff0f29958|Assets/VirtualHand/Experiments/R5Rehab12/Core|RehabView 临时场景|Neuralife/R5/M03|Neuralife.Rehab|基线保留，云端检查和启动检查分列|
|左右空间搜索|r5/rehab12|3fae62b12af3772727d4177a7f3d315ff0f29958|Assets/VirtualHand/Experiments/R5Rehab12/Core|RehabView 临时场景|Neuralife/R5/M04|Neuralife.Rehab|基线保留，云端检查和启动检查分列|
|隐藏手与位置再现|r5/rehab12|3fae62b12af3772727d4177a7f3d315ff0f29958|Assets/VirtualHand/Experiments/R5Rehab12/Core|RehabView 临时场景|Neuralife/R5/M05|Neuralife.Rehab|基线保留，云端检查和启动检查分列|
|虚拟轮椅路线记忆|r5/rehab12|3fae62b12af3772727d4177a7f3d315ff0f29958|Assets/VirtualHand/Experiments/R5Rehab12/Core|RehabView 临时场景|Neuralife/R5/M06|Neuralife.Rehab|基线保留，云端检查和启动检查分列|
|辅助交流板|r5/rehab12|3fae62b12af3772727d4177a7f3d315ff0f29958|Assets/VirtualHand/Experiments/R5Rehab12/Core|RehabView 临时场景|Neuralife/R5/M07|Neuralife.Rehab|基线保留，云端检查和启动检查分列|
|双杯选择与共享控制|r5/rehab12|3fae62b12af3772727d4177a7f3d315ff0f29958|Assets/VirtualHand/Experiments/R5Rehab12/Core|RehabView 临时场景|Neuralife/R5/M08|Neuralife.Rehab|基线保留，云端检查和启动检查分列|
|模拟卧室控制|r5/rehab12|3fae62b12af3772727d4177a7f3d315ff0f29958|Assets/VirtualHand/Experiments/R5Rehab12/Core|RehabView 临时场景|Neuralife/R5/M09|Neuralife.Rehab|基线保留，云端检查和启动检查分列|
|面部动作反馈|r5/rehab12|3fae62b12af3772727d4177a7f3d315ff0f29958|Assets/VirtualHand/Experiments/R5Rehab12/Core|RehabView 临时场景|Neuralife/R5/M10|Neuralife.Rehab|基线保留，云端检查和启动检查分列|
|虚拟末端迁移|r5/rehab12|3fae62b12af3772727d4177a7f3d315ff0f29958|Assets/VirtualHand/Experiments/R5Rehab12/Core|RehabView 临时场景|Neuralife/R5/M11|Neuralife.Rehab|基线保留，云端检查和启动检查分列|
|观察与运动想象|r5/rehab12|3fae62b12af3772727d4177a7f3d315ff0f29958|Assets/VirtualHand/Experiments/R5Rehab12/Core|RehabView 临时场景|Neuralife/R5/M12|Neuralife.Rehab|基线保留，云端检查和启动检查分列|
|A EMG|r6/six-modules|b7ca171d8aab6c891db053ed36ee9f601c17c6dd|Assets/VirtualHand/Experiments/R6|R6Lab 临时场景|Neuralife/R6/A EMG|Neuralife.R6 + Rehab|基线保留，D 原生实测，其余见矩阵|
|B Door|r6/six-modules|b7ca171d8aab6c891db053ed36ee9f601c17c6dd|Assets/VirtualHand/Experiments/R6|R6Lab 临时场景|Neuralife/R6/B Door|Neuralife.R6 + Rehab|基线保留，D 原生实测，其余见矩阵|
|C Sponge|r6/six-modules|b7ca171d8aab6c891db053ed36ee9f601c17c6dd|Assets/VirtualHand/Experiments/R6|R6Lab 临时场景|Neuralife/R6/C Sponge|Neuralife.R6 + Rehab|基线保留，D 原生实测，其余见矩阵|
|D Key|r6/six-modules|b7ca171d8aab6c891db053ed36ee9f601c17c6dd|Assets/VirtualHand/Experiments/R6|R6Lab 临时场景|Neuralife/R6/D Key|Neuralife.R6 + Rehab|基线保留，D 原生实测，其余见矩阵|
|E Reach|r6/six-modules|b7ca171d8aab6c891db053ed36ee9f601c17c6dd|Assets/VirtualHand/Experiments/R6|R6Lab 临时场景|Neuralife/R6/E Reach|Neuralife.R6 + Rehab|基线保留，D 原生实测，其余见矩阵|
|F Exo|r6/six-modules|b7ca171d8aab6c891db053ed36ee9f601c17c6dd|Assets/VirtualHand/Experiments/R6|R6Lab 临时场景|Neuralife/R6/F Exo|Neuralife.R6 + Rehab|基线保留，D 原生实测，其余见矩阵|
|X01–X05 / Unlock|r6/six-modules|b7ca171d8aab6c891db053ed36ee9f601c17c6dd|Assets/VirtualHand/Experiments/R6|R6Lab 临时场景|Neuralife/R6/Open Lab|Neuralife.R6 + Rehab|基线保留，D 原生实测，其余见矩阵|
|离线诊断、SPARC、冲突锁止|candidate/research-hub-20261228|1c6d6e828121148cfbb4f08794468e5892a1ba6f|Tools/R6/ResearchHub|离线 HTML|Neuralife/Research Hub|Python + Node|三提交移植，62 通过|
