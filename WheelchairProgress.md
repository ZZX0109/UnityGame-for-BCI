# 虚拟轮椅开发记录

## 2026-12-14 第一轮

- UnityGame-for-BCI，codex/optimize-game03 @ d8524df9d28321a6a3e2d282fb80a47ab82481fb → codex/wheelchair-indoor-20261214。对照 29fae70 的上肢蒙皮及 glTFast 依赖，首轮沿用发布基线。
- Unity 2022.3.62f3c1，固定步长 0.02 s。锁定 Input System 1.8.2、XR Management 4.4.0、OpenXR 1.11.0、PICO OpenXR 3aa3e62bff41df618529eeb60ff02c29a515dafe。首次下载停滞后复用原工程同哈希 Library 包缓存。未修改包清单。
- 在 Assets/Neuralife/Wheelchair/WheelchairIndoor.unity 点 Play，运行时生成灰盒。原过街关卡保留为构建首场景。轮椅场景为第二项，现有过街包不会自动进入轮椅。
- 桌面驻车时在起点用 1、2、3、4 选门宽 1.10、0.90、0.80、0.60 m。松开方向键按 Enter 授权，W/S 前后，A/D 转向，左 Shift 慢行，Space 或 Esc 驻车。左右箭头转头，Home 回正，Tab 切俯视。沿走廊直行，过门后在 z 约 4.5 m 处右转。
- 头显预览使用宿主 Neuralife → PICO XR → Play in VR。左摇杆、A 确认、Y 慢行、X 或 B 停车、右摇杆按下回正。PicoRig 挂到无 CharacterController 的车轴，不执行行人 Move。待设备验证。
- 复测时在项目根目录创建 BuildOutput/Wheelchair，Unity 测试参数为 -batchmode -force-d3d11 -runTests -testFilter Neuralife.Wheelchair.Tests，分别以 -testPlatform EditMode 和 PlayMode 运行，指定 -testResults 和 -logFile。桌面相机图不含 IMGUI。

### 已验证与下一步

- BuildOutput/Wheelchair/numbers.xml，EditMode 5 项通过。四组轮速、死区与停驶重授权。批处理写出结果后在退出阶段滞留，已单独结束此测试进程。
- BuildOutput/Wheelchair/scene.xml，PlayMode 4 项通过。实际加载场景，0.90 m 门居中通过、偏右 0.15 m 受阻并退回，0.60 m 正倒均受阻，脚踏转弯中途被细腿拦截且能反转，模拟侧看后直行。检查 seat.png 和 top.png。第一人称默认看走廊，俯视可见车与桌。
- 目前为组件和场景几何测试，未覆盖完整键盘输入、真实头显或手柄。尚无完整 T01–T06 验收。下一轮接固定步输入回放、单次连续受阻事件和驾驶日志，用同一流程验证过门、转 90°、驻车与重新授权。检查设备心跳时效（现有 stamp 为 Unity 轮询时间）、失焦恢复、初始重叠及转弯余量。继续 D5 停车判定，再接 Game04。过街回归留到 D10。

### 2026-12-14 第二轮 · 停车与记录

- 以前一轮 b6a73c5 为基础。桌面 Enter 授权，Space 明确驻车，Esc 中断。过门后在 (x,z)=(1.47,4.50) m、车头 +90° 附近按 Space。轴心误差 ≤0.10 m、航向误差 ≤10°、速度 <0.02 m/s、角速度 <2°/s 连续 25 个 20 ms 步后显示 DOCKED。重新授权或失效会取消。尚未接手部。
- 实际场景 PlayMode 专项 BuildOutput/Wheelchair/dock2.xml 两项通过。固定步注入 Replay 命令，经同一 Advance、差速与车体扫掠执行。证据在 Evidence/Wheelchair/Docking 下。95dc 开头的路线共 716 步，6.28 s 过门，8.12 s 在错误位置驻车，重新授权后转弯，13.78 s 驻车，14.26 s 记录达标，误差 1.72 mm、0.30°。14.28 s 注入失效，取消达标，保持前推未能重新授权。14b8 开头的窄门共 421 步，0.60 m 门前左扶手在 4.86 s 受阻，7.62 s 倒车退出。首测发现减速后微小前进令一次受阻分裂为三次，现对保持同向且位移不足 5 mm 的连续顶压合并，复测仅一对起止事件。
- 实时模式写到 Application.persistentDataPath/Wheelchair/试次ID，首次授权请求或驻车开始，退出场景结束。t_us 为固定步开始时刻，位姿为该步执行后世界坐标，yaw_deg 右转为正，角速率 rad/s 左转为正，轮角为累计 rad。age_s 是 Unity 采样年龄。没有设置 NEURALIFE_BUILD_SHA 时 build_sha 为 unknown。样本仅为模拟。首次测试 CSV 共享读冲突已修正。
- 下一轮实现从已导出 CSV 在桌面逐步回放和轨迹事件比对，防止实时与回放串写。补输入失效、驻车时视角校准以及启动时重叠反例，检查真机条件。PICO、手动全路线、取杯、旧关卡回归待测。

