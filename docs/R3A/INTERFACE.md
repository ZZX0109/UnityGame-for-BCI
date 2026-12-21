# r3/1 交接与现场检查

## 交接边界

工作根优先读环境变量 `NEURALIFE_R3_ROOT`，未设时使用 `%LOCALAPPDATA%\Neuralife\R3_20261221`。命令中的 `--root` 指向这一层。A 仅用 `A`，读取 `B/outbox` 已封存批次，按需独占创建 `locks/lsl.lock`。锁已存在则本次停止用流，先做离线工作。不得清除非本进程的锁。原 Unity、SDK、设备、标签和原始 EEG 不在 A 写入范围。

```powershell
& $p -B -m Tools.R3A validate --input $inputB
& $p -B -m Tools.R3A reconcile --root $root --batch A1709-B03 --input $inputB
```

收到新批次时，将 `$inputB` 改为最终目录，先 validate，再用唯一编号执行下列命令。已关联的批次只能复核，不能二次发布。提交 A 源码后再生成交接快照。

```powershell
$batch = "A-$(Get-Date -Format yyyyMMdd-HHmmss)"
& $p -B -m Tools.R3A publish --root $root --input $inputB --batch $batch
& $p -B -m Tools.R3A reconcile --root $root --input $inputB --batch $batch
```

B 包需含 `manifest.json`、`events.ndjson`，可带 `motion.ndjson`。清单按 B1710-03 的格式提供 schema、producer、source_commit、batch_id、input_batch_id、clock、calibration_generation、command、trials 数组及 files 数组。files 逐项提供 path、bytes、sha256、records。仅同目录文件，拒收越界路径、部分目录、缺件、额外文件、重复事件键、时间或序号异常、试次关联不符。A 回传 decisions.ndjson、metrics.csv、quality.json、README.md。所有文件在同卷 .partial 目录写完并自检，再原子改名。B 的评分仍由宿主事件决定。接收方用输入清单摘要、批次、全量指标和决策内容对账。

当前 `A1709-F01` 为附件夹具，`A1709-B02` 为仅事件，`A1709-B03` 为事件和模型腕点。后两者均无独立注视流或意图流，空决策文件是可追溯的缺测结果。按原清单可追溯生产提交。切回旧算法时在独立检出上复核该版本，禁止覆盖已有快照。

## 最小采样请求

- 公共键为 session、trial、stream、seq。逐试次逐流从 0 递增。t_us 为整数微秒，保留 raw_time、raw_unit、raw_clock、alignment。相同事件时间允许并列，同一轨迹点严格递增。异钟先在生产端提供可审计映射、误差与代次，未知时拒绝联合确认。
- 每试次给 task、scene、object_id、hand、retry、source、nature、assist、tracking_quality、valid 和具体原因。辅助按实际送达记录，例如 none、practice_close、glove_preshape、gaze_highlight、fixed_wrist、display_hold。未记录的重试不推断为零。动作手和同时记录的两只腕分开。
- 同钟事件最少包括 cue、reach_start、first_contact。持稳、放置、掉落、主动释放、丢失、物权改变、Return、End 分别保留。仅在明确记录 verified_grip_mismatch 时归因手型，否则标未知。
- 每侧腕用独立 stream，point=wrist、frame、p_m 三维米制位置、hz、有效性和实际定位来源。尽量让事件边界也有采样点。若宿主每物理步一帧，保留实际时间和 step。无效点保留 seq 与原因。需要目标趋近判断时，在动作前为所有可见物体记录同坐标系 targets_m 字典。不得只提供正确目标。
- 稳定性需要物体相对手坐标 object_in_hand_m、同一物体标识和连续 depth_mm；没有手内相对姿态时不从世界坐标推断滑移。双手用 support_start / support_end。关节范围需要独立角度流的 axis_definition、calibration_id、angle_deg、hand、nature。缺失不从腕点补肘角，头显偏航不代表躯干。
- gaze 样本用 target_id，未命中为 null。intent 用 command、score、model。EGH 在 CLOSE 之前取同手最近两个腕点，限定 250 ms 历史，间距及末点年龄均 ≤150 ms，要求距该物体变近。EG 使用 800 ms 连续注视、150 ms 新鲜度及 CLOSE 后新样本，触发一次。后续接触、持有、评分不进门控。输出只允许 preview_only=true。ref 关联原始事件键，候选和确认时间分别保留。示例见 tests 中四个固定 NDJSON 与运行生成的 examples.ndjson。
- 只有真实配对并通过时钟审核的批次可选传 `report --labels 文件.ndjson`。标签必须按 session、trial 唯一，另含匿名 subject、clock、synchronized_measured=true、command、target_id、onset_us 和不重叠的 valid_rest_us 区间数组。时间同 t_us，区间左闭右开，静息只计有效且标注部分。合成和预设数据不予评分。分人在会话内按条件汇总，输出 paired.json。对没有有效输入的条件仅报覆盖，不能推断收益。

## 接入验收单

1. 使用 `& $p -B -m Tools.R3A probe --root $root --out "$out-probe"` 仅读本机 LSL 头并报告数量，默认不打开任何源。研发机扫描结果为 0 路。`site_sim.py` 用隔离的合成 61 路固定源检验真实 liblsl 和接入类，模拟结果与设备分开。
2. 团队批准后，复制 `Tools/R3A/site.example.json` 至受控的 A 私有目录。填写授权引用、kind、精确 source_id、设备名、采样率、通道有序列表、单位、参考电极、布局版本、标定代次、时钟与误差，复核后才启用只读开关。配置不可提交。不得将未知单位映射为常用单位。
3. `& $p -B -m Tools.R3A live --root $root --config "$a\private\site.json" --out "$out-live"` 只读已配置的本机流，限时 1–60 秒。EEG 或 EMG 返回通道×时间 SignalBlock，诊断仅写 source-times.ndjson、health.json、read-only.json，原始数据不落盘。Intent 单列类别只生成隔离意图及 E 预览，不算脑电解码。硬件模型默认禁用，必须另做电极、参考与受试者标定以及离线验证。当前没有厂商私有 SDK 配置。
4. 断流、溢出、换源或时间倒退时撤销候选。重新建立连接使用新会话，检查时序、坏值与两秒重新积窗。没有设备样本计数时 first 是接收计数，精确丢失为 null，时间间隔的估算另列。保留 LSL 原始秒时间，真实设备纳秒未知时 device_ns 留空。
5. 经批准的现场采集必须另外对齐眼动、命令与腕点，保存每次对齐方法和误差。未知映射时只能单流查看。跨机只报局部分段与可实测 RTT。USB / PC2 / PICO、真实传感器、同步标注和动作执行均未在 A 线上验收。禁止动作写入。设备配置或新快照到位后沿以上命令续验。
