# 第 02 批 · PICO 五项训练腕部与个体标定 W02

2026-12-21，Unity 2022.3.62f3c1，独立分支 codex/wrist02-calibration。起点 r2/pico-tasks @ a9814bb930c7aa88d89f58fe5ff11315ec6c12a9，原工作树干净。SSH 超时后通过 HTTPS ls-remote 确认七个附件参考分支均未前移。本地 Editor 验证，无新 APK、无真机操作、未发布。

## 结论

Training.apk（com.neuralife.barehandfreedomlab.training）由 BareHandFreedomLabBuilder.BuildTraining 使用 BareHandContactCheck.unity。OnEnable → StartTraining → ShowShortWrists → Arm.Shorten。核实的是构建路径，现场安装包哈希、现场姿态及主观显肿侧别未知。

旧版左右腕均把 40 个近端边界点压成同一点，每侧短腕有 40 个退化面及 1 个异常法线，完整网格两项为零。旧版已防重复调用，左右运行时网格独立。未发现权重和异常或渲染节点非均匀缩放。UpperLimbForearmSkinTwist 的辅助骨处理近肘皮肤，接缝留给原骨，腕部另由 UpperLimbWristSkinBend 的 32 段弯曲处理。UpperLimbReviewSkin 使用 Standard 光照，顶点 alpha 控制两套纹理混合，没有额外法线贴图。GPU 材质效果仍需人眼复核。

新短腕保留原弯曲区，从绑定空间 40 mm 后渐变到约 71 mm，用有限边环封面，恢复时还原顶点、三角形、法线、颜色和包围盒。沿用原动态网格及权重。不修改抓握条件、物理碰撞或整手缩放。末端缺陷已消除，现场显肿的唯一成因尚未确定。

![同一中立姿态的实际蒙皮正侧轮廓](profiles.svg)

|左侧中立位近端距离 mm|完整宽×厚|原短腕|新短腕|
|---|---|---|---|
|0|70.91×42.67|70.91×42.67|70.91×42.67|
|10|64.49×42.36|64.36×42.31|64.49×42.36|
|20|55.82×42.80|54.57×42.00|55.82×42.80|
|40|51.76×46.26|44.11×39.89|51.42×46.10|
|55|53.21×50.16|42.57×40.70|47.11×45.35|
|65|54.48×52.87|39.04×39.16|31.54×31.77|

原短腕在 40 mm 处过窄，向掌根迅速变宽。新版该处变宽，接近完整模型，65 mm 处收窄。若用户所指恰为中段过粗，仍可能不满意。未提供真人实测，以上仅为模型尺寸。

## 复核与边界

- PASS。Wrist02Tests.PairedSkin 经 Unity 进入真实训练场景，90 Hz 合成时标，12 个预热帧和 14 个样本。中立、握拳、屈伸、双向偏转、旋前后、杯握姿势、快速反转、远伸、交叉和转头。杯握仅是手形，抓放另见现有 SimulatedLiftTransferRelease 双侧及 CupNeedsOppositionAndFreshReentry。通过 BakeMesh(true) 与同一正交投影测截面，三角形求交，宽轴为食小指根连线投影，厚轴正交。0 mm 处可能包含倾斜手掌，不能换算腕围。每姿态每侧六截面，full、同骨姿切换 fixed、独立重播 short 共 504 行。旧版 legacy 348 行包含 full、short 和最后一姿态 fixed。
- PASS。新旧同模式可配对行的腕、掌、食指尖位置在 CSV 精度内无变化。固定骨姿切换三者及肘偏移均小于 0.001 mm。新短腕塌缩面、异常法线、异常权重和均为 0。最大接缝最近顶点距离 0.00076 mm。除转头外左右宽差小于 0.001 mm。合成数值精度不代表头显精度。
- FAIL（已有边界）。完整 IK 和短腕不能在不可达时维持同一世界位置。远伸相差 123.24 mm，交叉约 3.59 mm，头转 45° 右手约 13.94 mm。完整臂限制伸长，短腕保留追踪端点。默认跟头偏航导致转头样本两侧 0 mm 截面宽差 18.38 mm。没有改动此可达策略。静坐时可启用 Lock torso yaw，已测转头 65° 躯干不转。需用实测躯干姿态检验。
- PASS。基础 124 通过，修改后 128 通过，均 0 失败。单独运行旧版几何采样通过代表成功取样，旧网格质量本身未通过。新增不对称臂长、单侧失追与恢复、配置拒绝及传感器时序测试。开发中修正了 BakeMesh 缩放不一致、测试跨域初始化及编译问题。原始 XML 和日志在工程上一级 baseline、legacy、verify 同名文件。tests.csv 为摘要。
- BLOCKED。ReplayRecordedHandContact 缺少 NEURALIFE_CONTACT_REPLAY，每轮跳过 1 项。实测腕宽厚相对误差留空，须同解剖截面按 (模型值−实测值)/实测值计算。
- NOT RUN。PICO 实机、APK 构建、真人尺寸、逐场景佩戴评价、真传感器、独立 PlayMode 全库、全部五项端到端人工训练。未实际检查头显逐眼材质。下一步用授权同轨迹与锁定相机，按五项逐侧对照，复查转腕、桌面限位、抓取脱手、反光及封口。