### 2026-12-14 第三轮 · 桌面 CSV 回放

- 在 WheelchairIndoor 场景选同名根节点，Inspector 的 Replay Folder 填 Evidence/Wheelchair/Docking/95dccf72f41945d4b32753e5faf39f1c 后 Play，或填 Evidence/Wheelchair/Docking/14b8184b2b334eedb38edf1524b1310b 看窄门退车。Tab 切视角，Esc、Space 或失焦取消。退 Play 清空字段可恢复手动。第一条样例在成功后特意模拟失追，最终撤销驻车达标。
- 加载前核对试次来源、场景及车体配置、固定步长、时间序列。以原始命令重新走差速与碰撞流程，不直接写入归档位姿。回放有独立试次号和 replay_of，禁止实时命令写入同一试次。仅适配当前 indoor-2 导出格式。
- BuildOutput/Wheelchair/csv.xml 两个 PlayMode 用例均通过。实载场景后用 StepReplay 驱动，716 + 421 = 1137 步、12 + 4 = 16 条事件逐行对照，除试次 ID 外与归档一致。包括终点坐标与航向，按 CSV 记录精度差值为零。测试同时验证拒绝插入实时控制和末尾多步。尚未验证 Inspector 手动启动或 PICO 回放，T11 待真机。
- 下一轮补实时输入中断与恢复、校准视角和起点重叠测试，检查桌边可达性，准备 D6 坐姿适配。未推送本轮代码。

### 六轮坐姿样板 · 优先核对上肢空间
- Design/Wheelchair/SeatedStudy.blend 和 FBX 为本地原创布局，Blender 5.2.3，layout.py 重建。参考 https://hub.permobil.com/hubfs/EMEA%20Travel%20Campaign_June%202022/Permobil%20M3%20Corpus_Wheelchair%20Specification.pdf 的外廓。长宽高 1016×680×1150 mm，三角面 30072，6 材质。工程假设为座高 490 mm、扶手高 720 mm、摇杆顶高 812 mm。Fit.png 仅为前臂手掌体积参考，不含真实骨骼。无第三方模型内容。
- Tijerín Art Studio https://sketchfab.com/3d-models/compact-electric-wheelchair-rigg-100-free-1a0023c0c80e4fee9e8a75d2ce04d50d 元数据 CC BY 4.0，下载接口 401，待取得原包检查机械绑定。下一步优先在独立 Unity 预览中核对 FBX 轴向、座椅锚点和 Game04 双臂支撑。旧碰撞长度 1100 mm，保留原回放基线，勿直接换皮。后续分别评估脚轮扫掠、摇杆、LOD 和 PICO。手推圈另阶段。

### 六轮车与 Game04 双腕驾驶预览

- 用户确认只接手腕手掌。Runtime/SeatedDriver.cs 加载 RehabChair 和 ElenaDriveHands。来源及 CC BY-SA 4.0 见 Design/Wheelchair/Elena.md。左手放松，右手为预设握姿，与摇杆在水平面同步移动，每轴最多 7 mm。无光学手、无接触授权抓取、无肩肘控制。控制面板按钮为装饰。俯视或侧看能看到腕端截面。
- Unity 菜单 Neuralife → Wheelchair → First person。Enter 授权，WASD 驾驶，Space 驻车，方向键转头及俯仰，Home 回正，Tab 切俯视。桌面眼高 1.168 m。驾驶过程中请勿开另一实例测试。
- BuildOutput/Wheelchair/driverFinal.xml 7 项通过。driving.png、vehicle.png、grip.png、turn.png 为实拍相机输出。Blender drive_fit.py 中立与八向端点检查手部和椅面、摇杆，未检出相交，最近间距左右扶手 0.19/0.29 mm，握把 0.27 mm。非全轨迹或真实动力学验证。indoor-3 调整脚踏、靠背、控制面板和后脚轮碰撞，旧 indoor-2 回放保留原碰撞。下一步独立处理取杯时的驱动切换，保留本驾驶预览，不引入完整肩肘作为驾驶依赖。PICO 仍待测。

### D7 桌面布局预检（2026-12-14 14:00）
49ddc4c 已默认鼠标对准杆帽、按住左键拖动、松手驻车，M 切键盘。manual.xml 定向测试通过。Unity PID 31916 正打开驾驶场景，未重启或更改运行代码。
运行 python Design/Wheelchair/reach_check.py BuildOutput/Wheelchair/Wheelchair/085ec49ab9f94d6789a438c8f03c6cb0 --shoulder .18 1.04 0 --reach .70。肩点和可达距离为假设。indoor-3 归档 14.26 s 驻车时，杯心 (2.10,.805,4.40)，杯垫从 z=4.60 换到 4.20 后，右肩至放置杯心距离从 730 降到 684 mm，取杯 678 mm。650 mm 反例不满足，700 mm 仅 docked 满足，远停、未稳、14.28 s 失追取消均排除。仅离线几何筛查，未测人体或接触。下一步接入驻车取杯阶段、固定桌面圆柱和显式切回驾驶，检查手臂路径及真实可达范围。PICO 待真机。

