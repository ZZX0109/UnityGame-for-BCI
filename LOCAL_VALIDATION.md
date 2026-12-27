# R5 本地与现场验收

**所有 Unity 运行签收和现场签收均待验证。** 分支 `r5/rehab12`，源基线 `6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5`。本轮未合入主分支，未改原场景、ProjectSettings 或旧输入，未向真实设备发指令。

## 云端阻塞与证据

- Linux 安装官方 Unity 2022.3.62f3c1（1623fc0bbb97），`Unity -version` 返回对应版本。项目副本启动缺图形显示，换用可写 HOME 和 `-nographics` 后仍退出 1，末行为 `No valid Unity Editor license found. Please activate your license.`。本轮没有代为接受协议或激活账号。
- 在干净提交 bd272cc 用下方脚本加 `--nographics --legacy --module M02 --build Win64` 复测。EditMode 未产生可用 XML，脚本标记 `no_valid_run`，没有继续执行 PlayMode、旧场景和构建。见 [启动状态](Docs/R5Rehab12/Evidence/editor-attempt.json)。Linux 安装只含 LinuxStandaloneSupport，Win64 和 Android 还需要对应构建模块。
- 官方 Editor 的 C# 编译器、真实 Unity 引用、测试框架和独立 .NET 测试均已使用。独立编译无法核验资源导入、完整工程编译、渲染、运行时权限、Unity 物理或包构建。Windows 条件编译也使用 Linux 托管引用。
- 已检出 PICO OpenXR SDK 锁定提交 `3aa3e62bff41df618529eeb60ff02c29a515dafe`，核对 ADB 1.0.41，`adb -P 5137 devices -l` 退出 0 且设备列表为空。未使用 PICO、真人、真实 EEG、EMG、眼动、足部追踪、机械臂、执行器或授权人体历史记录。仿真力和模型估计不代表实测。
- 声音走 Windows 本机 SAPI，缺声库或不支持时保留大字。云端已验证无声音时的确认逻辑。声音可听性、语种、中文字形、Android 平台兼容性及视角须本地复核。

## 第一次复测

在拥有授权的开发机准备干净的临时检出，路径使用未占用的目录。当前项目基线存在原有大写 Docs 和小写 docs 路径，先确认工作树干净。原工程目录保留不动。以下为 PowerShell 示例，Python 3.10+ 和 .NET 8 可用。

```powershell
git fetch origin r5/rehab12
git worktree add --detach ../r5-check FETCH_HEAD
Set-Location ../r5-check
git rev-parse HEAD
git status --short
python -B Tools/R5Rehab12/cloud_check.py --report ../R5-Replay.html
$unity = 'C:\Program Files\Unity\Hub\Editor\2022.3.62f3c1\Editor\Unity.exe'
python -B Tools/R5Rehab12/local_validation.py $unity ../results-r5-01 --legacy --module M02 --build Win64
```

脚本只允许新建项目外的输出目录，拒绝脏工作树。首次仅检查两套 R5 测试时可省略 `--legacy --module M02 --build Win64`。每次换新目录。非零退出码、缺 XML、零用例、跳过、不确定或失败均不签收。先查 `summary.json` 与逐程序集日志。测试通过后才调用 `Neuralife.Rehab.Editor.Batch.Build` 生成临时单场景开发包，不改默认场景列表，不安装或运行包。用 `--module Mxx` 逐个构建。Android 必须在隔离工作树有正确的 SDK、NDK、JDK、OpenXR Provider 和开发签名，使用 `--build Android`，禁止使用发布密钥。所有平台独立记录。

在 Editor 菜单选 `Neuralife/R5/Mxx`，点 Play。先点示例和反例，再手动操作，测试停止、取消、失焦、复位、重进和退出。合成回放每个逻辑步骤 100 ms，显示节奏独立；M12 和 M08 有各自时间基准。Windows 的匿名记录在 `Application.persistentDataPath/R5-<session>.jsonl`，保留在受控本地目录。脚本、按键和证据见 [模块索引](Docs/R5Rehab12/README.md)。停止后须复位，任何未确认执行、错误目标、失效输入触发或泄露短语都阻断签收。

