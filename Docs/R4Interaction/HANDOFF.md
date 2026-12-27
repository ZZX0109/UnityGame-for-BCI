# NL-OTH 交接

开发分支 `r4/interaction-tool-haptics`。PR 目标 `r3/b-desktop-1710`。审查基线 `6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5`。建议标题 **[NL-OTH] 通用抓放、工具装盘与触觉反馈**。尚未创建或合并 PR。上一项脑电工作保留在单独工作树。没有改动主分支、Game01–03、EEG、共享控制、下肢、眼动或轮椅模块。

**当前仅执行离线研发与验证，Unity 与真机均由用户暂缓。** 全部真机测试按用户要求暂缓，待明确恢复。以下保留硬件接口说明，不在本期执行。

## 继续离线复测

1. 核对当前分支与远端 SHA，按 [README](README.md) 的离线入口复跑。遇到问题保留种子、手侧、工具、目标和首个出错步。完整回归范围见 [验证记录](TEST_REPORT.md)。
2. 在仓库根目录运行 `dotnet run --project Tools/R4Interaction/Check.csproj -- --stress 1123 50000 LocalFailures`。每组 128 步。出现异常时保留原序列与缩减序列，按输出中的工具标记、频率和字符串重放，例如 `dotnet run --project Tools/R4Interaction/Check.csproj -- --replay True 90 p...o`。这里的字母表示合成观察，不能用来驱动设备。
3. 已生成 MyDemo、MyExchanges、MyHands、MyGaps、MySwaps、MyJaws、MyJawGaps 且本地已有 Python Playwright 和 Chromium 时，可运行 `python Tools/R4Interaction/check_dashboard.py MyDemo MyExchanges MyHands MyGaps MySwaps MyJaws MyJawGaps`。该测试将 HTML 内容送入无头页面。若使用不同浏览器，本地文件打开行为需另行核对。
4. 用 `python Tools/R4Interaction/unity_evidence.py` 仅列源码数量。收到与检出版本一致的两份 Unity NUnit XML 后，可运行 `python Tools/R4Interaction/unity_evidence.py --edit ../oth-edit.xml --play ../oth-play.xml`。要求同一模块完整方法名、参数值和数量吻合、名称唯一、全部通过。检查器目前只解析现有整数、布尔、浮点和 Form 枚举字面量，新增参数类型或修改命名规则后应先更新检查器。工具无法验证 XML 的来源、构建版本或物理结果。保留生成 XML 时的提交 SHA、编辑器版本与日志。
5. 离线交接复测应核对第 4 轮只匹配 1 轮反向记录，第 6 轮只有 9 / 12 点且整轮指标留空。双手同步示例第 1 轮为 19/19，第 2 轮为 18/19，第 3 轮仍持两杯。丢步示例第 1 轮恢复步为 8，第 4 轮只撤销一次，第 7 轮持有失效。双杯换手示例第 6 轮正常交接 4 次、丢步失效 2 次，实采 32 / 39 点。夹具示例第 6 轮的第 7 步应分列 #310 和 #311，只记录一次脱落，第 12 步才重新夹住。争抢错步用 MyStaggered.csv 核对，重点看第 2 步解除、同一步或第 3 步才恢复双侧接触的情况。快速松夹再按的专项已覆盖接触计数、旧占用和已夹住三种状态。连续撤销与两次丢步已加入 MyJawGaps。交替接触和单侧持有史已加入自检。按 README 生成 MyTips.csv。换物归属已纳入 TargetSlipChecks。同物复夹按 README 生成 MyRegrip.csv。第 11 步拒绝旧按压、第 15 步重新夹住、第 16 步出现持有位移。已检查 180 ms 冷却边界和换手重绑。运行 --cooldown 生成 MyCooldown.csv。下一步重点检查丢步恰好跨越冷却边界、同侧多物近同时重触和停止优先级。Unity 桌面留待检查关节解除延迟、滑移预警频率和抓取约束。真机用户暂缓。

脑电离线评估单独保留在 `r4/bci-motor-control-lab`，两套自检相互独立。

## 撤销与末步状态