### D5 → D7 驻车信号修正（2026-12-14 15:00）
检查 49ddc4c 的 manual.xml 通过项及 edaf27e30ae642038962982cdc9dc0ca/drive.csv，松手末帧 authorized=False 但 park=False。手控松手和空格原本都会走 Interrupt 清除 park，导致停下却无法达到 Docked。改为松手保留 park 至物理采样，空格清空杆量和确认请求，失焦仍走中断。补 DriverFitTests.DrivingView 明确断言松手驻车、重新握杆取消驻车、目标位 0.5 秒稳定后达标。目标位用测试布置，非全程驾驶。
Unity 2022.3.62f3c1 Roslyn 按 Bee 响应文件独立编译 Runtime 和 PlayTests 成功，输出 BuildOutput/Wheelchair/Neuralife.Wheelchair*.dll。PID 31916 仍在驾驶预览，未另开 Unity。新增断言待退出预览后运行，旧 manual.xml 不算新验证。下一步先跑该项，再接取杯阶段。

### D7 桌面阶段切换（2026-12-14 16:00）
Unity 2022.3.62f3c1 定向 PlayMode DriverFitTests.DrivingView 通过，见 BuildOutput/Wheelchair/tableGate.xml 和 tableGate.log。覆盖手控松手驻车、重新握杆取消、目标位稳定 0.5 秒、未稳拒绝、进入后屏蔽驾驶确认与前进、退出后需重新授权。测试将车移到门后及停车位，未跑全程驾驶。未测试物理键盘空格。
桌面 DOCKED 后按 C 进入观察，C 退出。新增 table_denied/table_enter/table_exit 事件。世界固定橙色圆柱与青色垫仅作布局参照，未开启碰撞或抓取。下一步独立接入右手离杆及圆柱接触授权，验证过远和穿桌反例，再做抬放。PICO 待真机。

### 2026-12-15 · indoor-3 驾驶、观察和桌面取杯

本轮从本地 `8603e30` 继续，保留此前已实现的松手驻车与桌面切换。默认鼠标路径的问题集中在鼠标出窗、空格与中断同时发生，以及原测试没有实际从起点驶达。独立构建对应 `01a6d2bb87a9666c85e1bc11832a2254a31070b3`，Unity 2022.3.62f3c1。入口仍是 `Assets/Neuralife/Wheelchair/WheelchairIndoor.unity`，原过街场景仍排在工程构建列表第一位。

#### 在 Windows 走完一趟

1. 对准黄色摇杆顶部，近场按住左键后向前拖动，过门后右转。松手或空格主动驻车。在目标区连续满足 25 个 20 ms 物理步后显示 DOCKED。失焦、鼠标出窗和 Esc 按中断处理，中断优先，恢复后需重新握杆。
2. 门前未授权时用 1 / 2 / 3 / 4 选择 1.10 / 0.90 / 0.80 / 0.60 m。M 切换键盘，归中后按 Enter 授权，WASD 驾驶，左 Shift 慢行。方向键转视角，Home 回正，Tab 切换俯视。
3. 按 G 在关闭、头向、模拟鼠标和 OpenXR 眼动之间切换。门、停车位、摇杆、杯子的 ID 分别为 Door、Dock、Stick、Cup。只高亮和记日志，失追不代替输入、不确认、不转向。两工程共用同一版 `Assets/NeuralifeGazeInput`。合并时保留一份及其 GUID。
4. DOCKED 后按 C 离杆。车辆锁定，桌面模式下 1 / 2 / 3 将杯子放在左、中、右。指向杯子近处按住左键，E 升高 4 cm，移至杯垫，Q 降低 4 cm，松开放回。松手后按 C 退出，重新握杆才可驾驶。TableCup 用 0.70 m 可达假设、桌沿和杯垫边界判断，SeatedDriver 继续独占原 Elena 右手显示。桌面操作为运动学代理，未测量抓力、手部光学追踪或真实肩肘运动。

#### 独立构建和上机

Unity 菜单 Neuralife → Wheelchair → Build Windows，或切至 Android 后选 Build PICO APK。安卓仅包含轮椅场景，包名 `com.neuralife.wheelchair.vr`，构建号随包保存。沿用仓库 PICO OpenXR 和现有 PicoRig。Elena 许可见 [资产说明](Design/Wheelchair/Elena.md)。

- 左摇杆归中，右 A 授权，左 Y 慢行，左 X 或右 B 驻车。右摇杆按下回正视角。门前 z < 2 m、未授权、居中且无待处理命令时，按住 Y 再按 B，门宽按 0.90 → 0.80 → 0.60 → 1.10 → 0.90 m 循环。
- 未授权时右扳机切换关闭、头向、OpenXR 眼动。选择眼动时才请求权限。拒绝或失追时保留缺测。左手柄的输入系统更新时间与同一设备的摇杆值配对，拒绝无追踪、异常时刻、未来时间戳或超过 0.2 s 的旧数据。持续推杆且设备持续更新可正常驾驶。该时间表示设备更新，无法排除同一设备其他通道更新时单独摇杆轴冻结。
- 待真机冷启动并核对 0.90 m 穿门、右转、驻车和 0.60 m 受阻后倒出，保留两段日志和录屏，再补 1.10 / 0.80 m、摘戴、断连与重新授权。当前头显入口使用手柄，未开启光学手与手柄并行驾驶。桌面取杯在 Windows 使用。

