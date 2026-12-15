# Neuralife 手功能训练 G1 · 2026-12-15

## 交付与启动

Windows x64 独立版本在项目根目录 BuildOutput/Win64/Neuralife.exe。直接打开，或完整解压 BuildOutput/Neuralife-Glove-G1-Desktop-x64.zip 后启动。保留 Neuralife_Data、MonoBleedingEdge、Samples、程序依赖和 Elena-hand-attribution.txt。压缩包大小 33,634,096 字节。SHA-256 为 81FEAE6FC2A24D3E0B7D20F733A881275F6D715356144537EAB4FD1B9BAAE846。录屏在 BuildOutput/Neuralife-G1-Experience.mp4。源码增量包 BuildOutput/Neuralife-Glove-G1.bundle 依赖下述基线。

1. 保留右手、握球训练、手动模拟，点「开始训练」。手张开后按住空格或蓝色按钮。等提示变为「请松开」再放开，等「保持张开」完成。重复至 3/3 自动结算。移出按钮或窗口失焦会终止按住，失焦会暂停。
2. 点「再次训练」和「开始训练」。按住空格，圆环走到一半时点「模拟断线」，松开空格，等待 4 秒后点「恢复模拟输入」。本次保持应作废。点「结束并查看结果」，应为 0 次、1 次中断。
3. 点「导出记录」，默认在桌面 Neuralife-Exports 下按时间和匿名编号保存。点「回放本次」，可暂停、重播。历史回放按新到旧查看。合成样例依次是达标、中断后再成功、半握、逐指、拇食指、持杯和双侧。
4. 在准备页点击任务名循环切换。单指可用数字 1–5 控制拇指至小指，按住空格控制当前目标。拇食指可同时按 1 和 2，或按空格。持杯按空格轻握，X 测试过度握合。双手用空格与左 Shift 分别控制所选侧与另一侧。握合和放松都要持续到提示改变。
5. 输入方式可切换手动、标准示范、自由波形和镜像目标。V 切换观察视角，F2 查看数据。准备页点「数据与标定」，松开手，点「采集张开」，待提示后点「采集握合」并按住空格，稳定约 1 秒。工作区下方可进入评估。结果页可保存基线，第二轮同条件下点「前后对比」后导出 comparison.csv。
6. 在模拟准备页点「数据与标定」→「多源事件」。切换模拟回执和撤销，查看同一请求的事件顺序。点「导出事件表」写入下述目录的 sync-demo.csv。测试使用合成事件，设备写入为零。
7. 会话自动保存于 %USERPROFILE%\AppData\LocalLow\DefaultCompany\Game04-VirtualHand\PracticeG1。切换导出位置至本地后，在同级 Neuralife-Exports 查找。退出可用 Alt+F4。

## 版本

UnityGame-for-BCI 的隔离分支 codex/glove-firstpass-20261215 基于 agent/glm-glove-rehab-20261214 的 19c22f9d5dd510b6599229ee383f93dba6ccb503，包含 964f08bd。核对过下载目录增量与完整工程，保留原 .meta 和后续修正。没有修改原工作树、合并、推送或设置自动化。Player 源码为 f8ae36289ebd432c8c68bcd02de996f8bbdf5fbe，后续仅归档证据和说明。Unity 2022.3.62f3c1，Windows Standalone x64。构建入口 Neuralife / Rehab Glove / Build Windows Demo 依次重建三景并显式传给 BuildPipeline，不改变全项目渲染管线或启动场景列表。

| 提交 | 内容 |
|---|---|
| 110da7e6 | 拆分观测、显示、许可和镜像，修复模拟时钟、有效性、指标和旧判定 |
| ee591169 | 修复独立抓握实验绑定，隔离闲置道具，修正骰子与笔的初始冲突与运动判定 |
| 95cdba33 | 中文三场景、会话、采集回放、表面采样、五类任务、只读契约、合成记录和构建 |
| 8be8f7c2 | 限制物理执行器自动发现范围，补跨场景反例 |
| 01eb60e5 | 重建最终三景，收紧独立程序验收退出条件，缩短诊断栏标题 |
| 9b2c6dec | 独立骰子和笔只保留刚体，移除多余的 Host 目标注册，校正骰点位置 |
| f8ae3628 | 保存本次最终构建生成的三张 .unity 场景 |

## 验证记录

### 从解压目录复跑

