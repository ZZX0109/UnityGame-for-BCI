# Hand39 · B 交接与回退

2026-12-30。B 分支 feature/exo-okr-offline。素材 d5ea28d4，Windows 与独立 APK 的源码 567d0e182feab4bca28893f3ef6aa0f028bb86b3。其后的报告及 Blender 导出工具更新不改运行资产。原版 3b9a11c6 的装配和判据保留。

## 来源与边界

- 原始包位于 ArtSource/Exoskeleton/Hand39。SHA-256 为 e9d76d8348dde3e621011487131d119f490e8b0012cb35e12218193ae4680d66。引用 [手部装配](https://github.com/MengyangGao/hand_exoskeleton/tree/a5d6a1de1cad0b27d47d62ecb8d4f4c7c4600ad7)，MIT，版权及许可见源目录 LICENSE.txt 与运行资源 H39License.txt。[AirExo](https://github.com/AirExo/airexo-models/tree/be70040cc7fbf60aa4ffc645c938c0f21c104da5) 仅参考独立臂段设计，未引入其网格。Elena 沿用项目原许可证和归属说明。禁止将本机录入、未授权网格、个人数据或构建目录放入 Git。
- [实例去向](Hand39Mapping.csv) 逐行按实例识别。保留或适配 35 件，30、31、33 由单一腕托替代，37 未采用。手指各自有孔轴、安装座和闭环，拇指改用两道背侧半壳和末端壳。导轮只按示意绳长转动，无张力、硬件或真实出力。虚拟手 20 个通道并非 20 个电机。
- 四指的基准坐标是局部导向架。孔环投影到每指 YZ 平面，轴为局部 X。表内 zeroDeg 是安装偏航，手指驱动零点以源装配中立为基准。移动座行程按帧输出，超过 55 mm 停显。左右骨链独立，左侧加载时镜像网格顶点和绕序，未复用右手世界变换。桌面不使用真实肩肘数据，外观修形不影响碰撞体。

## 最小接入

1. 先检查版本。只引入 Assets/VirtualHand/Experiments/R6 内 Hand39 资产、显示、测试和构建代码，以及 BareHandFreedom/H39Observation.cs 和对应 meta。保留原 .meta。A 的统一入口、评分、抓取状态机、输入路由和真实任务场景本轮均未修改。
2. 桌面由 BWearPanel 管理独立显示副本。EX02 专项中选择三维穿戴预览。EX03 保留手动仿真录入。EX06 开启「助力策略实验」后，重算场景再切换三路、暂停、步进和跳首入首退。EX07 只注入副本。旧代理仍可直接选择。
3. XR 单独使用 Neuralife.H39XR，依赖 Neuralife.R6、Neuralife.VirtualHand.BareHandFreedom 和 UnityEngine.UI。构建程序集另依赖 BareHandFreedom.Editor。H39Observation 仅公开原输入的只读状态。遵循 [XR Hands 更新顺序](https://docs.unity3d.com/Packages/com.unity.xr.hands@1.4/api/UnityEngine.XR.Hands.XRHandSubsystem.html)。H39XR 在原人体求解后读取现有姿态，每手按 Epoch 与 DynamicSequence 去重。双眼共用世界姿态，BeforeRender 不推进任务。保留原始相机和音频监听器。辅助轨迹在独立线框中显示。
4. A 接入 ADL 时另建开关，在其最终求解完成后使用 H39Mount 绑定同侧 upperarm、lowerarm 及 ElenaHand。按各自追踪侧调用 H39Clock.Read，通过后只更新显示。失效立即 Clear，失焦、重定位或切换使用 Barrier，退出 Dispose。不同场景的宿主不一定是 BareHandFreedomLab，避免直接将整个独立场景及其输入源挂到实际任务。校验物品归属、接触、手侧、任务阶段及计分完全独立。
5. 回退时关闭 EX02 预览、EX06 实验，头显用 BARE 或 RESET。集成前备份分支并单独引入差异，需撤销时只回退本轮变更。原始 d5ea28d4 不需要撤销。单独包 com.neuralife.hand39.preview 与已有训练包隔离。

## 复现

使用 Unity 2022.3.62f3c1，Built-in，不升级 Packages。只在干净的本地验证副本中构建。每次 B_WEAR_OUT 指向新目录，B_WEAR_DRAW_ALL=1。编辑模式选择 BWearBaselineTests、BWearPreviewTests、BWearSurfaceTests、BWearReturnTests、BStudyTests、BPracticeTests、H39Tests、H39MotionTests、H39ArmTests、H39DeliveryTests、H39FilmTests、H39ClockTests、H39SceneTests、H39DropTests、BareHandFreedomTests、HandMappingTests。运行模式选择 H39PerformanceTests、BWearDeskTests、DualDeskTests、DeskExchangeEarlierBoxOpening、FixedAndFreeWristSameLanding。另做 406 独立重启三轮。不得启用实体运动。

- 对初始开发节点，verify_hand39.py --out 后将校验后的 Model 目录置于工作站产物根下 Source/Model。Tools/Hand39/prepare.py 接收 Source/Model 和 Fit 目录作为两个参数，导出运行资源。所需 Python 包包括 numpy、scipy、trimesh、fast-simplification。原生高模只在本机用作对位。
- 在 H39ReferenceTests 生成的 Ref 数据基础上运行 model.py。H39ArmTests 的双侧三部位网格以 Socket 目录作为修形源。shapes.py 生成 Blender Shape Keys 与 FBX，回读六组变形至 ShapeKeys/H39Fit.bytes。Unity 通过 [Blend Shapes](https://docs.unity3d.com/2022.3/Documentation/Manual/BlendShapes.html) 只修改显示蒙皮。二进制随版本打包，无需在启动时安装 Blender。
- Check 目录使用 B39_SURFACE=1、B39_FILM=1。Every 目录单跑 H39MotionTests 及 B39_CHECK_EVERY_POSE=1。contacts.py 分别读取这两个目录，使用 python-fcl 对实际三角面复核。joint_review.py 接收产物根目录，按帧合并指标。movies.py 接收 Check，依赖 imageio-ffmpeg 及本地中文字体。Blender 5.2.3 以 --background --factory-startup --python-exit-code 2 --python 指定脚本，再以 -- 传入产物根。fullarm.py 将实际装配快照另存本地模型，禁止将其与皮肤源加入仓库。
- Windows 指定 NEURALIFE_UNIFIED_EXE，使用 -buildTarget Win64 -executeMethod UnifiedBuild.Windows。Android 指定 NEURALIFE_BARE_HAND_APK_PATH，使用 -buildTarget Android -executeMethod H39Build.Android。设置 -batchmode -quit、独立日志和临时目录。Android 会在副本生成 Assets/B39Preview.unity。沿用 PICO OpenXR SDK 3aa3e62bff，ARM64、OpenGLES3、HandsOnly。保留厂商及 XR 项目设置在隔离副本。应用 ID com.neuralife.hand39.preview，0.3.9 (39)，APK v2 签名检查通过。

## 本次结果与限制

本机 B39-1230/Review.md、Review.html、Manual.md、Progress.md 及 evidence.csv 为操作和复核入口。编辑器 70/70，运行模式 5/5，Windows 31 场景零错误。旧模型与新版各 1,102 次绘制。80 条合成输入完成 23、57、80，平均干预 0、1499.125、1057 ms，平均腕位峰差 33.87、22.80、26.01 mm。未调助力判据。固定腕 73 mm 受阻条件保持不变。

258 个采样姿态的三角面检查未检出原件间、硬件与皮肤、跨区、参考道具组的表面相交。自建销轴、导轮安装座及软垫接触单独保留，穿透深度未知。未跑真实头显、A 的 ADL 场景接入及人体试用。旧候选 7efe6ab0 的方盒 406 提前松手复测曾出现一次绑定数为 0，当前候选三次重启均通过，不能排除间歇性失败。未改 A 的抓取逻辑和计分。