#### 复算与证据

Windows 数据在 `%USERPROFILE%/AppData/LocalLow/DefaultCompany/Neuralife Wheelchair/Wheelchair/<trial_id>`，编辑器产品目录为 StreetCrossing。保留 session.json、drive.csv、events.csv，新增 timeline.csv。t_us 为物理步累计微秒，unity_time_s 为 Unity 单调秒，source_time_s 为可空的输入时间。按试次及单调时间找事件之前 150 ms 内最近的有效观察，失追、切源和空目标会切断配对。批处理加速时物理时长与真实运行时长不同，不能据此估算人的反应时间。候选一致性仅作描述，未用于辅助驾驶。

```powershell
python -B Design/Wheelchair/trial_summary.py Evidence/Wheelchair/Indoor3/40202fff363b42ef9bd1b7cf5938e282 --html route.html
python -B Design/Wheelchair/trial_summary.py Evidence/Wheelchair/Indoor3/997ebe74ca8d4e37ac45a6ddc96b97cc --json
python -B -m unittest discover -s Design/Wheelchair -p test_trial_summary.py
```

- [五次模拟场景](Evidence/Wheelchair/Indoor3/scenarios.json) 均由实际 Unity 场景注入合成输入。0.90、0.80、1.10 m 各过门并停靠一次。0.90 m 在 13.780 s 区内驻车，含首步的第 25 步于 14.260 s 达标，误差 1.72 mm、0.30°。随后取放杯子，车体全程锁定，离桌重新授权后撤销停靠。门和车位使用头向观察，杯子使用模拟鼠标。0.60 m 在 4.840 s 摇杆碰门框，倒出后无停靠。另测中断与恢复。
- 本地 BuildOutput/EW1215 下 w2-edit.xml 6/6，indoor-release.xml 23/23（含原过街 2 项和旧 indoor-2 两条 716、421 步回放），Python 3/3。两种构建通过。浏览器策略未允许本地文件预览，HTML 回放做了脚本检查，视觉布局待核。人工试次和头显试次均为 0。

#### 用驾驶指令复验存档

PlayMode 运行 `Indoor3CommandsReproduceDriveAndEvents`。以六轮车输入重新计算 726 + 446 个物理步，除试次 ID 和输入来源外逐列核对时间、指令、车体位置与方向、轮角、授权、时效及停靠误差。逐项对照驾驶事件的时间、对象与原因。桌面取物事件只在离线时间线上查看，不向驾驶回放注入姿态或抓握。另测 12° 斜向接近门框后倒出和 5 mm 桌腿挡住脚踏。四项均通过，见 `BuildOutput/EW1215/archive-new.xml`。本轮两个 PlayMode 批次共 27 项，无重复用例。

### 2026-12-15 · GitHub 复审后的交互和多目标选择

基线为 `6ea06ca8d94a5a8eb79009cdbb70937ac18d5503`，程序源码为 `f54ca1ba1c859db38023aed68cce9dc018639e0b`。使用 Unity 2022.3.62f3c1 和原场景 `Assets/Neuralife/Wheelchair/WheelchairIndoor.unity`。旧版操作请结合下列变更阅读。

#### 操杆、取杯和回放

- Windows 下先对准杆帽再按住鼠标左键，锁定按下时的投影和行程。方向键转视角不会改变相对推杆量。松手或空格驻车。出窗、杆帽不再可见、切俯视、失焦或失追会中断，需重新握杆。
- 驻车显示 DOCKED 后按 C。空手时 1 / 2 / 3 重置左中右杯位。鼠标靠近杯子按住左键，E 抬高，保持悬空移入杯垫，再按 Q 垂直下降至支撑面，松手。运动学杯子无残余速度，杯底在垫内且高度误差小于 0.1 mm 才视为落稳。回到桌面后拖动不算搬运。高处释放、过远、垫外放低或中断分别记失败。按 C 离桌后需重新授权。
- 实际杯心和侧握点均要在假定肩点的可达范围内。Inspector 的 tableReachMetres 默认为 0.70 m，属工程配置。仍由 SeatedDriver 显示原有 Elena 右手。未测指尖受力或光学手姿，未接入真实物理抓握。
- 每次 cup_attempt 的 reason 带槽位、右手、杯心世界坐标、模式、输入和臂长。旧日志没有提供的元数据保持未知。新 `table.ndjson` 单独记桌面进入、指针像素及射线、按压、保持、升降、重置和退出。同一物理步按 sequence 排序。回放向相同的取杯逻辑注入输入，重新计算动作与结果，不以录下的杯位驱动物体。旧版只有驾驶指令的记录仍能回放驾驶。
- 在 Unity 中将 replayFolder 指向下方 TableReplay 目录。也可启动 Windows 版并传 `--wheelchair-replay "试次绝对目录"`。重放结果另存并带 replay_of，Esc 取消。HTML 是事件和轨迹查看器，完整取杯指令重演请使用 Unity 或 Windows 程序。