新桌面记录包含 `wait_v=1`。原持有者仍有约束时，每个等待步记录 `O.opening_wait`，不记位置。仅当原持有者在连续、有效的下一步收回松手意图时才记 `O.opening_cancelled`。两类记录的 `wait_since` 均指向本段起点。未改变抬升、滑脱与落稳判据。末帧对每件物体另记可空的 `pending_open_step`。快照不能替代最终归档。旧档案缺这些字段时保持未知。

`hold_gap_v=1` 时，同一物体跳过固定步后再次观察到原持有者，先记 `O.hold_gap`。其中 `previous_step` 为上次实际观察步，`wait_since` 指向被打断的松手请求，之前没有请求则为空。当步仍松手时，重新从当步记等待。两端之间的状态未知，不能算主动撤销、补位置点或沿用此前搬运证据。若恢复时已脱手，仍按 `sample_gap` 失效。末帧逐物核对 `retained_missing_steps`，分析表分别给出目标缺步数及 `gap_departures` 次数。关闭轨迹记录也保留这些事件。旧版无标记时缺步数留空，无法证明的末帧冲突仍拒绝。

`departure_gap_v=1` 时，释放、失效与滑脱记录的 `last_hold_step` 表示原持有者最后一次被观察到的固定步。审计要求它不早于同一物体的已知持有、等待、恢复与位置证据。离手步减去该步再减一得到 `missing_steps`，结果须与 `step_gap` 一致。出现缺口且另一手当步已持有，依次记原手失效、新手抓取。接手位置和搬运证据从该步重新计算。逐次持有、末帧和分析表分别汇总 `departure_missing_steps`，与原手恢复的 `retained_missing_steps` 分开。旧档案仍可核对失效次数，缺失的时长保持未知。

离线审计在步末核对单手持有权，允许同一步先取得另一件再交还上一件的事件枚举顺序。持柄人与夹持目标的驱动分开。分析按持有区间分别计算应采样步数，只减掉有等待证据的暂停，最后一次松手已从请求步截断，不再扣第二次。覆盖率与是否完成试次分别判断。

## 结构和兼容性

- 新代码集中在 `Assets/VirtualHand/Experiments/R4Interaction`。Editor 菜单生成场景副本。场景内 InteractionLab 依赖现有 PhysicalGraspLabDriver。运行时不新建第二个 FixedUpdate，不调用 Physics.Simulate。物体、工具和反馈共享同一手动步。
- ContactGraspLabDriver 增加可空 ManualCandidateSelector 和完整候选的只读采样信息。采集所有物体后才调用，沿用本步宿主支持掩码。选不出时拒绝，不补造接触。持物时清空其他候选的持续步数。接触结果仅在同一手侧和物理步内复用于计分及反馈。退出清空委托，原业务保持原决策。PhysicalGraspLabDriver 仅开放已有手形参考设置与默认关闭的自定义面板开关。ElenaSkinContactSampler 增加按主权重检索掌骨顶点的只读方法，复用已授权姿态的烘焙顶点。没有对应顶点时显示未知。
- Objects/ObjectRules.cs 保存物体参数、注册和转移判据。Item 的主形状为可抓区，杯柄为附属物理碰撞面。一般物体只允许单个持有者，交接和旧托盘的双持规则保留在原协调器。杯子要求拇指与至少三根对侧手指，捏取要求拇指和食指。接触掩码来自原宿主。获取前需连续 3 步、每步相对移动不超过 4 mm、无超过 2 mm 的穿入。支持指数量优先，合格持续时间、间隙和相对位移参与比较，等分拒绝。徒手从本次连续离桌起点计算水平位移，超过 35 mm 才计入搬运。落区外降至 5 mm 或更低时撤销搬运资格。抬升和搬运后解除有效持有，在区域内受支撑、低线速与低角速连续 16 或 20 步才计一次。
- Tools/ToolDesk.cs 的握柄权来自同一宿主。夹头只读取刚完成的物理碰撞批次，要求同一物体、两个内侧面、法向投影至少 0.75、接触点间隔与开口一致、相对滑移不超过 3 mm、连续 3 步。工具占用期间拒绝手的新增绑定，已有手部物权或约束也阻止夹取。连接点取两真实接触点的中点。ConfigurableJoint 的三轴弹簧驱动力各限 1.6 N，断开上限 2.5 N。数值是仿真参数，无实体设备含义。目标不换父节点、不瞬移。失柄、失追、松夹和重置撤销驱动。只允许同手侧、同一物理关节正常松夹和持续落稳。物理关节由会话内 GetInstanceID 识别，不把同一物理关节上接触点重算导致的版本更新误判为换柄。餐盘有独立盘底和物理盘沿。
- Feedback/FeedbackRules.cs 仅接收值拷贝。gap-v1 的无量纲代理为 `clamp01((0.002-gap_m)/0.004 + (held ? 0.18 : 0))`。进入 1 mm，退出 2.5 mm，首次接触 2 步，稳定 3 步，滑移进入 1.8 mm、退出 0.8 mm。手侧、对象、分区独立记忆，同一手侧、对象、原因冷却 180 ms。无数据或过深时不发提示。每步在任何分区输出前检查双手追踪，失效时停止观察器。正常松开与后续几何分离只记录一次释放。Recorder 与 Fake 复用已有 FeedbackDispatcher、FeedbackCommand、RecordingFeedbackSink 和 NullFeedbackSink。
- ControllerPulse 仅在用户启用时检查 XR Controller、有效设备、支持 impulse 和通道数，通过通道 0 尝试不超过 0.45 的归一化幅值、35 ms 提示，硬件侧每手最短间隔 120 ms。回执只代表 SendHapticImpulse 返回。断连、停止或失效不重放。Measurement 与 IMeasurementReader 仅定义只读接口，区分模拟和仪器、传感器标识、单位、校准和时间。模拟值不能标校准。尚无测量提供者。禁止将振动或接触代理解释为实际压力、阻力或康复效果。