Windows x64，Unity 2022.3.62f3c1，Direct3D 11，RTX 4060。三场景构建成功。build-final.txt 记录版本、包和录屏 SHA-256。解压后的 209 个文件逐项和打包目录对照，七套样例共 28 个文件另与仓库对照。正常启动无命令行参数，不自动训练。复核在同一台电脑，用 -gloveReview 指定隔离目录，PracticeReview 经过 UGUI 的按钮点击和按住、松开事件进入实际会话逻辑。标定的握合用模拟按住值。测试没有直接写计数，没有让同事盲测，也未测试系统鼠标命中率或外接设备。退出码均为 0。

| 最终包 | 正常轮 | 保持中断线约 4 秒后结束 | 训练时帧间隔 p50 / p95 / 最大 | 超过 20 ms | 采样托管堆峰值 |
|---|---|---|---|---|---|
| Demo720，1280×720，含录屏 | 11.806 s，690 行，计 3，回放 3 | 354 行，102 有效，计 0，中断 1，回放 0 | 16.67 / 17.38 / 80.14 ms | 19 / 711 | 5,148,672 字节 |
| Demo1080，1920×1080 | 11.870 s，695 行，计 3，回放 3 | 357 行，105 有效，计 0，中断 1，回放 0 | 16.67 / 16.67 / 75.79 ms | 11 / 714 | 5,566,464 字节 |

* run.txt 记录实际阶段，exports.txt 核对四次会话的 16 份导出文件和自动保存原件，哈希相同。Demo720/Neuralife-Exports/20261215_025753_491_753908/events.csv 中 0.724 s 进入保持，1.238 s 断开，5.485 s 再次进入接近阶段，结束为 0。断线期保留上一次显示并标明没有新观测。断线丢弃的是进行中的保持。
* DemoTasks 在最终包重新标定，五项任务各完成一个手动模式循环，标准示范两次各 3/3，comparison.csv 五指原始幅度差均为 0。模拟事件表 sync-demo.csv 和内置样例暂停回放见同目录截图。Checks 和 FocusOK 属于上次构建。Checks 在确认张开时暂停并重置，计数保持 0，见 focus-interruption.csv。重新保持窗口焦点后 FocusOK 正常，最终包再次确认。
* 帧时为正常三轮期间 Unity 的 unscaledDeltaTime，内含抓图、PNG 编码和文件操作。每 30 帧读取一次 GC.GetTotalMemory。帧与业务采样的时间窗和去重不同。两种分辨率的采集负载也不同。尖峰仍可见，未单独做 GPU 归因，不代表端到端延迟或头显性能。视频为实际 720p 窗口逐帧采集，按时间戳编码为 H.264、10 fps、402 帧、40.2 秒，无声，仅覆盖主流程、导出、回放和中断。
* stress.txt 为编辑器加速压测，60 Hz × 30 分钟等量输入，108,000 行，计分及写盘合计 1,895 ms。按行数核验缺行 0，起始托管堆 415,600,640 字节，每 300 行采样峰值 486,133,760 字节。该数含编辑器，无法代替进程总峰值或 30 分钟真实采集掉帧指标。用不可写路径及尾部损坏样本验证拒绝与报错。文件损坏不自动补写，仍需断电和跨机验证。

### 视觉复查

[原机位](before.png) 与 [改后同机位](after-same-camera.png) 为 1280×720 的三维相机渲染，位置 (0, .18, −.45) m，俯角 12°，纵向视角 60°，不含屏幕 UI。原场景天空背景、手臂裁切，操作目标难以定位。改后让掌心朝向观察者，桌面、软球、阴影和手型引导集中在操作区。调整球与掌托的间距、不同物体的显示行程、诊断栏文字后再次检查。两侧张开时掌面采样间距均为 0.525 mm，每侧每种道具扫 21 个姿态，软球、拇食指小球、杯的最小采样距离分别为 +0.392、+0.503、+0.926 mm。正值只说明这些采样未发现互穿，仍可见部分指头与球之间的间隙。无法据此证明任意单指组合无穿透或存在真实指腹压力。

[张开](Demo720/open.png) · [握合](Demo720/close.png) · [保持](Demo720/hold.png) · [侧视](Demo720/side.png) · [释放](Demo720/release.png) · [第一人称](Demo720/first.png) · [断线](Demo720/disconnect.png) · [结算](Demo1080/result.png) · [回放](Demo720/playback.png)。包含界面的原始 PNG 在 Demo720 和 Demo1080。所查中文提示、输入来源、计数与主要按钮可读。五种任务见 DemoTasks/task0.png 至 task4.png。侧面能看清球和掌托，不宣称五指全部触球。

