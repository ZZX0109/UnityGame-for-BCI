# 功能版本索引

每个分支单独使用。Unity 入口均为对应分支中含 Assets、Packages 和 ProjectSettings 的仓库根目录，Unity 2022.3.62f3c1。SDK 使用独立包。所有分支真人和真机验收均待现场，本次未连接设备。下列 SHA 固定到功能源码，后续测试和文档提交以 Git 分支头为准。

## 虚拟手、双臂、抓握、双向交接、掌内操作、五项日常任务、功能评估、腕部导出与只读查看器

[r3/b-desktop-1710](https://github.com/ZZX0109/UnityGame-for-BCI/tree/r3/b-desktop-1710) · 代码 `c78156e6452395f80de7dc8df6abe2ca072798c6`

- [Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/c78156e6452395f80de7dc8df6abe2ca072798c6/Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity)
- [Assets/VirtualHand/Experiments/InHandManipulation/InHandManipulationLab.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/c78156e6452395f80de7dc8df6abe2ca072798c6/Assets/VirtualHand/Experiments/InHandManipulation/InHandManipulationLab.unity)
- [Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/c78156e6452395f80de7dc8df6abe2ca072798c6/Assets/VirtualHand/Experiments/UpperLimbCore/NeuralifeUpperLimbLab.unity)
- 构建使用 CurrentDesktopBuild.Build，Win64
- Win64 本机试用。14 预设观测完成，原 8 项专项与 6 入口启动通过，自动模拟 10/30 无辅助、6/6 练习
- 依赖 同提交 Host、Elena。查看器另需 A d46ec63d
- 限制包括部分回放穿入，圆柱小直径空抓，见缺陷表
- 回退到 `bcf62c27f95df36341c96202f1d3ef6430769194`

## Elena、RH5DG2-E4R-T1、ZRH300 示意、38 mm 圆柱、EEG 历史动作

[r3/b-hands-1710](https://github.com/ZZX0109/UnityGame-for-BCI/tree/r3/b-hands-1710) · 代码 `715605452859f6e0b42edceff029552aadd85297`

- [Assets/VirtualHand/Experiments/InspireG2/HandSyncLab.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/715605452859f6e0b42edceff029552aadd85297/Assets/VirtualHand/Experiments/InspireG2/HandSyncLab.unity)
- [Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/715605452859f6e0b42edceff029552aadd85297/Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity)
- 构建使用 Neuralife.G2.Editor.HandSyncBuild.Windows
- Win64 本机试用。handsFinal 7/7，回放打包 3/3
- 依赖 SDK 1.0.0、两轮已验历史回放、本机授权 G2 资源
- 限制包括无预摆位辅助手套 0/5。RH5 派生网格限本机
- 回退到 `314b89316c8b0649ac91be888b058e1b288c9f33`

## S02 R09/R10 回环与动作对账

[r3/b-eeg-1710](https://github.com/ZZX0109/UnityGame-for-BCI/tree/r3/b-eeg-1710) · 代码 `aa6f04bca390c73a216f90c03943eb7e79279dc2`

- [Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/aa6f04bca390c73a216f90c03943eb7e79279dc2/Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity)
- 构建使用 Python Tools/EEGHand/s21_actions.py 与 r2_loopback.ps1
- 源码可联调。历史决策 36/36 对账，时序反例含正例 5/5
- 依赖 SDK 1.0.0、hands 71560545、获准 S02 MI
- 限制包括无实时意图验证，第二台电脑待测
- 回退到 `5de4f0ff499253eab50a0b7f6b7967e05b3cc167`

## 双臂、腕宽厚度、双侧标定与 W02

[r3/b-wrist-1710](https://github.com/ZZX0109/UnityGame-for-BCI/tree/r3/b-wrist-1710) · 代码 `4b69a062b0a34c90993c6962a20e9cfa52281031`

- [Assets/VirtualHand/Experiments/BareHandFreedom/BareHandContactCheck.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/4b69a062b0a34c90993c6962a20e9cfa52281031/Assets/VirtualHand/Experiments/BareHandFreedom/BareHandContactCheck.unity)
- [Assets/VirtualHand/Experiments/BareHandFreedom/BareHandDualArmsLab.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/4b69a062b0a34c90993c6962a20e9cfa52281031/Assets/VirtualHand/Experiments/BareHandFreedom/BareHandDualArmsLab.unity)
- 构建使用 BareHandFreedomLabBuilder.BuildW02
- APK 候选。EditMode 129 通过、1 缺轨迹跳过
- 依赖 同提交上肢 IK、授权 PICO 包
- 限制包括远伸差约 123 mm，接缝与锁定偏航待现场
- 回退到 `488edbb8777973de64344256a12ec9efbad91a3e`

## 光学裸手追踪和日常任务

[r2/pico-tasks](https://github.com/ZZX0109/UnityGame-for-BCI/tree/r2/pico-tasks) · 代码 `a9814bb930c7aa88d89f58fe5ff11315ec6c12a9`

- [Assets/VirtualHand/Experiments/BareHandFreedom/BareHandContactCheck.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/a9814bb930c7aa88d89f58fe5ff11315ec6c12a9/Assets/VirtualHand/Experiments/BareHandFreedom/BareHandContactCheck.unity)
- [Assets/VirtualHand/Experiments/BareHandFreedom/BareHandFreedomLab.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/a9814bb930c7aa88d89f58fe5ff11315ec6c12a9/Assets/VirtualHand/Experiments/BareHandFreedom/BareHandFreedomLab.unity)
- 构建使用 BareHandFreedomLabBuilder.BuildTraining
- 沿用 R2，无 R3 代码差异。仅保留人工矩阵
- 依赖 项目 OpenXR 与匹配的 PICO 依赖
- 限制包括失追恢复、握持、五任务需头显验证
- 回退到 `42dfb646ff27d88dea16446ed4ef2f6840cd5e48`

## 原始眼动、个体校正、平滑、锁定与眼手对照

[r3/b-eye-1710](https://github.com/ZZX0109/UnityGame-for-BCI/tree/r3/b-eye-1710) · 代码 `d5572b040a53f6d5877c1ba3de3bef95ad294543`

- [Assets/NeuralifeEyeTracking/NeuralifeEyeTrackingLab.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/d5572b040a53f6d5877c1ba3de3bef95ad294543/Assets/NeuralifeEyeTracking/NeuralifeEyeTrackingLab.unity)
- 构建使用 EyeLabBuild.BuildStudy / BuildStudyHands
- 两 APK 候选。编辑 33/33、播放 31/31、Python 37/37
- 依赖 同提交眼动实验、获准 PICO 包
- 限制包括预测与实际误激活率待实测
- 回退到 `82bb9f006550dc5592bebd03b89f8ab8cb199855`

## 康复手套独立训练

[r2/glove](https://github.com/ZZX0109/UnityGame-for-BCI/tree/r2/glove) · 代码 `d75ab368856101cc1589ee74f6ab4e556090281a`

- [Assets/VirtualHand/Experiments/RehabGlove/NeuralifeGloveLab.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/d75ab368856101cc1589ee74f6ab4e556090281a/Assets/VirtualHand/Experiments/RehabGlove/NeuralifeGloveLab.unity)
- [Assets/VirtualHand/Experiments/RehabGlove/NeuralifeHandAssessmentLab.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/d75ab368856101cc1589ee74f6ab4e556090281a/Assets/VirtualHand/Experiments/RehabGlove/NeuralifeHandAssessmentLab.unity)
- [Assets/VirtualHand/Experiments/RehabGlove/NeuralifeRehabTrainingLab.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/d75ab368856101cc1589ee74f6ab4e556090281a/Assets/VirtualHand/Experiments/RehabGlove/NeuralifeRehabTrainingLab.unity)
- 构建使用 Editor Play，独立程序使用 Windows Build Settings
- 沿用 R2。编辑 49/49，播放 1/1
- 依赖 同提交 Elena 和手套映射
- 限制包括五路弯曲和压力非实测
- 回退到 `7ea6507861c2a60f07c8988405a07c7e4c198da7`

## VR 手套

[r2/glove-vr](https://github.com/ZZX0109/UnityGame-for-BCI/tree/r2/glove-vr) · 代码 `b2babbf684f37a65060b79984e223c1c28750783`

- [Assets/VirtualHand/Experiments/RehabGloveVR/NeuralifeGloveVRLab.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/b2babbf684f37a65060b79984e223c1c28750783/Assets/VirtualHand/Experiments/RehabGloveVR/NeuralifeGloveVRLab.unity)
- 构建使用 GloveVrBuild.Android / Desktop
- 沿用 R2。wearLocal 2/2，未重打包
- 依赖 同提交手套，锁定缓存 3aa3e62bff
- 限制包括光学与手套联合佩戴未验
- 回退到 `52ce9088716ecc203afb007a7de26cb05683a792`

## 虚拟轮椅

[repair/rc-wheelchair](https://github.com/ZZX0109/UnityGame-for-BCI/tree/repair/rc-wheelchair) · 代码 `18e6d51f0f81e0213379c571380bbc20fdeb1ecf`

- [Assets/Neuralife/Wheelchair/WheelchairIndoor.unity](https://github.com/ZZX0109/UnityGame-for-BCI/blob/18e6d51f0f81e0213379c571380bbc20fdeb1ecf/Assets/Neuralife/Wheelchair/WheelchairIndoor.unity)
- 构建使用 IndoorBuild.Windows / Android
- 沿用 rc。编辑 6/6，播放 5/5
- 依赖 同分支座椅、手和输入模块
- 限制包括实体控制禁用，本轮未交付新包
- 回退到 `3227db13101bad38518abec1675c9a4288175f2b`

## 独立只读 SDK

[sdk04](https://github.com/ZZX0109/UnityGame-for-BCI/tree/sdk04) · 代码 `01cc9e92b27e5a2d4f92f844f2e6b28feca672cc`

- 无 Unity 场景。Package/package.json
- 构建使用 Tools/unity.ps1 与 Dist 包
- SDK 1.0.0 空工程 28 项通过
- 依赖 独立 sdk04 历史
- 限制包括第二台电脑待验
- 回退到 `39cdc55faa21af396bafcb9e458e2169b1697be5`