## 记录口径

同一试次两份 JSONL 按全局 seq 关联，单独文件的序号可跳跃，合并必须连续。会话头为 O.reset，包含构建、布局、初始 X/Z、种子、条件和步长。桌面手动操作归 synthetic，运行时钟 fixed，离线试验时钟 fixture。t_us 是试次开始后的固定步换算时间。改变条件或步长需开新试次。O 的 owner 取值 0 自由、1 左、2 右、3 工具。O.lift 后的 transported 表示已搬运。另记误抓、意外抬升、换物、脱落、穿入峰值和最长连续穿入步数。T 单列柄、夹头、实际间距、目标与原因，夹头 0 表示无匹配对象，−1 表示冲突。H 使用独立 feedback.jsonl，以 trial_id、step 和 source_seq 引用本步 H.observation，保留分区、接触点和触发原因。0–4 为拇指至小指，5 为掌面，6–7 为夹头。请求、模拟接收、不支持、驱动接受与拒绝分别记录。无真实传感器时 measurement 与 latency_us 均为 null。记录在内存中累积，导出或正常结束时写盘，长试次请阶段导出。崩溃前未导出的内容可能丢失。

### 候选、夹口和装盘判据

- O 的每手每步输入为按实例汇总的完整数组。重复实例、非正编号或超出五指范围的掩码整批拒绝。丢失、重复、倒退物理步均不能延续获取前的接触计数。合法合并杯柄和杯身碰撞仍由原宿主完成。
- T 的模拟输入保留原滑条位置。超过 96% 后目标开口保持最小，直至降到 90% 或以下。两个工具仍使用各自的速度限幅，按钮可一步撤回闭合请求。手柄、夹头接触和约束检查始终先于正常松夹。
- 徒手桌面的积木与普通橡皮使用刚体姿态计算三个半轴在桌面上的投影。半径 58 mm 的落区需包含全部八个角，使用与镊子盘内判定相同的 DropZone.ContainsBox。杯身、水果和夹具原有尺寸及阈值不变。LastBoxInside 只向证据面板提供当步结果，操作参考不会参与计分。
- 盘沿高度 24 mm、内圈半径 71 mm、外圈保守半径 76 mm。果实按球半径计算，橡皮按刚体旋转投影半轴。用径向分离面判断整件在外，用八角最远投影判断整件在内。外侧判据略保守，靠近边缘时可向外再移少许。越沿中途不可降低，完全入盘后才允许降低并松夹。若又退到盘沿，必须重新从外侧进入。松夹直到放稳保持同手侧和物理关节、连续采样和整件在内。仍需原盘底碰撞、低速和 16 个连续稳定步。
- `plate_v=1` 仅用于新版夹具试次。报告按同一物体和手侧配对 T.clamp 与 O.grab、T.tool_lift 与 O.lift、T.unclamp 与 O.release。O.release 中的 `outside_step` 是最后一步在外且抬高，`inside_step` 是第一步完整入盘。两者应满足 抬升步 ≤ 盘外步 < 入盘步 < 松夹步。无有效越沿时两者为 null。O.placed 的 `stable_steps` 为 16，最早在松夹当步开始累计。快照可能尚未放稳。旧版没有越沿步号，报告不补写。本审计只核对已记录的事件，无法从步号独立重建两步之间的轨迹或证明数据来源。