## 逐项矩阵

| 模块 | 本地 Unity 与桌面检查 | 现场只读检查 |
|---|---|---|
| M02 | 左右各跑直通、镜像、受限和意图辅助，遮挡抓持后不得残留。对叠显示检查拇指方向、头转不漂移、无重复碰撞 | PICO 交叉手、单侧失追和摘戴复标，缺测单列 |
| M12 | 原 R4 入口与新试次回放同一已授权包，核对时间、拒判、帧号、停止后零新增。三手路径在 R4 整合后分别测 | 核对电极、单位、时钟及会话隔离，区分历史、在线与人控 |
| M08 | 运行 ArmPhysics 的 LeftCup、RightCup、CancelDuringLift，另测歧义、插障和换目标。检查接触、放稳、取消持稳及低帧率轨迹 | 有手部设备时仅核对侧别、方向和只读回传。真实机械臂另立台架 |
| M07 | 两种布局、实际中文语音及静音回退。切到鼠标，在格内保持后按空格确认，点朗读。逐格扫描、编辑、撤销，重启不保留短语 | 核对支持的眼动型号、眼镜、失焦、校准和词表 |
| M04 | 翻转身体坐标和起始朝向，复查左右有效机会分母；听提示音方向，遮挡不能计遗漏 | 多点校准，已知目标漂移和有效位 |
| M05 | 同侧和双侧各跑两视角，隐藏时无轮廓或阴影，偏移不影响原始位置和物理手 | 外部定位基准独立标定，未标定不解释感知功能 |
| M01 | 对照 LL01 原入口与新坐姿任务，A/D 单脚保持后放开，关节复位，检查足底穿透及趾骨支持 | 授权足部参考对准角度与独立接触时序，仅坐姿 |
| M03 | 同一终点比较伸臂和前倾，换座位朝向，核对头手降级与原接触/提起时间关联 | 独立胸骨及骨盆定位，缺失时不推断平衡风险 |
| M06 | 方向键移动、回车取杯，复测示范、复行、绕行，失焦不计时。Orbit 需地图配准后另测 | 仅坐姿虚拟导航和舒适性，不行驶 |
| M09 | 断网启动，逐个确认、撤销、超时、重连，旧回执不得覆盖新状态 | 只检输入与确认，禁止连接家居、门禁、护理或病床 |
| M11 | 宽窄两种尺寸配对跑三种通用末端，逐帧看接触点，握持切换无残约束；原 Elena/RH5 另行映射 | 有授权记录才做肌电包时间与来源核验，不声明真实义肢反馈 |
| M10 | 核对 M10Face 五通道、材质、正面与左右、镜像和慢放，去掉资产测试回退，检查无影像落盘 | 经同意和独立标定才核对相机侧别、遮挡、光照与有效段 |

## 附加回归及签收材料

1. 在相同基线与候选分支分别打开 `Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity`。用 HandTaskShelf 重测 11–15 的倒奶、切土豆、拧盖、盖笔帽、端托盘，再测掌内移笔、双手交接及 LowerBody 下的 LL01。原场景无新编译、输入或物理错误才可继续。
2. Eye 01 复测 `Assets/NeuralifeEyeTracking/NeuralifeEyeTrackingLab.unity`。R5 可在新场景手动挂 EyeBridge，显式指定 view、已授权的 GazeSensor 及其 view、projection 和以身体中线为基准的 body。不得把头向或鼠标记成眼动。R4 MotorLab、HandSync、O/T/H 和模型对照未整支整合。另开工作树按 [交接](Docs/R5Rehab12/HANDOFF.md) 核查各分支。
3. 桌面按 30、60 和可用高刷新率各跑一次。PICO 按实际刷新率执行。记录构建配置、运行时长、采样时钟、丢帧率、帧时间 P50/P95、主线程、渲染与 GC。跨时钟未对齐不报延迟。缺设备时填 NA，不凭编译或模拟结果签字。
4. 每项填写提交、工具版本、设备型号、匿名试次、输入来源、校准版本、正常和失败数、缺测、复现步骤、日志位置与复核人。现场检查需获授权。未收集原始人体资料，不得向 Git 提交人脸、个人短语、设备标识或生理数据。临床适用性另行审查。

