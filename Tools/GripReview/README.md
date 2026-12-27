# W02 取放与追踪复盘

[W02 双手穿入复测、同帧骨骼核对与 F9 只读调试面板](cross_palm.md) 提供默认关闭的显示实验及离线复核命令。

[取放阶段回放、配对复测、独立录像标注和 C++ 回归](transfer.md) 可通过 `python3 -B transfer.py --demo --out review-demo` 生成首个离线分析页。输出目录必须尚不存在。

在本目录使用 Python 3.9+ 标准库。基线为 `4b69a062b0a34c90993c6962a20e9cfa52281031`。当前 [TrackedDesk](../../Assets/VirtualHand/Experiments/BareHandFreedom/TrackedDesk.cs) 新增可选的倒奶模式抓取策略，默认关闭。详见 [运行开关、同输入测试与独立标注](guarded-pour.md)。Python 工具不修改 Unity、物理参数或输入日志。用获准脱敏副本离线分析，输出带有动作时序，同样应留在受控环境。

## 先跑人工合成夹具

```sh
python3 -B -m unittest -v
python3 -B grip_review.py synthetic.ndjson --out review-baseline
```

一个文件对应一场，文件顺序生成 S001、S002 等匿名编号。输出目录必须尚不存在。支持多个输入和 `--window 8` 设置事件前后文各 8 步，默认 4 步。每次请换新输出目录。

- `quality.csv` 先查每场记录数、其他格式行、缺步、重复和可分析组数。
- `first-release.json` 每个场次、来源、尝试、模式、物体一条。状态 observed 代表首次可见全解除，release_not_observed 代表曾持有但未观察到全解除，never_held 代表记录内从未持有。后两者的 firstRelease 为 null。owner 和 secondHolder 是解除前持有手，-1 无、0 左、1 右。contextEvent 对应下列 CSV 事件号。warnings 为整组警告，firstRelease.warnings 仅含解除边界警告及此前是否有缺步。
- `events.csv` 列出全部持有手减少的事件。两只手同时解除只记一件，换手或剩余手仍持有单列。只比较相邻物理步。程序原因从解除行读取，空值不回填。
- `context.csv` 按事件号查看前后指间隙、支撑、帧龄原始时钟及跟随误差。相对步 0 为解除或交接发生步。9999 间隙占位转为空。
- `summary.csv` 按来源、试次与物体等聚合事件数。此处没有误掉率分母，程序解除无法单独证明物体落地或使用者主动意图。

合成样本预期 4 组、6 条变化、5 次全解除、1 次仍有手持有、1 处缺步和 1 行去重。首次全解除依次为 5、13、16、null。第 17 步至 19 步有缺口，禁止推断第 18 步发生的动作。

### 输入协议

训练行使用 `schema=tracked-training/1`。source 必须为 XRHands/inferred、Unity/batch-simulation 或 synthetic/test。必填整数 step、attempt、mode、id、epoch、owner、secondHolder 与布尔 stale、scorePaused、trackedLeft、trackedRight。可选字段由 grip_review.py 的 EXTRA 白名单列出，缺失时留空。模式 0–6 对应倒奶、切土豆、开盖、套笔帽、端托盘、掌内转骰子、掌内移笔。按分组检查顺序和重复，相邻同一步完全一致才去重。冲突、倒序、其他训练版本或旧版缺字段直接报错。混合文件的非训练行计入忽略数。单杯 cup-motion/1 与桌面 assessment/06.1 不能作为训练行输入。不要用默认值填齐旧版字段。

### 追查解除

先核对缺步、epoch 变化、stale 和 trackedLeft/Right。再看指对、实体穿越、支撑与 anchorDriftMm。opened、tracking_lost、crossed_solid、opposition_lost、support_timeout、host_unconfirmed、spring_drift 均为程序记录。首次解除只表示在当前片段内第一次观察到该事件。要区分主动松手、意外与未知，需独立标注。

## 场景、版本与输入质量

```sh
python3 -B w02.py manifest
python3 -B w02.py training synthetic.ndjson --output review-baseline/audit.json
# 本地单杯日志需单独读取
python3 -B w02.py cup cup-log.ndjson
```

一次一个场次。审计文件新增时用 `--output`，省略时写标准输出。manifest 扫描当前 Git HEAD、ProjectSettings、Unity 包及 W02 日志标识。未关联部署包时 installedBuild 和 picoFirmware 保持 null。配置见 w02.json，可用 `--config` 传入有版本记录的副本。scenes 为指定源码的参考判据，guards 为评审前先冻结的候选目标。程序仅显示目标，不会给出合格结论或改动游戏参数。独立录像标注可复用 [R2 验证脚本](../R2/validate_labels.py)，需另外安装 NumPy，先核对字段及试次。