#### 在驻车位置比较三个选择目标

1. Windows 按 C 进入桌面，空手按 T。左蓝、中黄、右粉三个目标同时出现，按提示移动鼠标并单击。方向键可以转头，Home 回正。每次再按 T 发起下一次，三次一组随机排列。C 取消或满 12 秒超时。观察、提示和点击彼此独立。桌面模拟鼠标不作为眼动，桌面相机朝向也不代表头显测量。
2. PICO 先在未授权时用右扳机切换到所需观察通道。驾驶仍由左摇杆和 A 授权。DOCKED 且居中后按住 Y 再按 A 进入桌面。右手柄瞄准，按住扳机拿杯，Y 升、X 降，松开放回。空手 Y 重置中杯，A 启动选择，扳机确认，B 取消或退出。离桌后须先松键、归中，再按 A。手柄离线或丢失追踪时中断。此路径仅构建，尚无头显操作记录。
3. `choice.ndjson` 将提示 requested 仅写入开始记录，selected 仅写入结束记录。每个 sample 独立记录头向、眼动和指针。-1 缺测，0 未命中，1 至 3 对应三个目标。腕方向使用 MouseProxy 或 RightController 代理。预测只读取确认前 500 ms 的观察，不读取答案、确认帧和之后的数据。与最终实际选择比对，是否遵从提示单列。
4. A 固定中间为阶段先验，B 使用头向，C 使用眼动，D 要求头眼腕均可用且至少两路投向同一目标。连续两次同目标才给出通道预测，失追、过期或无效样本保留弃权。分别统计全体和共同有效子集，附误选、未确认、提前量及任务时间。阶段、目标选择和抓杯是不同任务。没有真实眼动和共同有效试次时不能推断眼动增益。
5. `timeline.csv` 增加 input_age_s。用输入系统自身的时钟测读取年龄，再加事件与读取之间的 Unity 单调时间差。重复设备更新不刷新年龄。观察提前 110 ms 且设备数据实际已过去 250 ms 时可保留观察，但不能进入 150 ms 新鲜输入计数。设备更新时间不等于相机曝光时间，时钟不可比时留空。

#### 合成复现

```powershell
python -B -m unittest discover -s Design/Wheelchair -p "test_*.py"
python -B Design/Wheelchair/trial_summary.py Evidence/Wheelchair/Review1215/TableReplay --html table.html
python -B Design/Wheelchair/intent_comparison.py Evidence/Wheelchair/Review1215/ThreeTargets --json
```

- 修复前四项 Unity 反例失败。鼠标静止时改变视角产生约 0.37° 的偏航，恒定前推时产生约 0.22°。贴桌拖动被计为放置，点杯缘绕过可达限制。修复后 PlayMode 38/38，含原过街 2 项，EditMode 6/6，Python 11/11。重建合成数据的 5 项为上述用例子集，不重复计数。
- [TableReplay](Evidence/Wheelchair/Review1215/TableReplay) 从旧路线驾驶指令驶至停靠区，再注入鼠标操作。一次抓空后重新抓持、抬高、搬运、放回、离桌。Windows 无图形批处理实际重放 724 个物理步，17 个事件与原记录逐项一致。退出前车体锁定。无图形检查不评价渲染。
- [ThreeTargets](Evidence/Wheelchair/Review1215/ThreeTargets) 单独布置停靠位置，依次模拟点击左、中、右，再取消一次。三个确认均与本次随机提示不同，全部保留。没有真实眼动，共同有效样本 0。结果仅验证计分和事件链，不评价用户准确性。
- 原始本机测试证据位于 BuildOutput/EW1215 下的 controls-before.xml、review-replay.xml、review-edit.xml、chair2-data.xml、chair2-player-result.txt 和 review-report。真机仍需依次确认眼动权限、冷启动、0.90 m 驾驶、0.60 m 倒出、断联恢复、取放切换及独立选择。两个 Android 构建请顺序执行，避免共享 Gradle 进程被另一编辑器退出时停止。

## 2026-12-15 驻车物理取杯与重新握杆

`Assets/Neuralife/Wheelchair/WheelchairIndoor.unity` 在运行时直接装配取杯任务。门后右转，松开摇杆驻车，等待 DOCKED。按 C，指向杯身按住左键，等到 Joint 后按 E。看到 Lifted 时移到青色杯垫中心，Over pad 后按 Q，等 Lowered 再松手。放稳显示 placed，按 C 离桌，重新按住杆顶再拖动。按 1、2、3 可在空闲时复位杯子。G 切换观察源。头显沿用 Y+A、右扳机、Y/X、B、摇杆回中后 A。操作期间驾驶锁定，桌面手动握杆、键盘确认和回放确认分别记账。