## R5.1 独立研究的复测边界

代码点 `56bc67f` 已按上文方法在干净的独立工作树重试。创建可写的用户配置和缓存目录后，2022.3.62f3c1 的 EditMode 仍退出 1，日志显示 `No valid Unity Editor license found`。[运行状态](Docs/R5Rehab12/Research/editor-attempt.json) 没有测试 XML，未启动 PlayMode、本地构建或旧入口。ADB 仍无设备。用 Editor 自带编译器通过六组托管引用编译，包括新增的四个 ResearchContracts 测试方法。眼动链 13 个程序集独立编译通过，原上游包产生 10 条警告。这些检查均不表示场景已跑通。

进入已授权的干净工作副本后，先执行上文“第一次复测”的全套命令。新增算法与模型为独立研究入口，默认场景不会自动加载。以下步骤只在隔离副本验证，不向任何执行器发指令。

1. 在 EditMode XML 查找 `ResearchContracts` 的四个用例，分别复查腕掌丢失、不可见起始、纯直流和封门反例。缺少任一用例或 XML 时先检查测试程序集与编辑器版本。运行 `dotnet run --project Tools/R5Rehab12 -- research ../r51-repro` 取得同输入的参考数值。若有 XR 采样，确认使用 Unity XR Hands ToIndex，腕 0、掌 1，身体坐标先经 Localize 转为局部姿态。首帧、腕丢失和未完全恢复帧不得计分。
2. 在 Blender 打开 `Tools/R5Rehab12/RigArt/Models` 中的两个工程，对照 [回读报告](Docs/R5Rehab12/RigArt/README.md)。在隔离的模型测试场景检查导入的米制比例、左右、蒙皮、材质，以及第 1、13、25、37、49 帧。GLB 需要可用的导入器，关节约束须按同名 JSON 单独核对。手指胶囊和脚踏面检查没有覆盖全部网格碰撞。通用人体手、仿生手和夹爪不能作为 Elena、RH5 或 ZRH300 的实装证明。
3. 复核 M08 的四个停止种子 10087、10098、10103、10132。对照 [原始接触与判定](Docs/R5Rehab12/Arm3D/stops.json) 区分接触方向被过滤与真实失握。M11 用种子 4 的拇指张开和禁用碰撞两种条件，检查被动承托。R5 默认平面机械臂、独立六轴和五指指垫属于不同模拟器，不共用通过数。
4. 按 [M12 说明](Docs/R5Rehab12/IntentLab/README.md) 复核合成包，记录刺激时刻、预测、采纳、拒判、停止及放好，单列纯静息和人为错误指令。原 0.5 秒动作窗与合成任务时间不匹配，4.5 秒组仅为离线对照。不得据此放松拒判或 STOP，也不把模拟标签当成使用者意愿。
5. 用 `python -B Tools/R5Rehab12/cue_check.py ../r51-cues` 生成声道与固定短语 P0 样例，依赖 `espeakng-loader==0.2.4`。在低音量下验证左右声道与汉语可懂度，另在 Windows 复测原 SAPI、静音和文本回退。未经确认不得朗读。实际设备需单独记录校准、盲区、漏选与误选。24 小时加速时钟未覆盖连续开机、发热或掉帧。

[本轮独立结果](Docs/R5Rehab12/R51.md) 不改变原有 12 条 Unity、12 条现场和 5 条联合开发验收的待验证状态。