### 测试与修复过程

| 环境和证据 | 结果与处理 |
|---|---|
| 源码与基线 baseline.xml、before.xml | 核查旧分支、历史报告、三景入口与生成器、模拟时钟、交互、路由、辅助记录、来源、评估、XR 及构建。基线筛选 EditMode 147/147，另取改前画面 1/1。历史 107 项仅供参考 |
| signals.xml → finalEdit.xml | 早期 145/147，检查了等位移分段与许可语义。将相同位移的预期明确为 .5，许可和实际助力分别断言。增加无变化标定、整拳冒充单指、过期双侧帧、重算、速率、采集路径等反例。手套及相关已有手部筛选最终 170/170 |
| playFinal.xml → restored.xml → overlap.xml | 首次集成 13/25。抓握实验已保存场景缺少六项绑定，补齐场景与生成器后 16/17。仍单独重现 FinePinch 失败。在物理步 72 附近，方块向球移动。查到新增骰子和笔与原道具初始重叠，隔离闲置道具 |
| isolated.xml、dice*.xml、operator.xml | 隔离后 6/7，旧骰子之前可因初始飞脱而误得分。改用操作者触发的物理冲量，检查相对旋转及目标 3 点朝上，笔检查沿轴移动 60 mm，去掉全局释放。独立刚体实验没有获得手套物权 |
| finalPlay.xml → sceneScope.xml → allPlay.xml | 集成 21/28，自动发现将其他场景和停用对象错误纳入绑定。PhysicalGraspExecutor.Initialize 限定当前所属场景有效对象，保留校验并加反例。定向 12/12，整组 29/29，随后核对编辑器的对象数约束 |
| r19edit.xml → r19verified.xml、endPlay.xml | 34/35 的失败是场景含 5 个抓取配置，原断言要求 3。移除骰子、笔额外注册，保留原断言，35/35。最终三景重建后重测受影响的入口、蒙皮、只读、物理、捏取与手内操作 15/15。不同轮次有重叠，未加总或声称全仓测试 |

独立 PhysicalGraspLab 的 [捏取](Grasp/01-pinch.png)、[移动](Grasp/02-move.png)、[释放](Grasp/03-drop.png)、[落稳](Grasp/04-settled.png) 与 [交接](Grasp/handover-3-receiver_contact.png) 用于核对已有虚拟手。Grasp/FinePinch.contacts.ndjson 为仿真几何接触及授权，左手拇食指，GraspAcquired 后 GraspReleased。FinePinch.executor.ndjson 按 event_type=physics_step 统计 324 步 Pinch，0 步 Power。FinePinch.ndjson 按 object_id=101 核对直径 36 mm 球，搬移 188 步为左手 Pinch，球心初高 18.04 mm，搬移球心高度 67.8–73.8 mm，横移 94 mm，末高 18 mm、无物权。这是 Unity 预设回放和软关节约束，不能代替手套接触实测。

## 技术说明与数据字典

### 入口与控制权

* 三景都在 Assets/VirtualHand/Experiments/RehabGlove/。NeuralifeRehabTrainingLab.unity 为 Player 首景。NeuralifeGloveLab.unity 默认展开数据与标定，NeuralifeHandAssessmentLab.unity 默认打开评估工作区。三者共用同一套准备、计时、结算和历史界面。在独立程序准备页点“数据与标定”下方的训练、标定或评估切换。编辑器若未将它们加入 Build Settings，直接打开对应 .unity。
* 原来训练依赖 ResetTask，评估在 Awake 提前起算。现在 GloveHud.Start 建立会话，Begin 由按钮启动，GloveTrainingController.Begin 创建 ExerciseSession。准备页可预览并采标定样本，不计入正式样本。只有在 Live 时才调用 TickAssessment 及 rawMetrics.Observe。暂停终止本次保持并冻结用时，重新张开才能继续。断线期间墙钟仍走，中断不增加有效动作。完成、手动结束、重置各有结束标记。
* 手套三景由 GloveRehabRuntime.Tick 轮询，左右 Elena 各由一条 HandRigDriver.SetControls 通道写入。停用旧 Update 驱动与自动意图模块，腕由 PracticeStage 按左右侧布置，不从弯曲信号推腕姿态。V 循环训练、侧面和桌面第一人称机位。使用现有 ElenaSkinContactSampler 与 GraspGeometryTarget 的表面投影显示最近间距，采样约 10 Hz，姿态不变跳过。手型参照只在设置时烘焙。球半径随动作由 36 减至 32 mm，球心在腕局部掌托范围内变化。小球半径 14 mm。水杯沿用双手任务的圆柱形语义，按当前掌宽制作 56 × 96 mm 杯体、杯沿与握纹。均为姿态练习，不发 Attach 或 Release，不作为真实接触、物权、握力、可移动物体或患者表现的证据。
* PhysicalGraspLab 的独立回归仍用 Host、Router、接触检测及 PhysicalGraspExecutor。双臂手动控制和交接保留在原场景，没有把实验场景装进手套包。不能把该场景的 Pinch 算作手套测量。