### 连续夹取与同物争抢

- `JawSlip.Measure` 接受夹具局部坐标。只在物体、持柄侧和关节均连续时比较位移。接近时比较相邻步，夹住后冻结夹住时的原点。首次接触可开始确认，后续确认与持有需要可比较的位移。单侧、背面、缺测、丢步和换柄均不沿用旧位置。
- `jaw_slip_v` 为 1 或 2 时，T.lost 与 T.unclamp 的 `slip_target` 和 `slip_m` 同时有值或同时为空。存在测量时，目标号须与本步脱离物及两侧有效夹头一致。H.observation 如有滑移读数，必须对应同一目标和数值。未提供版本的原档案仍可读取，分析结果不补写原物滑移归属。旧原始行的 slip_m 可能是不同物体间距，不能直接合并统计。

- `jaw_slip_v=2` 还要求反馈版本信息。T.clamp 可保留接近位移。夹住当步 H 的持有滑移留空，下一步才按锁定位置计算。趋势预警和稳定提示至少需要两个后续步。分析输出保留原版本，v1 允许旧的当步提示。跨版本比较时要先排除这些旧提示。

- 夹头区 6 和 7 独立记录。当同一步、同侧、同夹具、同物体产生两个同类提示时，手侧摘要优先显示实际反馈结果，其次是冷却，最后是缺测。新一步不继承旧回执。也不改变指令生成、强度和握持决策。
- 在提供 `jaw_detach_v` 的档案中，应按当步夹具记录核验原侧、工作面、目标与夹头编号。脱落后不得仍报夹持。失去一侧接触时不能报告双侧滑移值。未测得间隙时不能给出接触点。旧版没有脱离证据时不补写。

- 持有时丢步且宿主确认原手脱落，观察器仅在同侧、同夹具、同物体、同夹头区之前确实持有时记录一次无测量的 drop。区 6、7 分开记录，不发请求，不携带原间距、滑移或位置。无持有史的区不补事件。对旧版无提示的归档不反推反馈。
- 分析页按步号、物体与原持有侧合并夹具与物体失效。若物体离手证据为 sample_gap，时间线标出缺步，tool_reason 保留原夹具原因。gap_departures 和 causes 只统计目标，handle_gap_departures 单列手柄失效。任一丢步失效均排除练习更新。旧格式没有离手记录时保留空值。

- 夹具每步先调用 `Clamp.ObserveInput`，再逐物调用 `ObserveReservation`，最后 `Tick`。只有持柄方的有效输入从合夹降至 90% 或以下，并在同一观测间隔再次超过 96%，才设置本步 Reclosed。若尚未夹住，清空前一请求的计数和争抢记忆，再检查当前占用。已夹住时保持原有约束检查和脱落优先级。
- `dotnet run --project Tools/R4Interaction/Check.csproj -- --stress-rapid 1406 50000 LocalFailures` 同时覆盖争抢和快速操作。用 `--replay True 90 .ppq..o` 检查两步接触后重新计数。q 表示步内松夹再按，j 表示同时缺少接触且目标被占用，y 表示回拖至 90.1% 再拉满。

