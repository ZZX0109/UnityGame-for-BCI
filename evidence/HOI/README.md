# Neuralife 手物接触验证

本轮以 Unity 2022.3.62f3c1、Windows 编辑器和米制世界空间为准。用 [开发条目](tasks.md)、[分层用例](cases.md)、[测试索引](manifest.json) 和 [改前改后](before-after.md) 查结果。所有桌面轨迹来自软件输入。未采集人体、真机传感器或康复数据。

## 可复查的画面

- [自由抓杯录像](replay-041754-free-032319/desktop.mp4) 和 [帧表](replay-041754-free-032319/timeline.csv) 使用 [录制的双臂控制量](free-032319/events.ndjson.gz)。
- [双手倒奶录像](replay-041805-pour-041549/desktop.mp4) 和 [帧表](replay-041805-pour-041549/timeline.csv) 使用 [第九次手部输入](pour-041549/events.ndjson.gz)。[原试次七个时点](pour-041549/captures) 与 [流量变化](pour-041549/flow.csv) 使用原物理步号。
- 每段 MP4 来自 Unity 对录制输入的另一次物理模拟，按 50 Hz 物理步每四步取图，视频帧率 12.5 fps，无音频。时间表中的 fixed_step 是复跑步号，render_frame 允许重复。末行记录结束。视频为相机画面，不含屏幕 UI。运动学控制来自测试代码，不是人工输入或设备实测。未将流量积分显示成液体动画。
- [首次倒奶回放失误](replay-041351-pour-040932/desktop.mp4) 与 [原始失败回执](tests/movie-a.xml) 单列。原轨迹达到窗口即停，复跑未完成重新对准。

## 从桌面启动

打开 Desktop 工程的 `Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity` 并按 Play。先在右上方选择 Free cup 或五项 ADL 中的一项。等待双臂获得授权后，在手动面板选择手别和物体。用腕部 X、Y、Z 小步按钮接近，用前臂旋转、腕屈曲、腕偏移和逐指控件调姿。勾选相应的 Left grip input 或 Right grip input，先握再靠近也会继续判定。双手各自保留输入。可拖动 ADL 面板，使用切侧视或切俯视查看间隙。张开手指会发起正常分离。撤销握持意图会取消支撑。Reset 从新授权会话重开，Exit 返回原模式。

握持输入仅表示意图，接触掩码按小指到拇指排列。每个物体分别记录 5 个指腹采样和拒绝原因。手动链采用进入 1 mm、续触 4 mm、低于 −2 mm 拒绝，强对向法线起始阈值 −0.4、保持 −0.1。此组参数只用在桌面物体。约束要求 Host 与执行器的手别和模式一致。离台至少 5 mm 才显示提起。松开瞬间可能有一个物理步仍有绑定而支撑掩码已清空，见 metrics.csv 的 held_no_support。台面上复位或停稳与掉落分开。旧回放 101、202、303，原手动桌面 404 至 407，自由杯与倒奶共用 601，其余任务 602 至 611，训练 11、12。

操控链从 BilateralUpperLimbController 的关节目标及每手 20 个通道开始，经过原 AuthorizedHandInputGrant、HandInputRouter、VirtualHandHost 和 ElenaSkinContactSampler。ContactGraspLabDriver 保存每指表面观测，仅把合格候选送入原状态机和协调器。GraspConstraintCommandMapper 传递授权命令，RefreshAuthorizedAnchors 后一次 PhysicsStep，读取实际刚体和绑定代次，再由 BilateralTaskSuite 评分。只用于 EditMode 的规则夹具不在玩家构建中。空的旧手部 Transform 不产生输入。手腕和前臂使用裸露蒙皮。

## 任务和训练

- PourMilk 允许杯子留在桌上。壶倾角至少 55°，壶口顺重力方向与有效杯口相交才接收流量。目标 0.25 L，窗口 ±0.05 L。
- UnscrewLid 需要两只手分别持有，座面附近累计相对扭转 3 圈后再抬离 40 mm。CapPen 从开口侧越过入口并插入 24 mm。两项都检查物体局部姿态。
- CarryTray 需真实左右边缘支撑，起点在 90 mm 目标区外。先提起再送到目标，杯子须受托并稳定。虚拟切片任务只读交互状态，一个完整周期计一次。
- 右下 Die 或 Pen 会单独注册训练物体。J、I、K 控制拇、食、中指增加弯曲，U、O、L 减少，空格主动松开。先用手动面板移腕对准。Ready 等待实际持有，Holding 表示已有绑定，Dropped 代表失去支撑。骰子取世界朝上面，棱边显示问号。换握需从 A 到 B 的轴向相对移动和支撑交替。另一个 `Assets/VirtualHand/Experiments/InHandManipulation/InHandManipulationLab.unity` 保留原 Stage2 回放，两者证据分列。
- `Assets/VirtualHand/Experiments/DexterousInputLab/Scenes/DexterousInputLab.unity` 中切换 QWERTY、九键、钢琴或自由模式。普通键保留指腹保护，琴键使用骨端到可见顶面的投影和独立行程，默认黑键 4 mm、白键 5 mm，可在 HostContactBatchRouter 调整。琴键顶面与现有 Visual 顶面相同。未使用力度传感器。
- 眼手记录沿用场景传感器和记录开关。F6 启动提起试次，手、眼时钟未校准时只记录各自的来源时间。保留旧 Grasp API，hand-eye/2 不用眼动回调补填约束时间。接触观测、真实约束、离台和释放各自写入。头部朝向代理不可作为眼动实测。

