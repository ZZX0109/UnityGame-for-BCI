# 采用范围与来源

| 资料 | 采用位置 | 边界 |
|---|---|---|
| [Hand39](https://github.com/MengyangGao/hand_exoskeleton/tree/a5d6a1de1cad0b27d47d62ecb8d4f4c7c4600ad7/mechanics/FDM_3DPrinting) | d5ea28d4 所附米制几何，经本地 verify_hand39.py 独立校验。35 个适配实例，四个腕臂安装件由统一腕托和自建安装件替代。逐件去向见 Hand39_Mapping.csv。 | MIT，Copyright (c) 2024 Kevin Stark，随附 FinalModel/Hand39-LICENSE.txt。裁剪、重拓扑、镜像、独立轴和滑座，未引入固件。 |
| [AirExo CAD](https://github.com/AirExo/airexo-models/tree/be70040cc7fbf60aa4ffc645c938c0f21c104da5) | 延用 B39 已核对的调节、肩肘连接和安装参考，仓库 MIT，缓存说明在 ../B39-1230/M0/air-readme.md。 | 只参考装配。未把其 STEP 放入应用。 |
| [MuJoCo 动力学](https://mujoco.readthedocs.io/en/stable/computation/index.html) | 3.17.0，arm_reference.py 独立检查位置、支撑和力矩，Python 侧随 NumPy 2.5.5 使用。 | MuJoCo Apache-2.0，NumPy BSD。未打入 Android。 |
| [OpenSim](https://github.com/opensim-org/opensim-core)、[MyoSuite](https://github.com/MyoHub/myosuite) | 参考关节坐标、模型与任务拆分。单轴静载和过载由 test_arm7 与 ArmResidualTests 检查。 | 未迁入核心、模型或第三方解剖网格，未做跨人体模型精度声明。 |
| [Wolbrecht 等](https://pubmed.ncbi.nlm.nih.gov/18586608/) | 使用帮助过量和撤助作为设计问题。停滞、恢复、无帮助轨迹的跨次对照在 ArmCapacityTests。 | 机制和数值均按本任务的工程试验设计，无临床推论。 |
| [Hicks 等](https://nmbl.stanford.edu/publications/pdf/Hicks2015.pdf)、[Millard 等](https://doi.org/10.1115/1.4023390) | 区分方程实现核验、独立求解器比对与人体有效性。本项目的 14 路为定力臂的简化拮抗单元。 | 未执行真人或肌电验证。无真实肌腱路径、跨关节肌、韧带、顺应性或临床分级。 |
| [PICO OpenXR](https://github.com/Pico-Developer/PICO-Unity-OpenXR-SDK)、[Unity XR Hands](https://docs.unity3d.com/Packages/com.unity.xr.hands@1.4/api/UnityEngine.XR.Hands.XRHandSubsystem.html) | 沿用项目锁定 SDK、输入源和 Dynamic 发布顺序。查看 H39XR/H39XR.cs 与 H39Clock.cs。 | 厂商条款和项目锁文件适用，未升级 SDK。项目自有 Elena 皮肤仅供本地开发和审阅。 |

本次没有向公开服务上传数据。项目模型、三方资产和各平台 SDK 仅在各自许可范围内使用。APK 与 Windows 均为本机软件试验件。