- `Clamp.ObserveReservation` 每步接收宿主提供的全部虚拟夹取目标的绑定状态。当前左右夹头和原目标的占用照常写入事件。本次合夹期间曾被占用的目标另行保存，接触恢复时若已自由，拒绝旧按压并报告 `retry_pinch`，不把历史占用写成当前绑定。观察到松夹或重置后清空。尚未进入三步接触确认时，另一件自由物体仍能被选择。
- 复跑 `dotnet run --project Tools/R4Interaction/Check.csproj -- --stress-claims 1348 50000 LocalFailures`。沿用原 --stress 的随机序列作为独立对照。新动作 v 表示目标被占用且没有夹头数据，k 在相同条件下按下合夹。可用 `--replay True 90 .k..p..o` 复查。手工导出时给 --staggered 一个尚不存在的文件名。
- CSV 中 301 是餐夹、302 是镊子，手侧 1 左 2 右。#310 是原目标，#311 是自由邻物。missing 表示没有碰撞批次，empty 表示收到批次但没有匹配目标，left 和 right 表示只有相应夹头接触。拒绝步、重按步、重新夹住步分别为 rejected_at、retry_at、acquired_at。重按固定安排在第 9 步，实际恢复夹持应在第 11 步。

- 每步先用上一物理步的夹持目标筛选手的候选，再按本步宿主求解后的绑定判定夹具。任一夹头接触的物体或原夹持物体仍被手占用时，不继续旧合夹动作。双方同一步满足接触阈值时，只有宿主实际建立的持有或约束才能阻止夹具。参考编号不参与仲裁。镊子微型目标没有徒手获取权限。
- 夹具持有期间，空手对同一物体提出合格抓取会记录 retry_grip。按手和物体隔离，到操作者松手或撤回手势才解除限制。重复步和相邻物体不会重启旧请求。夹具在开始三步接触确认前可以单侧接近。确认过程中断则清除夹头请求、鼠标编辑与持续步数。重新抓取要重新确认并从盘外越沿。
- 新归档的 `departure_v=1` 在 O.release、O.slip、O.lost 记录 release_signal、bound_after、source_fresh、prior_invalid、step_gap、next_owner 和 physical_drop。徒手的 release_signal 表示手动握持输入已撤回。夹具的该字段表示 Clamp 已确认正常松夹。执行器记录只读取上次观测之后、物体和原手匹配的 physical_drop。普通手指接触取消本身不能证明发生滑脱。未见明确的执行器脱落记录写 null。序列号只在单次试次内比较。
- `jaw_detach_v=1` 在 T.unclamp 与 T.lost 记录 pinching、joint_broken、reserved、持柄与接触证据。pinching 是控制器本步有效状态，自动撤销也可能为 false。先判追踪、持柄及关节变化，再核对约束、松手、占用和接触。无匹配夹对时距离与双侧最大穿入写 null。脱落必须与同一步、同目标、原手侧的 O.slip 或 O.lost 配对。采样间断、未核实绑定和约束异常不能靠后续静止恢复得分。
- `jaw_claim_v=1` 将左右夹头与原目标的占用拆成 left_reserved、right_reserved 和 tether_reserved。相同物体的占用须一致，三者任一成立时 reserved 为真。换柄时 T.tool_release 和紧随其后的 T.tool_grab 必须指向同一接柄人和原夹持目标。失效时对照原物体的 bound_after，不从邻物的占用推断原目标归属。旧格式的 reserved_ids 留空，新格式的空列表表示没有相关占用。
- 现场桌面仿真应着重观察手指主动打开到执行器撤销记录之间的时间，以及稳定夹持中偶发单侧碰撞丢失的频度。离线规则使用逐步提供的故障和绑定信息，不能证明 PhysX 在对应时刻一定产生这些事件。

### 多物选择与夹头采样