## 诊断与复跑

F7 开关蒙皮上的骨骼、绿色碰撞体线框、黄色最近点连线、紫色法线和红色锚点线。F8 暂停或继续，F9 前进，F10 开关记录，F11 在记录中导出当前手部与物体网格和三张图。F12 在相同目标配置的全新试次重放上次输入。录制目录为 `Application.persistentDataPath/HOI`。文件名首两段为物理步号和渲染帧号。仅在请求捕获时 BakeMesh。桌面没有传感器原始骨架，最新绿色线框按各碰撞部件的局部盒、球体或可读网格绘制，网格为烘焙前的碰撞输入，并非 PhysX 内部凸包。早期两杯对照图绿色框仍为世界 AABB。录制器保存控制量、目标、原点、配置、种子状态、软件时钟和跟随误差。重放只提交控制量，场景重置负责初态，不重写物体姿态。模拟物理不承诺跨平台逐位相同。文件中 step 为同一会话的物理步，回放验证来源、目标、原点、步序、时间和手指输入，退出原因保存在 ReplayEndReason。新录制的 ADL 会话含每步 task，记录接收量、溢出、暂停、两侧支撑、扭转、插入深度和计数。

同一检出目录每次请更换测试标签。脚本将 XML、JSON 和本机日志写到目标工程的 evidence/HOI/tests。日志含本机路径与许可服务信息，仅本机保留，JSON 给出校验值。退出码、引擎关闭超时、跳过和测试断言结果分列。一次打包时临时目录改在 Library 内。示例从 Desktop 根目录运行。

```powershell
./Tools/Run-HOI.ps1 -Tag desk-check-01 -Filter 'HoiGeometryTests;BilateralTaskSuiteTests;HoiPianoTests;HoiTimingTests'
./Tools/Run-HOI.ps1 -Tag cup-check-01 -Platform PlayMode -Assembly Neuralife.VirtualHand.PlayTests -Filter 'HoiDeskPlayTests'
./Tools/Run-HOI.ps1 -Tag transfer-check-01 -Platform PlayMode -Assembly Neuralife.VirtualHand.PlayTests -Filter 'HoiAdlInputTests;TwoFingerPianoUnison;PhysicalGraspPhysicsPlayModeTests'
./Tools/Run-HOI.ps1 -Tag xr-check-01 -Project ../Tracking -Assembly Neuralife.VirtualHand.BareHandFreedom.Tests
./Tools/Run-HOI.ps1 -Tag apk-check-01 -Project ../Tracking -Target Android -Method Neuralife.VirtualHand.Editor.BareHandFreedomLabBuilder.BuildContactCheck
./Tools/Run-HOI.ps1 -Tag bench-check-01 -Project ../Bench -Assembly Neuralife.InspireG2.EditorTests
./Tools/Run-HOI.ps1 -Tag drive-check-01 -Project ../Driving -Platform PlayMode -Assembly Neuralife.Wheelchair.PlayTests
./Tools/Run-HOI.ps1 -Tag movie-check-01 -Platform PlayMode -Assembly Neuralife.VirtualHand.PlayTests -Filter 'HoiControlMovieTests'
python Tools/hoi_metrics.py evidence/HOI/adl-033746 evidence/HOI/free-033759 evidence/HOI/pour-040456 evidence/HOI/pour-040659 evidence/HOI/pour-040932 evidence/HOI/pour-041549
python Tools/verify_hoi_evidence.py
```

[双手倒奶](pour-040932/flow.csv) 先由左手移杯并放稳，右手提壶、移出杯口、停留后重新对准。自由练习与 ADL 录制的自动回放在菜单外单独运行，不能作为人工或设备输入。

本机留存原始 OBJ 和 NDJSON，仓库提交 gzip 无损事件、截图和哈希。要重算最终表面，在 Python 3.12 安装 open3d==0.19.0 与 numpy==1.26.4，使用 `python Tools/hoi_reference.py evidence/HOI/adl-033746 evidence/HOI/free-033759`。其他机器可重新运行 HoiDeskPlayTests 生成新目录，再把路径换为新目录。对封闭性未确认的组合网格仅做无符号最近点、三角形边的射线相交、边中点和面心采样。匹配同一顶点允许 0.1 mm 读回误差。以 1 mm 为轻触界限，离线值距界限不足 0.2 mm 或在线值小于零单列不确定。此比较针对已选顶点，不能估计完整手部或真实用户的漏触率。