### 复用与数据约定

- [虚拟手抓握包](Packages/com.neuralife.hand-grasp/README.md) 固定到同仓库 9fcabff9，8 份源文件和 8 个原 GUID 文件逐字节核对。轮椅使用原接触状态机、双手物权协调器、约束命令映射器和物理执行器。若未来并入带完整虚拟手的工程，只保留一份抓握运行时代码。两分支 OpenXRGaze.cs 的 SHA-256 相同，继续由 IndoorView 观察 Cup、Pad、Stick，视线不能触发抓取或授权。
- SeatedDriver 仍是手的唯一写入方。座椅版 Elena 右手是烘焙网格与 Release 形态键。ElenaGripContacts 按原始蒙皮权重定位的 40 个 UV 锚点采样实际网格，按指选最小有符号距离。原 GraspGeometryTarget 对直径 22 mm 的圆柱杯把做投影。接近和离开阈值为 4 和 8 mm，连续两步确认。掌部参考是已标定的握持中心。接触是网格距离代理，手指没有独立刚体，也没有光学手追或真实握力。
- PhysicalCup 将手部操作接到动态杯体 404 和原 ConfigurableJoint 执行器。按住仅发起接近。需有物权和有效关节，杯底离开支撑至少 15 mm、水平搬运至少 50 mm、杯底落在垫内、主动降低后松手。解约后有向上支撑、杯底间隙绝对值不超过 3 mm、倾角小于 8°、线速度小于 0.02 m/s、角速度小于 0.2 rad/s，稳定至少 0.25 秒才成功。抓持中不写杯子位姿。高处松手、未抬起和失焦均解除约束并记失败。
- [合成试次](Evidence/Wheelchair/PhysicalCup/Trial) 的 session.json 记录 physical，旧版归档走原运动学回放。table.ndjson 是按物理步排序的手部输入。cup-physics.ndjson 是世界坐标下的解算结果，时间为微秒，长度为米，四元数按 XYZW，finger_mask 从低位起为拇、食、中、无名、小指。cup_contact 的 px/py/pz 和 nx/ny/nz 为接触点及单位法线。按 trial_id、t_us 对齐，视线用 timeline.csv 的 Unity 单调时钟。禁止把鼠标观察解释为设备眼动。证据文件以仓库 LF 换行保存。
- [核对结果](Evidence/Wheelchair/PhysicalCup/Results.json) 对应 Unity 2022.3.62f3c1 和构建 2ea4234。999 步从起点驶过门、停靠、取放再倒车。桌面锁定 251 步，五指产生接触，关节持有 182 步。抬高约 40.2 mm，搬运 200 mm，松手 260 ms 后落稳。19.460 s 手动重握，19.480 s 恢复移动，倒车约 65 mm。Windows 无图形程序用输入重演，核对 999 步运动、25 个事件的类型与时刻、253 条桌面指令和 230 条物理采样。回放不生成新的手动握杆证据，不能单独算第二次人工完成。
- cb563e9 通过 PlayMode 42 项、EditMode 6 项，Python 17 项通过。随后修复物理回放截断处理，2ea4234 定向复测 5 项通过，含原运动学兼容路径、丢失离桌命令、物理正例及三种失败路径。Windows 和 PICO arm64 构建成功。未做真实设备、实人或渲染质量验收。

```powershell
python -B Packages/com.neuralife.hand-grasp/Tools~/sync.py
python -B Design/Wheelchair/trial_summary.py Evidence/Wheelchair/PhysicalCup/Trial --html BuildOutput/Wheelchair/physical.html
.\BuildOutput\Wheelchair\Windows\NeuralifeWheelchair.exe --wheelchair-replay "$PWD\Evidence\Wheelchair\PhysicalCup\Trial"
```

## 2026-12-15 眼动辅助三目标与驻车取杯

在原有 WheelchairIndoor 场景内，驾驶穿门并驻车，看到 DOCKED 后按 C。在桌面从 Off 按两次 G 选择 SimulatedMouse，再按 T。原三目标提示现在对应三只实体杯。左蓝 403、中金 404、右粉 405 分别保留独立刚体。青色垫是指定放置区。T 会在手部空闲时复位布局并按三轮平衡顺序给出新提示。直接在 C 后抓杯仍能使用原单杯任务。

1. 等待 Candidate，按 Enter 确认候选，或手动单击选择。选错、超时、撤销后须重新开始。松开并重新按住对应杯身，等到 Joint。
2. 轻按 E 抬高约 14 cm，待 Lifted 后保持左键，拖向青色垫。到 Over pad 后按 Q 降低，看到 Lowered 再松开。杯底落在垫内、向上支撑且稳定至少 0.25 秒后计入 placed。
3. T 可继续下一杯。C 离桌后须重新握杆并推动。PICO 沿用 Y+A 进桌，A 开始选择及接受有效候选，右扳机可直接选择，松开再按才抓取，Y/X 升降，B 离桌，回中再按 A 重新授权。头显确认不等于桌面手动重握。