- 空手仲裁先判有效支撑，再累计三步。若多个最高分相同，拒绝获取，之后才按编号排序用于显示。姿势参考不参与评分。每手单独保存上次拒绝，松手、主动撤销、成功选取或试次重开都会结束本段拒绝。
- 带 `selection_v=1` 的 O.rejected 用 qualified 和 ready 记录合格数与达到三步的数量，leaders 记录并列的最高分编号。追踪、持有支持或批次失效等未排名情形写 null。徒手 O.grab 记录 reference_id，0 表示没有姿势参考。报告核查有效实例、手侧、排名和累计误抓。旧事件保持原有口径。
- TipBatchClock 只在下一固定步消费最近完成的碰撞批次，重复消费和迟到回调无效。同批多触点先排除仍分离的点及非有限读数，再比较朝向、深度和坐标，保留最深穿入。同侧碰到多个不同目标标为冲突。背面不提供夹头提示。接触偏移量产生的正间隙不算接触。
- `jaw_contact_v=1` 的 T.clamp、T.tool_lift、T.unclamp 记录 grip_fresh、left_dot、right_dot、contact_span_m 与 max_tip_depth_m。朝向点积至少 0.75，沿夹口方向的接触点间距与夹口相差不超过 2 mm，最大穿入不超过 2 mm，滑移不超过 3 mm。按原 Clamp 容差核对两种夹具的夹口。旧记录可核查已有间距，不能追补未记录的法线或深度。
- 报告的 rejected 列表保留原有 O/T 有效性为假的记录，包含非主动脱落等情况。可用 `--rejection-limit N` 限制末尾明细。即使省略全部明细，仍会校验所有行。抓取历史和装盘路线仍随条数增长。

### 重抓、交接和反馈显示

- Transfer 按 ManualStepCompleted 给出的步号更新。相同或更早的步不累加，跳步会取消待放稳和未完成的搬运，连续穿入也重新计数。合成测试若未传 FixedStep，按调用顺序每次增加一步。原手和接手方都以当前物体在本步的采样判断有效性。原手数据缺失时记录 lost 和新手的 grab，不继承搬运资格。原手无需继续按住握持按钮。
- 新桌面记录在 O.reset 试次头声明 `settle_v=1` 和 `settle_rules`。每个实例声明形状和连续稳定步数，杯子 20 步，其他物体 16 步。O.placed 关联同一实例最后有效释放的 `release_step`，要求 `stable_from_step` 不早于释放，且计分步减去稳定起点再加一恰好为 `stable_steps`。放稳前再次抓取会撤回原有待结算的释放记录。
- 正式汇总中 `placed` 保存本试次累计得分，`placement_current` 保存最后一次有效放稳是否仍然成立。放稳后抬起、滑脱或移出会清掉当前状态。后续有效放稳可恢复当前状态，同一实例仍只发出一次计分事件。旧记录不推算稳定起点和当前状态。审计只能验证已写入事件的一致性。
- 分区反馈的接触和滑移显示使用同一观察器的滞回状态。显示优先级从穿入、脱落、滑移到稳定持有和一般接触，同级比较间隙。等值时隐藏物体编号，保留全部物体各自的事件。首次接触阈值 1 mm，持续接触退出阈值 2.5 mm。滑移开始要求持有且测量达到 1.8 mm，持续滑移退出阈值为 0.8 mm。显示选择不写入操控和评分。

### 输入和缓存约定

- JawControl 只允许被选中的实际持柄手修改夹口。更换手侧或物理关节后，旧鼠标按下不能继续驱动。切换观察手侧仅终止编辑，不改变现有夹口目标。手动松开手指会撤回该手的握持输入并取消装盘资格。GripTransitions 在采集全部物体后清除已交出、滑脱或失追的手的旧请求，保留其他已验证绑定。再次握住需重新累计接触步数。
- 工具事件中的 handle_opening 表示手指正在松开。tip_batch 标明是否取得本步可用的碰撞批次。无批次时夹头编号 0 是未指定对象的协议值，不能用来判定有效接触。缺少上述字段的旧记录仍可读。无有效深度样本时 peak_m 和 penetration_steps 均为 null，兼容历史空峰值和零步组合。
- HintObserver 的 Recorder 和 Fake 各保留最近 256 条命令。AcceptedCount 是本次观察器的累计接受数，实际请求、模拟接收及拒绝次数以完整 JSONL 为准。私有调度器每 256 条请求轮换，跨批次保留最新源序号、时钟和冷却记录。没有修改共享 FeedbackDispatcher 或硬件适配器。迟到的单个分区样本丢弃，整帧倒退则停用观察器。
- 长试次对照按 [TEST_REPORT](TEST_REPORT.md) 的 --feedback-probe 复现。缓存上限只针对诊断命令和私有调度批次，Trace 仍保留本次试次的完整记录。