### 算法和口径

| 项 | 计算与边界 | 可复查证据 |
|---|---|---|
| 样本 | 左右按样本时间各自去重。缺帧不外推，超过 300 ms 作废，首帧不补时间。断开清理该侧状态，允许新连接从低序号恢复。双侧各取未消费的新样本，时差不超过 50 ms，仅累计两份相邻时间差的较小者 | GloveSignals.cs、ExerciseSession.cs、IndependentClocksAndStaleHold、ReadOnlyContract |
| 标定与滤波 | 每手、来源、佩戴条件、单位、版本分别管理五指张开和闭合端点。至少 15 帧和 0.65 s、单指波动不超过 .04、采集间隙不超过 .15 s、每指跨度至少 .25。界面附加张开 ≤.35、握合 ≥.55。指数平滑系数为 1−(1−α)^(60Δt)，再按端点归一并限幅，可选按秒限制变化速度 | fit-Left.json、fit-Right.json、CalibrationAndControlOrdering、LimiterResetsOnlyDisconnectedSide |
| 5→20 | 每指用 0、中点、1 分段线性插值。近节上限拇指 .55、其余 .70，中节用 SmoothStep 至 .58 或 .83，末节乘 .68。拇指对掌从 .5 到 .88，余指侧展随屈曲收拢。GloveRehabRuntime.PoseChannels 额外按物体限制显示行程，不改观测或得分。关节均为估算，五个传感量无法唯一求解二十个独立角 | mapping.csv、mapping.txt、GloveToChannels.Map 固定比例对照。60 Hz 同轨迹食指 PIP 稳态平均绝对相邻差 .010818 → .010140，阶跃至 .50 两者均 1 帧，非法数组 0/0。仅限该合成输入 |
| 握放 | 确认张开后均值 ≥.60 持续 1 s，≤.35 再持续 1 s 才加 1。目标 3。30/60/90 Hz 各计 3。握住不松、短握、半握、抖动不能替代完整循环 | StandardCycles、RejectInvalidSequences、Samples/success 与 partial |
| 单指和协同 | 单指依次拇至小，目标 ≥.55，其余 ≤.20，全部 ≤.25 确认释放。事件表 completed 为已完成指序。拇食指均 ≥.55 且其余 <.30，两指均 ≤.25 为释放。整拳无效。没有传感器空间真值时只记协同弯曲 | Samples/finger、coordination |
| 杯和双侧 | 持杯均值 .45–.85，短时离开不增加保持，超过 .30 s 失效，每次都要求松开。双侧均过握合阈值且幅度差 ≤.15，双侧同时张开后才计数。镜像不能生成第二份观测 | CupGrace、Samples/cup、pair |
| 活动与独立性 | 每指原始幅度为 max−min。仅合格指对算 1−绝对皮尔逊相关的均值，任一方差 <1e−7 排除。静止、无样本或孤立变化导致无有效指对时显示原因，不填满分。该指数对整手同步接近 0，不能解释为能力诊断 | UnknownIsNotZero、result.json、comparison.csv |
| 参与和对比 | 辅助标签分段累加相邻绝对位移，不再次乘时间。等幅两段互换 30/90 Hz 后均为 .50±.01。软件许可、收到回执、实际运动分列。结算不报告主动参与率。保存基线后比较手侧、来源、模式、任务、单位、佩戴、标定与辅助条件，差值为同基准的后测幅度减前测 | EqualDisplacement、DemoTasks/comparison.png |

### 文件

