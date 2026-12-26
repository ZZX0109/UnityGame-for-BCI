# W02 取放与追踪复盘

在本目录使用 Python 3.9+ 标准库。对照的运行时代码为 `4b69a062b0a34c90993c6962a20e9cfa52281031` 的 [TrackedDesk.Entry 与逐步写出](../../Assets/VirtualHand/Experiments/BareHandFreedom/TrackedDesk.cs#L944-L1110)。本工具不修改 Unity、物理参数或输入日志。用获准脱敏副本离线分析，输出带有动作时序，同样应留在受控环境。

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
