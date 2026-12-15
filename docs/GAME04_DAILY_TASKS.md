# Game04 双手生活任务

打开 Unity 菜单 `Neuralife / Daily Tasks / Open Lab`。独立场景 `Assets/VirtualHand/Experiments/BareHandFreedom/DailyTaskLab.unity` 沿用已发布的双臂、跟踪空间和头显相机。原 `BareHandDualArmsLab` 和 `InHandManipulationLab` 保留原用途。新场景在运行时构造桌面与道具。要重新生成场景，使用 `Neuralife.VirtualHand.Editor.DailyTaskBuilder.Generate`。

## 操作

- 启动后水平面朝工作台，双手放在头显能看到的位置。用头部正前方对准面板按钮并停留 1.3 秒切换。当前按钮高亮，黄色进度条提示选择。重置会重新定位桌面并释放原物体。编辑器支持数字键 1 到 5 和 R。
- 面板分别指示左右手输入、单手或双手抓取、当前步骤。先确认跟踪，再从分离状态接近标出的抓取区域。失追会撤销相应手的授权。重新张手离开物体后再试。物体滑落或出现约束故障时重置。
- 默认 LIVE 需要支持 XR Hands 的 OpenXR 运行时。编辑器无设备时可在 Daily Tasks 物体的 Replay Path 指定原始双手 JSONL，文件按帧成对排列，左手在前。每条需有 frame、time、side、head、26 个 valid 与 tracked。保留原文件。回放结束会释放约束并冻结道具，重新进入 Play 可再次回放。
- 在 Unity 菜单选择 `Neuralife / Daily Tasks / Build PICO APK`，生成 ARM64 测试包 `com.neuralife.dailyhands`。项目需要 Android Build Support 和项目清单中的 PICO OpenXR SDK。默认文件在 `Builds/BareHandFreedom/PICO/DailyHands.apk`。包名与原双臂测试分开。

## 各任务独立判定

| 任务 | 首次操作和完成条件 | 主要负例 |
| --- | --- | --- |
| 1 套笔帽 | 一手握笔，另一手拇指与食指捏帽环。轴夹角 ≤10°，两端侧偏 ≤4 mm，沿轴从孔外推进 ≥20 mm。松开帽后保持卡合 0.35 秒。重新捏住可继续拔出。重置轮换 3 个初始姿态。 | 侧撞、初始重叠、失追、插入大跳变 |
| 2 旋瓶盖 | 稳定瓶身，旋转橙色瓶盖。每圈对应 16 mm 轴向位移，累计 270° 后需实测位置到位，再提离并放稳。 | 仅旋瓶身、整瓶同转、换握首帧、倒转 |
| 3 倒牛奶 | 双手各握一物，保持杯口朝上，瓶口对准后倾斜。有效接收达到 120 mL 后回正，放稳并松手。 | 倒空、杯外、溢出或倾覆分别记账 |
| 4 切土豆 | 稳定土豆，在两道预设槽内依次用虚拟压切器完成连续行程。每次释放一块带刚体的切片，最后放回压切器。 | 单点碰触、姿态不稳、跨帧跳跃、指尖进入操作区 |
| 5 端托盘 | 两个把手独立授权，共同连接一块托盘。双手在起点抬起至少 4 cm，平稳搬运到绿框，放稳后分别松手。 | 单手失追、倾斜、负载滑出、未到目标先松手 |

数值用于交互工程测试。倒奶使用重力射线与体积收支，切片使用预生成的凸网格和两条引导槽。托盘通过连接把手传力，保留同一可抓物体只由一只手拥有的约束。

## 输入、蒙皮与物理