* PracticeG1 下以 UTC 时间和随机后缀建立会话。session.json 含 id、G1、来源、佩戴、手侧、任务、参数、滤波和标定快照。手侧 1 左、2 右。任务 0–4 依次为球、单指、拇食指、杯、双侧。输入 0–4 依次为手动、标准、波形、镜像、只读适配。
* frames.csv 每次轮询一行，seconds 为去掉暂停的会话秒。reason / phase / reps 为该行决策、动作阶段、完成数。left/right 的 Source、Received 为源与接收时间秒，Seq 为序号，Mask 的低五位按拇指至小指，有效全通道为 31。rawL/R 为原始值，filteredL/R 为处理后的观测，displayL/R 为显示驱动的五指量，channelsL/R 为实际发送到驱动器的 20 个归一化值。向量用竖线分隔。缺测为空，显示保留上帧，纯算法样例无骨骼列。origin、role、sourceId、mirrorTarget 分离来源、角色、源标识及镜像目标。permit 是软件许可，ack、motion 没有依据时为 unknown。displayTime 为 Unity 记录时刻的本机运行秒，不能表示头显发光时间或端到端延时。
* events.csv 记录开始、原因或阶段发生变化、暂停、结束。result.json 经 .part 写完再更名，含动作数、中断、用时、有效样本、总行数、原始幅度、有效指对、排除理由及匹配键。缺少结果或重算不符时报错。回放按 seconds 流式重算处理后观测，逐行校验阶段和计数，结尾核对行数、次数、中断数。未重新标定原始输入，不把显示姿态回写到设备。可按时间从新到旧浏览本机历史。导出为副本，换目录后可以重试。
* Samples 下七套合成 CSV 及 JSON 在测试中各复算三遍。success 3、disconnect 1、partial 0、finger 5、coordination 3、cup 3、pair 3。disconnect 在 0.9–4.9 s 中断，成功来自重连后另一轮。Demo720 中的中断用例在重连后直接结束，预期 0 次。比较表按原始五指输出。多源面板的 sync-demo.csv 与会话文件分开。

## 接入边界

| 来源 | 当前输入和可用功能 | 需要补齐 |
|---|---|---|
| 桌面 | 中文 Windows，UGUI 与系统中文字体。键盘、屏幕按钮、标准示范、自由波形、镜像目标、记录回放。镜像显示不产生另一侧样本 | 同事独立试用，验证 Windows DPI、其他屏幕比例和真实按键习惯 |
| 希润 ZRH300 | 项目内未找到可核证的厂商 SDK、通信协议、脱敏原始帧或导出格式。ReadOnlyGlove 接受已解码的单侧或双侧五指归一化帧，未开放实机入口 | 取得授权样本、设备型号及固件、左右通道、单位、量程、采样时钟、序号规则、异常码，与厂家程序同录对照 |
| BCI / EMG | ObservationTimeline.Receive 接收已授权调用方的标量与原始时钟，独立合成示例演示许可、重复、取消、回执与过期，无发送接口 | 未提供真实信号文件、采样率、触发器和时钟偏移依据，无法评估分类准确度或跨设备时延 |
| PICO | 仅桌面运行。项目有 XR Management 4.4.1、OpenXR 1.11.0。Assets/XR/XRGeneralSettingsPerBuildTarget.asset 的 Keys 和 Values 为空，未发现可用加载器绑定与 XR Hands 包。无头显跟踪样本 | 用实际目标机型配置 Android 加载器、手追踪与坐标参考。验证佩戴侧和跟踪丢失、空间 UI、双目遮挡、帧时、掉帧、发光延时。未构建 APK |

只读接入点为 GloveHud.UseReadOnly。主线程在准备页传入 ReadOnlyGlove 和佩戴条件。适配层须先完成单位解码、时钟同步与数据授权。Connect 仅打开本地队列。Submit 校验 SourceId、Measured、Hand、正序号、TimeS、ReceivedS、normalized、ValidMask=31、非镜像、五个有限的 0–1 值。左右各保留最新待取帧并计 Overwrites。源时间与接收时间须换算至同一 Unity 非缩放秒轴，原设备时钟应由上游另存。连接丢失不切模拟。ReadOnlyContract 是合成契约注入测试，测试文件隔离在 BuildOutput/EditorChecks，不能导作真实样本。

取得事件型资料时只开放阶段还原。仅有整手量时关闭逐指成绩。训练后文件须先完成字段校验和离线对照。以上三种都不能直接复制成五指测量。只有已验证五通道才允许接入当前只读契约。姿态估算不能填补缺失测量。意图、肌电、软件许可、设备回执、运动观测、界面更新分别记录，共同时钟偏移为空时 age 留空。无真实设备写入、气泵操作或人体试验。

