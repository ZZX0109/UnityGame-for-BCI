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