### 新记录的兼容性

- 餐夹或镊子试次在首行增加 `jaw_v=1` 和 `jaw_tool`。在当前步放下或交接夹柄时，T.tool_release 的 side 属于原持柄方，handle_owner 是本步实际手侧，可为另一侧或 0。T.lost 按原夹持方核对同一步目标的 O.slip 或 O.lost。夹头脱落提示只在之前观察到持有时产生，理由字段为 drop，事件类型为 H.observation。换手或关节改变当步不允许继续输出有效夹头接触。旧记录缺少版本字段时不补写夹具身份。
- TraceBuffer 维护独立的 UTF-8 事件流。只在快照或结束导出时写文件，分块不截断超长行。报告器逐行核查两份日志，按全局序号交错处理，每步核销请求和回执后释放引用。跨步冷却、逐物汇总、抓取与拒绝列表继续保留。

- `ownership_v=1` 对 O 的持有者和手侧做一致性检查。同一步换手时原侧先 release，owner 为 0，handoff_to 指向接手侧，再由接手侧 grab。最后一次主动释放和 placed 都须有 transported 证据。接手时低于离桌阈值或上一手失追不能继承旧证据。末次释放侧保留到放稳结束。
- `feedback_v=2` 沿用观察字段。以 180 ms 除以两次同类请求之间的步数，得到边界步长。若传入的步长正好等于该边界的单精度表示，也视为已到期。这样 50 Hz 的 9 步和 100 Hz 的 18 步均能按时触发。提前 1 ns 的双精度对照仍在冷却。同一步的两个夹头不能重复触发。冷却中的观察不延长等待时间。
- 分析输出保留原 `feedback_v`，未标注时为空。v1 按旧的步数乘步长复算。旧记录在这一边界可能多等待一步。
- `feedback_v=1` 在 H.observation 增加 held 和 output。按 gap-v1 复算无量纲代理和提示强度，检查 180 ms 冷却与请求对应。output 可为 no_data、silent、visual、cooldown 或 request。实际回执另列。旧记录不追补决策。
- `archive_v=1` 在开始行声明物体数。正式结束前按物体写 O.reset 汇总，中断另写试次级 O.lost。最后一行 O.reset 的 reason 为 archive，含结束状态、原因和两份文件的行数。快照仅在导出副本附加末行，不改变运行中 seq，不带结束汇总。不同副本分别审计，不能拼接。报告检查行数、顺序和记录间一致性，不能证明文件来源真实性。
- 目录写入失败后，当前 InteractionLab 持有待重试的快照和正式归档。ExportQueue.SaveSnapshot 在点击时保存文件名、末帧及两条 UTF-8 流的尾块和截止位置，后续写入不改变早期副本。各尾块只指向更早的块。保留旧快照无需复制整份日志，也不会使后续分配的块无法回收。**重试导出** 和后续试次结束都会重试。一次写入失败不会阻止其他试次落盘。关闭场景、组件销毁、进程崩溃或域重载仍有丢失风险。长时间无法写盘时避免积压过多试次。

- 运行 `report.py <快照目录> --archive <正式目录>` 时，两者均须通过独立校验。文件逐行比较，允许 UTF-8 BOM 和换行风格差异。快照末行不属于共享序列。截止步同一步的停止和收尾记录可以只在正式文件中出现。末帧同一步时须相等，较早的帧不能超过终态的累计掉落、穿入峰值或最长持续步数。配对结果仅说明两份记录一致，不能证明输入来源。单份报告也会拒绝重复字段和非有限数值。