原工程 VirtualHandHost 负责授权，HandInputRouter 负责路由，XRHandsPoseProvider 依赖 XR 关节帧，FirstPersonWrist 负责腕位姿。桌面手套场景将它们与独立输入隔离，只由手套链向 HandRigDriver 写手指。接头显应明确每侧唯一的腕源与五指源，禁止同时启用两套姿态写入器。

## G01–G14 交付判定

桌面软件按本轮材料独立裁定，硬件、盲测和接续依赖单列。每项的下一步、未验证条件及对应文件见 [接续状态](../Hourly/STATUS.md)。

| 项目 | 状态 | 实际范围 | 证据 |
|---|---|---|---|
| G01 | 已验收 | 三入口共用开始、暂停、继续、重置、单次结算，失焦清输入 | endPlay.xml 的 GloveExperienceTests，Demo720/open.png |
| G02 | 已验收 | 新鲜样本计时，握放各 1 秒，默认 3 轮 | finalEdit.xml 的 StandardCycles，Samples/success |
| G03 | 已验收 | 分离观测、估算、镜像、设备许可，断线保持作废 | Demo720/Neuralife-Exports、IndependentClocksAndStaleHold、ReadOnlyContract |
| G04 | 已验收 | Elena 左右手、三视角、轮廓、球形变及近表面提示 | before.png、after-same-camera.png、Demo720/side.png、run.txt |
| G05 | 已验收 | 中文自适应准备、训练、结算与标定 | Demo720、Demo1080 |
| G06 | 已验收 | 分流记录、事件、两种导出位置、历史及原时轴复算 | Samples、stress.txt、exports.txt |
| G07 | 已验收 | Windows 独立包、全新解压、按钮验收 | build-final.txt、run.txt、Demo720/result.png |
| G08 | 已验收 | 双侧五指稳定采集、重载、分段映射、诊断曲线 | fit-Left.json、fit-Right.json、mapping.csv、DemoTasks/calibration.png |
| G09 | 已验收 | 修正零方差与采样率偏差、有效指对、基线排除和对比 | comparison.csv、DemoTasks/comparison.png、finalEdit.xml |
| G10 单指 | 已验收 | 指定单指、显示跟随、按顺序释放计次 | Samples/finger、DemoTasks/task1.png、run.txt |
| G10 拇食指 | 已验收 | 只记拇食指协同，显示虚拟间距 | Samples/coordination、DemoTasks/task2.png、endPlay.xml 的 MeshProbe |
| G10 杯 | 已验收 | 固定持杯、有宽限的握持与释放 | Samples/cup、DemoTasks/task3.png、CupGrace |
| G10 双侧 | 已验收 | 双侧独立输入、误差显示与镜像拒绝 | Samples/pair、DemoTasks/task4.png、IndependentClocksAndStaleHold |
| G11 | 外部阻塞 | 已实现归一化五指只读接口及注入、断线、拒收测试 | endPlay.xml、ReadOnlySource、FINAL.md 接入边界 |
| G12 | 外部阻塞 | 软件演示与 CSV 已验，重复、超时、撤销、回执无运动 | timeline.csv、sync-demo.csv、DemoTasks/events.png |
| G13 | 待验证 | 已验证桌面腕源隔离、皮肤距离、第三方手模型、帧时 | endPlay.xml、run.txt、Demo720/first.png |
| G14 | 待验证 | 完成代码、本机集成回归、独立包复跑、文档及录屏 | FINAL.md、finalEdit.xml、endPlay.xml、build-final.txt |

### 最终审查

可交付给内部同事做桌面模拟教学、开发联调和记录回放。重复动作计数、失联作废、分侧标定和导出重算有独立依据。低维到高维的估算仍缺关节角真值。腕部固定，球和杯按预设局部关系显示，皮肤距离没有接管任务计分。真实移动抓取应先有独立腕位姿和同一物体两侧接触，再通过 Host 授权跟踪物权、离桌高度、稳定搬移与释放。当前不能据画面推断真实捏力、主动贡献、临床效果或双侧实测。

下一轮优先验收经授权的 ZRH300 只读记录，和厂家软件核对时间、单位与侧别。可并行安排一位未读源码的同事在第二台电脑按首节操作。记录首次停顿、误按、中断理解和回放结果。无需启动定时任务。