## 工程组合与平台

四个独立检出目录同属 UnityGame-for-BCI。按 Desktop、Tracking、Bench、Driving 顺序审查各项提交。只在相应基础分支快进或挑选小补丁。Desktop 使用本机干净眼动工作区 7688ae4c，其上游 1598fed3 后已有三个本地提交。其余项目从各自远端提交创建。没有合并整个 Assets、Packages 或 ProjectSettings，也没有把四套工程打进同一安装包。具体 SHA 见 [索引](manifest.json)。

|工程|入口与输入|验证种类|
|---|---|---|
|Desktop|PhysicalGraspLab、DexterousInputLab、Stage2、眼动场景，同一工作区已有 Host 和授权驱动|编辑器与 PlayMode，未生成统一跨平台包|
|Tracking|BareHandContactCheck，OpenXR XR Hands，独立跟踪源|单独 ARM64 APK、EditMode 合成数据，未安装|
|Bench|Assets/VirtualHand/Experiments/InspireG2/InspireG2Lab.unity，选择夹具和八区探头|独立仿真，和桌面只共享数学约定及测试向量|
|Driving|Assets/Neuralife/Wheelchair/WheelchairIndoor.unity，鼠标点击杆帽并拖动，释放回中，M 切键盘，空格驻车|独立驾驶，鼠标跟随标作 AssistedHold，原 drive.csv 保持兼容，input_sources.csv 逐步标明来源|

在 Tracking 工程可直接打开 `Assets/VirtualHand/Experiments/BareHandFreedom/BareHandContactCheck.unity`。Android 构建只包含这一场景，未改 EyeLab 的构建目标。授权测试设备可用 `adb install Builds/BareHandFreedom/PICO/ContactCheck.apk` 安装独立包，在系统开启裸手跟踪后启动 Neuralife Contact Check。先确认 XR Hands 数据有效，再分别尝试空捏、靠近杯壁、交叉、遮挡与恢复。桌面台面在跟踪空间高度 0.75 m，杯子中心为 (0.08, 0.80, 0.34) m，需核对地面原点。日志 `contact-check-*.ndjson` 位于应用 persistentDataPath。Dynamic 承担输入、固定步只消费新样本、BeforeRender 只记录时序。显示修正中的 0.79 没有用于杯体。杯子为只读观测对象，未在该 APK 中授权桌面抓握。若有合法设备轨迹，可设 NEURALIFE_CONTACT_REPLAY 后重跑跟踪测试。EEG、手套等将来只能作为来源或意图，仍须独立验证接触和绑定。

## 开源与 P2

依赖范围只新增离线 Python 工具。版本以本机实际运行为准。以下引用按本轮附件 R1 至 R7 编号，未下载或训练外部人体模型。

- R1 [UnityPlugin](https://github.com/ultraleap/UnityPlugin)、R2 [PhysicsHandsPlayground](https://github.com/ultraleap/PhysicsHandsPlayground) 为事件与交互对照候选，未安装，未声称跑过上游示例。R3 [geometry3Sharp](https://github.com/gradientspace/geometry3Sharp) 为几何参考入口，未链接。盒、圆柱与开口容器公式在项目内实现。
- R4 [Open3D](https://github.com/isl-org/Open3D) 0.19.0，MIT，实际使用 CPU RaycastingScene 和 NumPy 1.26.4。只用于离线测量，未进入 Unity 或 APK。以 CPU 接口调用，未复制或修改上游源文件。版权及条款见 [Open3D v0.19.0](https://github.com/isl-org/Open3D/blob/v0.19.0/LICENSE) 与 [NumPy v1.26.4](https://github.com/numpy/numpy/blob/v1.26.4/LICENSE.txt)。本地对 601 和 602 的复核见各目录 reference.csv。
- R5 [ContactPose](https://github.com/facebookresearch/ContactPose) 留作按物体、抓型和手别分层检查漏采的研究入口。物体许可证逐件核对。用留出轨迹比较区域覆盖率，不作人体适用性结论。
- R6 [ContactOpt](https://github.com/facebookresearch/ContactOpt) 留作离线区分显示纠偏与真实输入的研究入口，比较原始和修正后穿透、漏触及手姿偏移。MANO 等模型另核授权。
- R7 [MuJoCo](https://github.com/google-deepmind/mujoco) 留作偏心质量、摩擦与滑移的独立对照入口。固定几何、质量、初态、重心和抓点，比较脱落及切向速度，未接入第二个实时引擎。