1. `DailyInput` 实现 `ITrackedJointEpochSource`。LIVE 与 REPLAY 共享 XRHandsPoseProvider、HandInputRouter 和 VirtualHandHost。仅实时源声明为设备。单手缺关节时撤销该侧，重复时间戳不能当新证据。
2. 路由在 HandRigDriver 接收 20 通道控制。新场景让已接受的 26 关节直接驱动 BareHandDualArmRig，避免再写一次手指骨骼。采样器按优势权重从当前蒙皮提取指端顶点，逐一对已登记的抓取面求最近点。接触进入要求顶点到达表面，退出间隙 4 mm，经现有状态机防抖。笔帽只允许拇指和食指。接触是模型推断，未测量真实力。
3. 只有 Host 接受的指尖事件进入 BimanualGraspCoordinator。GraspConstraintCommandMapper 发出授权约束。手腕驱动掌锚点，至少两个接触指可改变掌内位置，至少三个指可改变掌内姿态。PhysicalGraspExecutor 在固定步执行最新有效目标。R19 的重力补偿与忽略支撑碰撞仅保留在原实验。
4. 离线回放按输入顺序每次读取一对，用相邻时间差控制下一渲染帧的模拟间隔，限制为 1–150 ms。物理步使用项目的 20 ms 设置。一次物理步之间可能有多个输入更新，记录按物理步输出，不能从记录行数反推原始采样数。回放不保证跨平台逐位一致。
5. 在对象 Inspector 启用 Record Metrics 可写入应用私有文件夹。Android 启动参数 `--ei dailyTask 0` 至 `4` 选择任务，`--ez dailyMetrics true` 开启日志。离线模式另加 `--ez dailyReplay true` 并在应用持久数据目录提供 `hand-contact.jsonl`。默认关闭写入。没有有效回放时禁止切到设备输入。
6. JSONL 记录来源、物理步、阶段、成功标记、任务测量值、各侧 revision 与输入时间、确认掩码和掌内目标响应，以及主/附属刚体位姿、速度、所有者、滑移量和松手状态。gripGapM 按拇指到小指排列，20 mm 为未命中哨兵，0 表示接触或进入内部，不能用作穿透深度。切换或失追不算主动松手。

## 抓取锚点和已知限制

DailyWorld 启用 PhysicalGraspExecutor.SpawnAnchorAtGripPose。创建带插值的运动学刚体前，先把锚点设置在物体当前姿态。这样第一个物理步不会从世界原点突然移动到指尖。对照试验使用原笔帽碰撞体、关闭重力并固定手势。旧逻辑下第一个物理步出现 86.54° 旋转误差，随后丢失拇指接触。新逻辑要求静止位移小于 1 mm、角度偏差小于 1°，再输入 15 mm 手腕上移并确认笔帽跟随，最后分开双指检查主动松手。

原 R19 自由空间回放使用原有初始化方式。直接把新锚点扩展到所有旧场景时，球体旋转、向外拨球、换握以及原搬运场景的自动验收出现退化。后续需要重新校准旧输入的初始抓取姿态，并检查第一步的非手指驱动位移。请分别看待 R19 的模拟回归和新桌面任务的物理证据。

## 验证

在 Test Runner 的 EditMode 选择 DailyTaskTests、PrecisionTaskTests、KitchenTaskTests、TrayTaskTests、BareHandFreedomTests、HandMappingTests、HandContactReplayTests 和 R19。PlayMode 选择 `Neuralife.VirtualHand.PlayTests.R19`，结束后可执行仓库中的 `evidence/R19-stage2/verify_stage2_traces.ps1`。R19 测试会重写该目录下的运行轨迹，提交前区分本轮证据与历史基线。

依赖外部录制的测试需在启动 Unity 前设置 `NEURALIFE_CONTACT_REPLAY` 为原始双手文件绝对路径、`NEURALIFE_CONTACT_REPORT` 为可写 CSV 路径。设置 `NEURALIFE_CONTACT_ASSERT_CLEAR=1` 启用原蒙皮相交断言。设置 `NEURALIFE_DAILY_COMPLETE=1` 逐帧检查本轮双侧完整的录制。若原始流包含失追，双侧烘焙次数应按有效帧另行核验。可选 `NEURALIFE_DAILY_OUTPUT` 是截图库文件名前缀，测试会调整编辑器观察角以便在同一画面检查面板和桌面。

原录制用来验证输入和蒙皮。固定手势、增加测试接触面或驱动手腕的夹具使用合成输入，应与真实任务数据分开。PICO 验收需另行录制真人完成各动作及负例，核对接触前的空隙、持握中穿插与抖动、松手后粘连、失追后的恢复和实际帧率。