### 实现与边界

- TableChoice 复用原遮挡和目标选择机制。OpenXREye 使用已有 OpenXRGaze 输入，两次连续命中同一杯且来源时间戳独立递增才提示，样本最大年龄为 150 ms。重复、失追、超时、时钟倒退及切源不能凑成新候选。候选不读随机提示，最后由用户主动确认。鼠标代理记录 SimulatedMouse，eye 缺测值为 -1。
- 复用 TableCup、ElenaGripContacts、五指接触状态机、物权协调器、命令映射和 PhysicalGraspExecutor。三只杯共享同一手部写入链与一个执行器。CupPadContact 在共用杯垫上只接受已选刚体的支撑。拖动射线按杯身至垫面的连续平面投影。搬运中只移动手部目标，不写杯体位置。三杯模式先越过其他杯把再平移。手部仍为 Elena 座椅版开合网格与 40 点采样。
- [合成试次](Evidence/Wheelchair/LinkedChoice/Trial) 以 trial_id、attempt、target、object_id、binding 及物理时间关联。choice.ndjson 记录提示、候选与确认，table.ndjson 记录选择边界和用户操作，cup-physics.ndjson 保存实际物理解算。Unity 单调时钟与物理微秒分开使用。测试每个输入步手动推进物理，相同渲染帧的记录不能算作真实眼动独立更新。回放沿用确认指令，不读取已记录的杯子姿态，也不伪造新的眼动和握杆证据。
- [核对结果](Evidence/Wheelchair/LinkedChoice/Results.json) 对应 Unity 2022.3.62f3c1 和构建 e31d8c1。PlayMode 45 项、EditMode 6 项、Python 21 项通过。正例以中、右、左顺序放置三次，取杯阶段锁车 1210 步，每杯释放后均稳定 0.26 秒，重新握杆并恢复行驶一次。负例覆盖错误候选、无信号确认、确认时持续按住、错杯抓取。单独用合成射线验证眼动时钟和独立手柄确认。Windows 无图形回放复现 1958 个驾驶步、55 个事件的类型与时刻、1172 条桌面命令、1161 条杯体物理采样。上一版单杯试次的 999 个驾驶步和 25 个事件也已重放。PICO arm64 构建与权限声明通过，未做头显、真实眼动、真人手部或渲染质量验收。

```powershell
python -B Design/Wheelchair/trial_summary.py Evidence/Wheelchair/LinkedChoice/Trial --html BuildOutput/Wheelchair/linked.html
.\BuildOutput\Wheelchair\Windows\NeuralifeWheelchair.exe --wheelchair-replay "$PWD\Evidence\Wheelchair\LinkedChoice\Trial"
```

## 2026-12-15 V5 自选杯子和落垫，放错后原地重抓

在 WheelchairIndoor 驾驶穿门并停靠，看到 DOCKED 后按 C 进入桌面。按 P 开始三杯三垫自由选择。桌面从 Off 按两次 G 可选 SimulatedMouse。先指向一只杯，看见 Candidate 后按 Enter。再指向后排的 A（左青）、B（中紫）或 C（右绿），松开并再次按 Enter。也可以在每一阶段分别点击，松开后再抓。每阶段有 12 秒。原先按 T 的三杯单垫练习和原单杯入口保持可用。

- 对准已选杯身重新按住左键，等 Joint 后按 E 抬起。看到 Lifted 后保持按住并拖向高台。对准目标垫，核对 Above 和 Target，按 Q，等 Lowered 再松手。以实际支撑、姿态、速度和连续稳定时间判定落垫。若提示 Wrong pad，在原落点按住同一只杯并重复搬运。纠正期间保留原目标，C、P、T 不能跳过纠正。Esc 可以中断。放对后按 C 离桌，重新按住杆顶向下拖动倒车。再次按 P 将重置桌面开始新轮次。
- PICO 停车时用右扳机切换 OpenXREye，确认权限。停靠后 Y+A 进桌，松开后再 Y+A 进入双选择。每阶段按 A 确认注视候选，或用右手柄扳机点选。松开再按扳机抓杯，Y 抬、X 降，松扳机释放。放对后 B 离桌、摇杆回中再按 A 恢复驾驶授权。仅验证 arm64 APK 构建和清单，未做头显实测。
- 复用 TableChoice、OpenXRGaze 和既有物理取杯执行链。两次确认共用 attempt，choice.ndjson 用 stage=cup/pad 分开，每阶段单独清空候选，requested=0 表示自由选择，不算提示命中率。OpenXREye 需要两次独立新鲜样本。真实输入缺失时不生成眼动记录来补齐。桌面代理记录 SimulatedMouse 或 MouseProxy。三垫共用 CupPadContact，搬运由 Elena 座椅版手部采样、接触状态机、抓握协调器和同一个约束执行器完成。
- [合成试次](Evidence/Wheelchair/MultiPad/Trial) 将中杯 404 的目标定为 C，先放到 A，再在 A 原地重抓并搬到 C，关节绑定由 1 变为 2。下一轮将左杯 403 直接放到 B。三次均检测到五指接触和至少 0.26 秒连续稳定支撑。锁车 1441 步，离桌后重新握杆倒车约 6.5 cm。失焦中断测试在第二次确认前退出，无抓取。所有样例均为软件模拟，不能推断真实眼动、抓握力或驾驶能力。
- [核对结果](Evidence/Wheelchair/MultiPad/Results.json) 对应 Unity 2022.3.62f3c1 构建 219024d，PlayMode 48 项、EditMode 6 项、Python 27 项通过。Windows 无图形回放复算 2189 个驾驶步、57 个事件、1413 条桌面输入、1387 条物理采样。事件类型和时间、约束与落垫状态一致，最大杯心差约 0.0251 mm，最大姿态差约 0.032°。回放读取已确认的选择和操作指令，不注入杯体轨迹或生成新的握杆证据。V4 回放的 1958 个驾驶步及 55 个事件也已核对。