| 输出 | 解释与边界 |
| --- | --- |
| cup / motion | 复算 [单杯分类](../../Assets/VirtualHand/Experiments/BareHandFreedom/BareHandContactCheck.cs#L306-L318)。owner 为空直接 free。持有且杯底至少抬高 10 mm 记 lifted，水平至少 50 mm 再记 transported。以米为输入。ownerPinchMask 只核对当步是否存在拇食指两个掩码位。几何单测只复验进入候选，完整接触状态机与防重抓要跑 Unity 测试。 |
| training / objects | 按物体检查新增持有、交接、恢复及解除。PairBits 是 01、02、03、04、12、13、14、23、24、34 的十位指对掩码。support 为主手五指掩码。只有支持位包含整对且有确认位才标 confirmed_pair。跨 epoch、缺步及首步不推断新增持有。切勿把同一物理步不同物体的时长相加。 |
| hands | 各手按记录内的 physicsDt 计算有效时长占比及最长观测中断。任何步缺少有效时长则相应统计为 null，缺步不插值。失追、过期、时钟倒退、未来时刻、代次变化步无效。相邻步复用序号单列，复用一次不代表失追。callbackAgeP95Ms 用 observedAt 减 dynamicAt，只反映回调至观察的延时。 |
| handPropProxy | 对每只手使用有效物理步的 leftGapMm / rightGapMm。9999、过期、失追、明确 fresh=false 排除。负间隙是点或代理与物体接触，可能是正常加载。不能直接解释成网格穿入。 |
| handHandTipProxy | bare-check/2 有效 FixedUpdate 行的 crossGap 从米转毫米，-1 未测排除。同一步保留最小间隙。无时间步长时不报告持续时间。覆盖范围限于指尖。 |
| objectTableProbe | W02 默认不提供物体到桌面真实距离。支持单独测量后追加匿名 grip-table-probe/1 行，含 attempt、mode、id、step、epoch、valid、gapMm、可选 physicsDt。没有该来源时输出 null。 |

穿入的工作定义为有符号间隙小于负的 penetrationToleranceMm。报告可测数、超限数、比例、首次超限步、超限深度最近秩 P95 和最长连续超限毫秒数。标定前请将零容差仅作探索用途。

## 手追踪调试器

```sh
python3 -B hand_debugger.py --demo --output synthetic-hands.html
python3 -B hand_debugger.py --input contact-check-local.ndjson --output local-hands.html
```

在本地浏览器打开生成的 HTML。支持左右键逐帧、异常跳转、XY / XZ / ZY 投影、关节选择、图层开关和保存画面。若环境禁用本地 HTML，请在获准的本地预览环境打开。页面不加载外部库，不传输数据。建议仅导出短片段，所有帧都驻留内存。

格式对照 [ContactFrame](../../Assets/VirtualHand/Experiments/BareHandFreedom/BareHandDualArmRig.cs#L503-L549)。同一文件须为同一来源、构建、会话、试次与时基。tracked、preDisplay、corrected、model 分开投影。隐藏帧仅保留有效的原始追踪。无效关节与隐藏模型的代理深度不进入统计。手腕坐标轴来自追踪旋转，腕位置差为模型相对追踪腕距离。显示前后位移仅表示可视修正。帧龄按 time 减 receivedTime，150 ms 标记来自 BareHandTrackingSource，区别于训练物理步的 45 ms 规则。穿入统计需结合 w02.py 输出，两者的代理定义及时间单位不同。

合成演示应在 103 帧提示左手关节缺测，105 帧输入停更，108 帧右手模型隐藏，110 帧原点矩阵变化。两手各 12 条记录，各 11 条可测深度。画面不含设备编号、文件名或会话名。姿态轨迹本身仍属于敏感数据，请只用正式获准的脱敏记录。

[真机回归模板](device-check.md) 包含设备登记、双侧校准、对照动作和误解除标注步骤。软件工具和合成用例不覆盖 Unity 编辑器、PICO 部署、实测抓取效果或患者使用。

## 跨项目汇总

`first-release.json` 以 `gripPolicy` 区分明确记录的基线和杯壶候选。旧记录缺失时保留 null。同一试次物体组内发生策略变化时拒绝混算。可使用 [RehabReview](../RehabReview/README.md) 对照不同任务的摘要并运行三分支离线回归。

双手交叉与薄壁几何的合成对照见 [display_probe.md](display_probe.md)。