## 使用

1. Unity 打开 Assets/VirtualHand/Experiments/BareHandFreedom/BareHandContactCheck.unity。Tools → Neuralife → Wrist 02。选 Left / Right。按毫米填写各侧上臂、前臂、腕宽厚、掌宽及拇至小指三节链长，肩宽为双侧共享。Measured 只填实测，Estimated 为估计，Preset 为预设，质量值 (0,1]，Missing 用两个 0。Save local profile for next scene 写入 Application.persistentDataPath/wrist02.json。PICO 与编辑器各自保存，不会自动同步。不要提交个人文件。
2. 重新加载时取版本 1 快照，也可在首次 Apply 前调用 ConfirmDimensions(profile,true)。缺项回退原始臂长与原有 12 帧掌指估计。腕宽厚仅供对照，掌宽和指长影响蒙皮拟合，追踪关节点及接触半径不由个人外观覆盖。臂长与肩宽驱动 SeatedArmSolver，按侧调整肘腕位置与运行时绑定。失追隐藏单侧，不写入档案。锁定后改值需重载。无传感器时锁定偏航使用首次有效朝向，未锁定沿用跟头估计。IWristSegmentSource 预留五段，时差不超过 30 ms 且旋转有效才标同步，目前仅躯干驱动偏航。
3. 有输入的 Play 模式暂停后在工具窗切完整臂/短腕，Front / Side 固定正交视角，Diagnostic overlay 提供中性材质覆盖、线框、腕轴与碰撞体包围盒。不会改变碰撞体。训练现有 contact-check 日志中 tracked 为输入关节估计，ikShoulderElbowWrist 为估计解，preDisplay/ corrected 为显示约束前后，model 为骨点。皮肤截面另见 paired.csv，未将显示修正当真实物理测量。
4. 项目根目录运行以下命令。工具输出 Library/Wrist02.csv，匿名中立截面原始点和索引在 Library/geometry-*、faces-*。不运行 Unity 也可直接检查已提交结果。compare.py 对缺行、退化、接缝和漂移断言。

```powershell
$project = (Get-Location).Path
& $unity -batchmode -nographics -projectPath $project -runTests -testPlatform EditMode -assemblyNames Neuralife.VirtualHand.BareHandFreedom.Tests -testResults "$project/../verify.xml" -logFile "$project/../verify.log" | Out-Null
python Reports/Wrist02/compare.py Library/Wrist02.csv
python Reports/Wrist02/compare.py Reports/Wrist02/paired.csv
```

$unity 指向 2022.3.62f3c1 Unity.exe。变更索引用 git show --stat 查看。主要文件为 BareHandDualArmRig、BareHandSkin、TrackedPalmBinding、UpperLimbWristSkinBend、WristEnd、WristCalibration、Editor/WristInspector、Tests/Wrist02Tests。恢复默认档案可移走本地 wrist02.json 再重载。代码回退在干净分支 git revert 本批提交，或打开未修改的 r2/pico-tasks 原工作区。