```powershell
python -B Design/Wheelchair/trial_summary.py Evidence/Wheelchair/MultiPad/Trial --html BuildOutput/Wheelchair/multi-pad.html
.\BuildOutput\Wheelchair\Windows\NeuralifeWheelchair.exe --wheelchair-replay "$PWD\Evidence\Wheelchair\MultiPad\Trial"
```

## 2026-12-15 V6 一次停靠连续放置三只杯子

在 WheelchairIndoor 驾驶到 DOCKED，按 C 进入桌面。在 Off 下按两次 G 可用鼠标模拟指向。按 N 开始连续任务，指向剩余杯身后按 Enter，再指向空垫并单独按一次 Enter。也可逐项单击。重新按住已选杯，见 Joint 后按 E，Lifted 后拖动，核对 Above 和 Target，按 Q 降低，见 Lowered 再松手。放错空垫后原地重抓送回原定目标。放对后按 N 继续。三杯放稳后按 C 离桌并重新握杆倒车。Esc 或失焦中断，不计整批完成。P、T 仍分别启动 V5、V4 练习。

- PICO 停车时右扳机切换 OpenXREye，停靠后 Y+A 进桌，松键再按 X+A 开始连续模式。每阶段 A 确认候选或右扳机指向点选。松开再按扳机抓取，Y 抬起、X 降低、松开释放。A 下一件，全部放对后 B 离桌，摇杆归中并松键后再按 A 授权。选择中 B 取消，选择外 Y+B 中断未完成的批次。
- TableCommand 沿用四个选择边界，batch=true 时仅首次布置。每次 N 只更新选择和高亮，保留三个动态刚体与原有抓握执行器。新布局垫距 15 cm，给相邻杯把留出间隙。V5 单轮仍为 12 cm。CupPadContact 逐垫跟踪实际支撑。已完成的杯和垫不进入新候选，下降同时检查当前杯底和腕部目标。每步检查已放杯的支撑、姿态、速度和相对各自放稳位置的位移，失去稳定支撑或漂移超过 5 mm 会中断本批。
- 每次 cup_placed 后以及正常离桌前记 tray_snapshot。A/B/C 值为已完成的杯体编号，0 表示尚未完成，drift_m 为各杯放稳以来三维位移的累计最大值。tray_blocked 记录已占用垫的下降拒绝。离线分析按物体、目标、落稳事件与快照独立复核，区分 batch_completed 与含重新握杆驾驶的 batch_cycles。回放不会重复记为人工握杆。
- [合成试次](Evidence/Wheelchair/Continuous/Trial) 中，蓝杯 403 先放 A，金杯 404 在 A 上方下降被阻止，误放 C 后在原处重抓，约束编号从 2 变为 3，最终放到 B。粉杯 405 随后放到空出的 C。4 次搬运均有五指接触，连续稳定支撑 0.26 秒。2167 个锁车步内无车体运动，已放杯最大位移小于 0.001 mm。三杯核对后重新握杆，倒车约 6.5 cm。另一次在仅完成一件后失焦，整批完成和恢复驾驶均为 0。
- [构建与回放核对](Evidence/Wheelchair/Continuous/Results.json) 对应 Unity 2022.3.62f3c1、构建 9933e55。PlayMode 50 项、EditMode 6 项、Python 29 项通过。Windows 无图形回放复算 2915 个驾驶步、78 个事件、2107 条桌面输入和 2079 条物理采样，兼容 V5 三杯三垫试次。样例为 SimulatedMouse 合成输入，PICO 仅验证 arm64 构建和清单，未做真人、真机眼动、手柄或视觉质量验收。

```powershell
python -B Design/Wheelchair/trial_summary.py Evidence/Wheelchair/Continuous/Trial --html BuildOutput/Wheelchair/batch.html
.\BuildOutput\Wheelchair\Windows\NeuralifeWheelchair.exe --wheelchair-replay "$PWD\Evidence\Wheelchair\Continuous\Trial"
```