### 中断与最后观测

- 新桌面试次向 Trace 传入物体配置和对应的 Transfer 实例。声明 `frame_v=1` 后，快照或封存时才生成 `last_frame`。队列重试使用封存时的文本。首步前为空，旧文件无此字段时不推测步内测量。物体的 `placement_current` 与 `placed` 分别表示当前放稳和本次已经得分。
- 对有归档标记的记录，报告从第一次清理前的事件提取 `last_observed_holds` 和 `last_handle_side`。有 `jaw_v` 的正式归档要求 T.reset 在逐物汇总之前且手侧匹配、夹持清零。不得用 T.reset 推断主动松夹。旧版无末帧时只能复核已有事件。
- 非静默桌面试次增加 `feedback_stop_v=1`。每个试次只接受一个同模式观察器，停止后禁止重建或追加 H 事件。H.stop 是该反馈流的最后一行，只用于追溯，测量值和延迟为空。TrialEnd 表示随试次结束，TrackingLeft、TrackingRight、TrackingBoth 表示失追，StaleFrame 表示整帧过期，User 和 Disconnected 表示主动停止和断开。停止步号沿用可接受的最近步，过期帧不能使时钟倒退。其后 O/T 可继续。上述原因均有离线注入测试。
- 超过 2 mm 的有限穿入每个连续区间只记录一次失效。缺测、非有限值或漏步中断区间。失效记录保留可用间隙，代理值为空，不生成请求。正常接触恢复时重新累计两步。
- 旧工具若不识别 H.stop，请用本分支的 report.py 读取。保留原文件和完整的两个流，勿删行或仅拼接末帧。判定目标为日志与内部求解状态的一致性，无法单靠日志确认 Unity 实际轨迹或接触。

## 本地恢复和验收

```bash
git fetch origin r4/interaction-tool-haptics r3/b-desktop-1710
git worktree add --detach ../NL-OTH-review origin/r4/interaction-tool-haptics
cd ../NL-OTH-review
git rev-parse HEAD
git diff --check 6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5 HEAD
python Tools/R4Interaction/check.py
python -m pytest -q
```

先只读核对本地未推送的 NLObjectLab / NLToolLab，避免覆盖。按 [README](README.md) 打开场景。用 Unity Test Runner 或关闭编辑器后运行下面命令。UNITY 指向指定版本编辑器。每次保存独立 XML 和日志，确认测试数大于零，检查失败和跳过。全量回归时移除 testFilter，分别在基线和开发提交上运行，保留原有测试的场景与材料。

```bash
"$UNITY" -batchmode -projectPath "$PWD" -runTests -testPlatform EditMode -testFilter Neuralife.R4Interaction.Tests -testResults "$PWD/../oth-edit.xml" -logFile "$PWD/../oth-edit.log"
"$UNITY" -batchmode -projectPath "$PWD" -runTests -testPlatform PlayMode -testFilter Neuralife.R4Interaction.Tests -testResults "$PWD/../oth-play.xml" -logFile "$PWD/../oth-play.log"
```

先用桌面模拟运行一次快照、正常结束及暂停中断，分别用 report.py 审计，并配对快照和归档。核对新试次 ID、空闲约束、转动积木时的入圈指示，以及重复快照不会改变步号。优先实测左右杯抓取姿态、夹头连续碰撞、低速滑移、松夹留柄和二次装盘。两颗同类物体、两个种子均保留失败样本。检查 12 件布局下掌面读取和记录的帧耗时。在未取得实测前，不宣称操作成功率或实机支持。旧五项、双手交接、掌内操作及暂缓的真机项目详见 [TEST_REPORT](TEST_REPORT.md)。Win64 打包和操作截图留给具备 Unity 的本地环境。

回退时结束试次并打开原 PhysicalGraspLab.unity。整体验证可直接使用独立基线工作树，不覆盖当前修改。若已在集成分支应用这些提交，先以 Git 日志核对范围，按反序撤销 NL-OTH 的提交，保留其他人改动。无需强推或改写历史。
