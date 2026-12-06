# R64 交付报告：保存人体 Prefab 跨中线与全伸肘邻域连续性

## 基线、工作区和边界

- 基线 SHA：`b72b13db54d8222c1b0ea9d85d11bd52cc7b9415`（R63 证据提交）。
- 实现/测试 SHA：`b1dcb9c876c949cb9b6ef2f81667e6a46d7298dc`；运行视觉采集测试增量 SHA：`345697b3111dba3814f9306c7328b5baf43b716b`。
- 分支：`codex/upper-limb-game03-r64-runtime-midline-singularity`。
- 独立工作树：`C:\Users\Ait\Desktop\Neuralife-worktrees\Game03-upper-limb-r64-runtime-midline-singularity-20261207`。
- 修改前基线、文件归属、11 项保护资产 GUID/哈希、治理快照和 GUID 总表见 `baseline-manifest.json`。
- 只新增了一个 PlayMode 运行夹具及 `.meta`；没有改运行时控制器、人体 Prefab、Elena 资产、Host、Router 或其他既有测试。
- Unity 使用 R61 中同一锁定提交的 PICO XR 包缓存副本，位置在本工作树忽略的 `Library/PackageCache`；Packages manifest/lock 未改。

## 算法路径和测试方法

测试直接接入既有 `BilateralUpperLimbController.TryReachSpatialTarget`：逐帧 Transform 目标经 `RefreshActiveIkTarget` 进入 `UpperLimbKinematics.SolveInverse`，再由 `FullBodyPoseController` 写入已绑定的肩、肘和腕骨。目标位置由保存人体实测几何的 FK 生成；目标 Transform 在 PlayMode 中连续移动。不是只运行独立数学解算器。

跨中线测试在 `bodySpace.x=0` 定义身体中线，从左右自然坐姿分别搜索 `LabDefault` 工程 ROM 内的对侧可达目标，要求目标越过中线至少 30 mm，再以 300 帧路径驱动各侧。肘分支切换以实际肘相对每帧解析极方向的投影符号计算。30 mm 只是保证目标确实跨过平面的测试夹具值，不是临床阈值。

奇异邻域测试先把当前肘屈伸移到 8°预备姿态，再驱动 4°、2°、1°、0°、1°、2°、4°、8°。零屈伸目标的 FK 腕距肩等于两段骨长之和，用来覆盖模型的最大伸展边界。预备姿态的目标跳变单独记录，避免把进场误差算成奇异邻域残差。

## 保存人体 Prefab 运行结果

在 Unity `2022.3.62f3c1` 中实例化 `Assets/StreetCrossing/Resources/FirstPersonFullBody.prefab` 与 `Assets/VirtualHand/Prefabs/ElenaFF/FirstPersonHands.prefab`，测量实际骨骼。逐帧记录在 `midline-runtime.json` 和 `near-extension-runtime.json`。

跨中线 PlayMode 夹具还使用 Unity `Direct3D11` 临时相机，对同一保存 Prefab 实例的运行姿态直接渲染 1280×720 PNG；相机依据实际可见网格边界取景。左图在左腕越过中线后采集，双侧图在左右各自完成跨中线运动后采集。图像是运行时画面，不是示意图或离线合成图：

- 左侧跨中线：[left-cross-midline.png](visuals/left-cross-midline.png)
- 双侧跨中线：[bilateral-cross-midline.png](visuals/bilateral-cross-midline.png)

| 指标 | 左侧 | 右侧 |
|---|---:|---:|
| 实际腕起点 → 对侧终点（body-space x） | −160.0 → +35.4 mm | +160.0 → −35.4 mm |
| 实际腕过中线次数 | 1 | 1 |
| 肘极分支符号切换次数 | 0 | 0 |
| 最大肘极残差（跨中线） | 0.976 mm | 0.973 mm |
| 最大逐帧肘位移（跨中线） | 0.942 mm | 0.937 mm |
| 最大上臂/前臂长度漂移 | 0.00000018 / 0.00000013 m | 0.00000013 / 0.00000012 m |
| 跨中线结束位置/角度残差 | 4.961 mm / 2.973° | 4.970 mm / 2.965° |
| 非目标腕最大漂移 | 0 m | 0 m |

跨中线位置/角度误差均在本控制器当前 IK 配置容差 10 mm / 4° 内；肘极残差低于代码已有的 1 mm 收敛常量。这些是软件实现容差，不是临床标准。

零屈伸往返结果：左右均报告有限输出，分支切换 0 次，最大伸展目标距 `upperArmLength + forearmLength` 的差为 0。实际控制器肘角在该目标处分别为 0.571°、0.573°；腕最终残差 1.838 mm，角度残差 0.296°、0.309°。奇异邻域路径最大位置残差 9.836 mm、9.848 mm，最大逐帧肘位移 1.578 mm、1.580 mm，最大骨长漂移低于 0.00000017 m。进场到 8°姿态用了 13 帧（0.2167 模拟秒），其首段最大位置误差为 393.4 mm，收敛后为 1.52 mm、1.53 mm；这是测试将目标从自然坐姿一次设到伸肘预备姿态产生的目标误差，逐帧肘位移仍受控。数据均为 Unity 软件模拟时间和保存模型运行结果。

## 定向验证

- R64 保存人体 Prefab 跨中线与伸肘邻域 PlayMode：`r64-playmode-tests.xml`，2/2 通过。
- PlayMode 同时检查可见人体渲染内容并保存左右侧运行截图；图形设备为 Direct3D11。
- `SeatedArmSolverTests` EditMode：`r64-seated-arm-editmode.xml`，1/1 通过（解析连续性补充检查）。
- R58 保存全身 Prefab 几何/单侧写入 EditMode：`r64-saved-body-editmode.xml`，2/2 通过。
- 实现差异 `source.diff` 为完整零上下文补丁；`git apply --check --reverse --unidiff-zero` 通过。源码 `git diff --check` 通过。
- 首次增量编译发现新测试遥测对象缺少两个临时极方向状态字段，已补齐；最终重新编译后，上述 XML 均为 0 失败。

## 保护检查、缺口与结论

11 项受保护 Prefab、模型、既有 Host/Router/Provider/Aligner 的 SHA-256 和 GUID 均与 R64 基线一致；GUID 总数由 738 增至 739，重复数为 0。保护工作区 `Game03-Integration` 仍为 HEAD `b8fbd433c06519ba95c3847d489f25c5e634d4ac`、32 项原有 dirty。本轮没有改动该工作区。

本轮生成了 Unity 软件运行截图，但未生成视频；没有真实追踪硬件或人体验证。结果证明当前软件控制路径在这两个保存 Prefab 上能跨越身体中线，并稳定通过全伸肘邻域；不能推广到不同体型、任意姿势、站姿/VR 或临床场景。最大/最小可达矩阵、跟踪中断、多源切换以及 A4–A6 仍需继续验证/接入。软件仿真不等于真实运动或康复效果。

Scheduler 仍为 `SAFE_STOP`、冻结周期预算为 0；没有启动正式周期、提交 `REVIEW_PENDING` 或合并生产分支。

**进入统一生产版本：否。**
