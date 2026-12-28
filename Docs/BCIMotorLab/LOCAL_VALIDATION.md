# 本地验证

在仓库根目录执行。以下以 Windows PowerShell 为例。先按 [README](README.md) 创建 Python 3.12 虚拟环境和本地 `BCILocal` 目录。可用 `git status --short --branch` 检查试次前后的工程变更。

## 一、输入准备

### 合成

```powershell
$py = ".\.venv\Scripts\python.exe"
& $py -m Tools.BCIMotorLab synthetic BCILocal/sim.motor.jsonl --seconds 20 --scope
```

使用 **合成 EEG**。如已有 32 路模拟器 NPZ，可将 `--seconds 20` 换成 `--input BCILocal/signal.npz`。拒绝把模拟器文件交给 Ofner 模型。单独的 events.jsonl 保存真实生成事件，禁止将它当成信号或意图文件。

### 已授权的历史原始 EEG

只在本地使用授权的 Ofner MI 训练文件。按原命名存入单一目录，例如 `motorimagination_subject2_run1.gdf` 至 `motorimagination_subject2_run6.gdf`。评估文件单独放置，建议使用未参与训练的 R09 或 R10。训练和评估不能是同一文件或其复制件。转换格式后的重复内容仍需人工排除。命令不会下载数据或持久化权重。

```powershell
& $py -m Tools.BCIMotorLab recorded BCILocal/trial.motor.jsonl --train BCILocal/MI --subject 2 --input BCILocal/motorimagination_subject2_run9.gdf --method tangent
& $py -m Tools.BCIMotorLab recorded BCILocal/base.motor.jsonl --train BCILocal/MI --subject 2 --input BCILocal/motorimagination_subject2_run9.gdf --method M1
```

Unity 选择 **历史原始 EEG**，加载生成的意图 JSONL。仅在本地允许保留 EEG 时加 `--scope`。不能用异步决策次数计算原始提示试次的准确率。

| 原始格式 | 已支持的布局 |
| --- | --- |
| GDF 2.x | Ofner 头部，前 61 路与 EEG 名单严格同序，每秒 512 样本。单位码 0 / 512 单独保持原量纲，4274 / 4275 由 MNE 归一化。 |
| EDF | 同采样率、已知单位的纯 EEG 通道，无额外混合通道。由 MNE 读为 V。模型入口仍须符合 61 路 512 Hz。 |
| CSV | UTF-8，第一行为 `time_s,valid,C3,...` 格式，实际通道必须为对应整套有序名单，值为 µV。时间从 0 起，valid 取 0/1。另传 `--hz 512` 或合成域 `--hz 250`。 |
| NPZ | `signal_uv` 为样本 × 通道，另有 `valid` 一维掩码、`channels` 字符串数组、`sample_rate_hz` 标量。拒绝 pickle。 |
| 原始 JSONL | 每块含 `schema,synthetic,session_id,sequence,first_sample,sample_rate_hz,channel_names,valid,values_uv`。两个序号从 0 开始，时间优先二维数组。模拟器为 `neuralife.synthetic-eeg/1.0.0` 且 synthetic=true，历史为 `neuralife.raw/1` 且 synthetic=false。 |

禁止对错序、缺失或未知单位的通道做猜测性补齐。失败时核实源文件、参考电极、采样率与单位。训练文件不齐时可先跑合成、预设及外部意图。

### 真实历史预测包

如有 R3 完整对账目录，保留 `run9` 和 `run10`，各含 `reconcile.json`、`unity.jsonl`、`export/provenance.json`、`export/PRED/PourMilk.csv` 及 `experiment/{summary.json,predictions.csv}`。可执行以下命令，输出目录必须尚不存在。

```powershell
& $py Tools/R2/stage_sdk_history.py BCILocal/verified Replays
```

也可沿用已核验的旧 Replays 包。Editor 将 `Replays` 放在工程根，Player 放在程序旁。必须同时具备 manifest.json 和 R09、R10 的 CSV、JSON。检查双轮摘要和每轮 18 条决策。任一轮缺失或损坏均停用。使用原面板 **历史 EEG** 确认只有 Elena 运动，再进入 **BCI 运动控制实验台 → 历史预测 R09 / R10** 检查三手。缺失历史包时不要生成仿冒包。

### 外部解码

以下三行仅用于验证接口，保存为 `BCILocal/external.jsonl`。外部算法应每 25–250 ms 给出一个心跳，每条新决策必须标记 decision。需要实际观察握拳时应在 STOP 前持续数秒提供连续心跳和有效 HOLD。

```jsonl
{"v":"neuralife.motor/1","session":"fixture","origin":"external","side":"right","model":"interface-test","seq":0,"tMs":0,"command":"REST","quality":"ok","decision":false}
{"v":"neuralife.motor/1","session":"fixture","origin":"external","side":"right","model":"interface-test","seq":1,"tMs":100,"command":"CLOSE","prediction":"CLOSE","score":0.8,"quality":"ok","decision":true}
{"v":"neuralife.motor/1","session":"fixture","origin":"external","side":"right","model":"interface-test","seq":2,"tMs":200,"command":"STOP","quality":"ok","decision":false}
```

```powershell
& $py -m Tools.BCIMotorLab external BCILocal/external.motor.jsonl --input BCILocal/external.jsonl
```

外部心跳可以省略 prediction、score 和 reason。若同一命令后续补回估计，必须与最近有效决策一致。STOP 必须设置 `decision=false`，不得含旧预测、分数或显示波形。质量 lost 时附非空原因。重复字段、乱序、截断和矛盾的心跳均导致文件校验失败。不要手动补造 STOP 或用零分代替未知。

选择 **外部意图**。可选的评估参考文件必须与输出同目录，名为完整文件名追加 `.targets.csv`，如 `external.motor.jsonl.targets.csv`。每行仅含毫秒和 OPEN / CLOSE / REST，例如 `0,OPEN`。无表头，时间严格递增，目标沿用至下一条。只由报告读取。换用生成标签、真实标注或任务计划时，应在实验记录中另存其来源。

### 实时只读适配

Python 的 `sources.Live` 需要场地提供的只读迭代器，输出 `Block("live", seq, first, hz, names, unit, data, valid, device_ns)`。seq 从 1 起，first 从 0 起，首样本时间须映射到同一主机的 `time.monotonic_ns()`，整块在最近 250 ms 内，推荐每次 64 样本。拒绝积压、未校准或使用 GDF 未定单位的模型。没有现成采集驱动。

选择 **实时只读** 并开始，复制新会话号。适配器应预先就绪，避免切换程序导致 Unity 失焦。调用 `Tools.BCIMotorLab.protocol.publish_live(source, model, session, show_scope=False)`。只向 127.0.0.1:17540 的虚拟实验台发布。不要连接执行设备。每次重新开始都要取新会话号。离开窗口、暂停或断开后验证旧会话无效。

## 离线检查异常终止与心跳

在项目根目录执行以下命令。Python 用合成数据构造断流和冲突记录。独立 C# 检查直接编译接收代码，仅使用临时文件和本机回环。两个命令均不需要启动 Unity。

```bash
python -m pytest -q Tools/BCIMotorLab/test_integrity.py Tools/BCIMotorLab/test_decoder.py
python Tools/BCIMotorLab/run_csharp.py
```

`run_csharp.py` 还在临时目录生成 384 份 61 路、512 Hz 记录格式的随机短流，均止于预热阶段。检查输出 `384 recorded-format stops and 6 off-clock mutations`。这只验证数据读取和终止时钟。另在 Python 以随机夹具训练 M1 与 tangent，在 2000 ms 取得首次决策、2125 ms 复核心跳、2188 ms 分别检查正常结束与无效采样。两种终止均应保留一个有效决策，STOP 本身无预测值。未使用个人脑电或设备。

单片多步专项运行 `python -m pytest -q Tools/BCIMotorLab/test_live_bursts.py`，预期 92 项。先保留 0、1、31、63 个采样，再用一个分片补齐两步。各步均可单独达到 250 ms，任一步超过 1 ns 时仅保留其前缀。检查同毫秒决策和心跳、发送时钟回退及末点缺测。独立 C# 的 `LiveBurst` 另用内存包核对接收端，到达年龄 250 ms 仍有效，251 ms 应停。超时后不得通过补包恢复。

排队停止复测包含在 `python Tools/BCIMotorLab/run_csharp.py`。预期 `queued stops=26, incorrect causes=0, incorrect evidence=0`，另有 5 项排队心跳对照。仅使用合成包、本机回环和内存，不连接设备。检查 2000 ms 决策尚未执行时就收到 2001 ms 正常结束或 2125 ms 缺测停止。已过期的决策应保留 stale_live。正常结束、异常停止和错包都必须立即锁止，决策数仍为 0。

同一命令还应输出 `multi-heartbeat stops=165 wrong causes=0 wrong evidence=0 exceptions=0`。本机合成首包为 0 ms 的 REST，两个心跳在 125、250 ms。分别与首包同批、首包处理后同批、跨两次轮询送达。第 25 ms 轮询提前收到 251 ms 正常结束或 252 ms 信号异常时，均立即停止。验证 5 种心跳前缀与 11 种末尾事件组合。前序心跳已变更估计时，即使后续出现空包或错手 STOP，也应保留 heartbeat_changed，不产生动作、眼动确认、预测值或派发延迟。无有效来源时，来源序号和时间均应为空。

运行 `python Tools/BCIMotorLab/run_csharp.py`，查找 `idle polls=192 causes=0 evidence=0 stale reports=0 replay checks=0`。用例在首包或已确认 CLOSE 后将接收 UTC 前移 40 ms 并空轮询，下一次本机时间变化为 −1、0 或 +1 ms。回退应立即锁止，时间相等可以继续，未到期的心跳不提前执行。还应看到以下检查通过。

- `empty polls` 两项覆盖来源时间间隔恰好 250 ms 和 251 ms。重复轮询不能刷新断流时限。
- `same-file replay` 将同一个临时合成文件打开两次。上一次的决策和停止回调不能改变当前试次的目标、时间轴和终止状态。这组目标由独立评价文件提供。

运行 `python Tools/BCIMotorLab/run_csharp.py`，核对 `regrip evidence=108 timing=0 scores=0 pairs=0 exports=0`。400 ms 再次闭合，425 ms 顺向响应。450 ms 的正常抓持记完成耗时 50 ms。如果该路同时报告脱落、几何失效或两项之一未知，等到 475 ms 反馈有效才记 75 ms。450 ms 提前停止时故障路的完成时间应为空。525 ms 停止组在 500 和 525 ms 连续缺两步。两种停止均应撤销旧辅助对照，重复导出的 CSV、JSON、HTML 内容分别一致。

运行 `python Tools/BCIMotorLab/run_csharp.py`，核对 `release overlap=128 stale=0 controls=0 terminals=0 exports=0`。从张手实际派发步起算，25 ms 时三路均确认释放，50 ms 时第二、三路恢复抓持，75 ms 时仅第三路再次明确确认释放。完整且无缺测的对照中，第一、三路可在 100 ms 时计成功。第二路即使回到张开区间，也不能沿用旧确认。第二次闭合的仿真步为 2525 ms，比较该步写入前接管与写入后停止的结果。

运行 `python Tools/BCIMotorLab/run_csharp.py`，核对 `dispatch gaps=168 lost=0 inflated=0 clocks=0 exports=0`。以源指令 2000 ms、派发延迟 75 ms 为例。即使遗漏 2025 和 2050 ms 的报告回调，只要从 2075 ms 起完整观测到抓握和释放，仍可计成功。2100 ms 的首次响应记为 100 ms，2225 ms 的首次抓持记为 225 ms。如果漏掉 2075 ms 起的五次回调，2200 ms 的心跳不能代替首帧，后续释放也不计成功。提前停止组在收到该心跳的当步停止。该专项只向内存队列写入合成包。

运行 `python Tools/BCIMotorLab/run_csharp.py`，核对 `gap response=504 stale=0 timing=0 controls=0 terminal=0 exports=0`。动作在 300 ms 开始。250、275 ms 缺测后，恢复样本建立参照，350 ms 时变化 0.01 不足以确认响应，375 ms 首次达到门槛，记录 75 ms。仅 300 ms 缺测且前一步有闭合度时，325 ms 的有效变化可记为 25 ms。连续观测时允许实测 0 ms。脚本在临时目录检查提前停止与完整试次的三种报告。

在同一次运行中核对 `off-grid response=1440 timing=0 scores=0 evidence=0 exports=0`。以 301 ms 再次闭合为例，若 300、325、350 ms 没有写入报告，375 ms 首个恢复帧记录 351 ms 的 HOLD。此时只有参照，响应列应为空。继续到 400 ms 才能确认响应，耗时 99 ms，425 ms 完成时耗时 124 ms。若在 375 ms 手动停止，两次导出均不得出现未来的响应或完成。另有 275、300 ms 漏记但 325 ms 起完整观测的对照，用于核实新一轮抓握可以独立成功。

运行 `python Tools/BCIMotorLab/run_csharp.py`，核对 `coverage rounds=36 peaks=0 exports=0 pairs=0 writes=0`。第一轮只有 grip 为空、第二轮整路为空时，完整试次的缺测模型应显示整路 3 步、抓持 2 步，代理穿模峰值 1.5 mm。交换顺序后分别为 2 步、3 步、2.5 mm。模拟脱手均为 1 次。850 ms 停止时第二段仅观察到 2 步。计数只描述输入到报告的观测完整性。

运行 `python Tools/BCIMotorLab/run_csharp.py`，检查 `interrupt exports=84 exceptions=0 changes=0 terminal=0 gaps=0`。在 275 ms 停止的组中，缺测模型于 125、150、175、250、275 ms 缺失，合计 5 步，最长连续 3 步。275 ms 同时记录活动帧和停止帧，后者不计缺测。停止前和停止后使用各自目录，连续两次导出的停止报告内容应相同。

运行 `python Tools/BCIMotorLab/run_csharp.py`，核对 `masked stop controls=0 commands=0 clocks=0 metadata=0`。四项依次为相同输入误拒、指令不同比较误配、相差 1 ms 误配、元数据不同误配。终止时间固定在 725 ms。SDK 多条组在最后一次决策和 STOP 之间加入固定 REST。替换为不同输入时，原有对照值应清空，STOP 仍无预测。无需提供个人数据。

历史停止和缺测专项随 `python Tools/BCIMotorLab/run_csharp.py` 运行，预期 `history stops timestamps=0 1ms=0 sequence=0 controls=0 errors=0 exports=6`。701 至 725 ms 的 25 个合成末点都在 725 ms 执行，核对原始终止时间与序号。按 325、350、375、400、425、475 ms 六个位置，依次从三路模拟观测中移去一路，分别检查旧支撑维持和实际重新抓握。400 ms 时还要复读临时 JSON、CSV 和 HTML。

再次闭合专项包含在 `python Tools/BCIMotorLab/run_csharp.py` 中。核对 `reclose 48 retained=0 timing=0 recovery=0 pairs=0 localStops=0`。三路模拟状态分别保持旧支撑、已松开但未完全张手、已松开且完全张手。观察 300 ms 的 OPEN、REST 或 REJECT 后在 400 或 500 ms 再次闭合。持续持有不应出现第二次完成，另外两路新抓握完成时间均为 75 ms。20 对本地停止均应有一条终止帧，配对结果为空。

用 `python Tools/BCIMotorLab/run_csharp.py` 核对双轮抓握。应看到 `grasp rounds 48 counts=0 timing=0 pairs=0 source=0 stale=False gaps=0`。两轮从 100、700 ms 开始闭合，分别在 50 ms 后响应、225 ms 后取得抓持。每轮可在 HOLD 后再次发出 CLOSE。脚本改变辅助开关及三路反馈，核对请求分母、缺测、掉落和辅助对照。另查 7 个共同缺帧位置、不同指令下撤销旧配对以及 JSON 和 HTML 导出。另外应看到 `independent drop evidence across 24 paired rounds, errors=0`。三种输入分别为整轮无脱落标志、脱落时缺抓持读数、两帧脱落之间缺一次标志，配对后的脱落计数依次为空、1、1。全部使用 SDK 的 SIM 测试序列，无需脑电数据或设备。

报告重复写入复测包含在 `python Tools/BCIMotorLab/run_csharp.py`。预期看到 `report writes=30 reference frames=4151 exports=90 summary=0 frames=0 events=0 terminal=0` 和 `repeated preset steps errors=0`。每组保留一次正常写入的对照报告，再向另一份报告注入重复、冲突、超前、迟到、复用或同毫秒停止回调。自动比较汇总、逐帧数据、事件和终止状态，并逐字节比对 frames.csv、results.json 和 report.html。所有临时文件由测试程序生成并清理。

停止顺序复测同样运行 `python Tools/BCIMotorLab/run_csharp.py`，预期看到 `stop ordering=96 causes=0 active=0 source=0 fields=0 repeated=0 backwards=0`。测试只改变内存时钟。2000 ms 已确认的 CLOSE 应保留在历史帧。若会话从 2075 回退到 2050 ms，终止时间应为 2075，rejectedMs 为 2050，sourceMs 为 2000。若接收或派发时本机 UTC 从 10050 回退到 10025，终止原因为 live_clock_reversed，rejectedMs 为空。若手动停止先发生，则后续数据报不得被读取。程序自动回读临时 JSON、CSV 和 HTML，核对终止帧、来源和原因。

时限复测也包含在 `run_csharp.py`。新增检查直接传入内存数据报和可控时钟，不创建套接字。预期 `queue boundaries=216 wrong causes=0 action errors=0 evidence errors=0 delay errors=0`，另有 10 行 `receipt/dispatch UTC` 通过。完整命令还会执行已有的本机回环。

1. 预热至 1875 ms，送入 2000 ms 的 CLOSE。分别使上一包来源时间间隔和当前包龄为 249、250、251 ms。有效前缀且仅有一个到期包时，两者均未超时才允许执行。
2. 追加 2125 ms 的有效心跳、分数漂移心跳或信号丢失心跳，对照无终止、正常终止和异常终止。即使心跳尚未到执行时刻，已知异常也须阻止 CLOSE。多个同时到期的有效包不得补执行。
3. 单独控制 UTC 入队与派发时间。在 9100 ms 收到 sentMs 为 9101 的包，即使派发时钟前进到 9250 ms 也不能使它生效。派发时 9000 仍在时限内，8999 已过期。复核报告来源、动作、终止原因及派发延迟。

发布时效专项运行 `python -m pytest -q Tools/BCIMotorLab/test_live_freshness.py`，预期 93 项。时钟和套接字都换成内存替身。检查片内起步、分片拼接、编码延迟、发送前时钟倒退以及波形开关。在新增样本年龄恰好 250 ms 时允许决策或心跳，超出 1 ns 就拒绝。合法末片包含缺测点时可见一次 2250 ms 的 STOP。若该片已过期或末点来自未来，最后一条应为 2125 ms 心跳。

时钟专项运行 `python -m pytest -q Tools/BCIMotorLab/test_live_clock.py`，预期 90 项。使用生成的 61 通道 512 Hz 序列、虚拟时钟和内存发布替身，无须设备。首包在 0 ms，首次决策在 2000 ms，重复心跳在 2125 ms。末片首点若与前片末点重合，即使同时出现无效标记也应拒绝该片，不得多写 STOP。上片最后一点之后 1 ns 属于允许的边界，合法时钟下比较缺测、NaN 和有效性标志的逐包结果。

数组与有效性专项运行 `python -m pytest -q Tools/BCIMotorLab/test_array_validity.py`，预期 82 项。数据由程序生成，live 只构造内存 Block。对照同一信号用 NaN 和遮蔽电极标记缺测时的逐包结果。末片同时出现缺测电极和未知有效性标记时应拒绝整片。按单点拆分，若后一片才有未知标记，应保留前一片已确认的 STOP。

数值边界复跑 `python -m pytest -q Tools/BCIMotorLab/test_numeric_limits.py`，预期 83 项。包括原生 GDF、V 与 uV、负边界、最大有限浮点数、越界前后另有失效标记、非展示通道、显示开关及 CSV 后续坏行。积累满一秒采样后才检查频谱，尾部切分不改变包序列。原始幅度越界取第一处采样时刻，仅频谱异常取窗末时刻。恒值与频谱异常同时发生时应报 `flat_channel`。

CSV 与分片对照可运行 `python -m pytest -q Tools/BCIMotorLab/test_csv_boundaries.py`。预期 40 项，含两个采样率各一个 600 秒合成时限对照。比较逐包决策、波形、频谱与末包。正常行内缺测或 valid=0 时，应保留首个异常点。若同一行的时钟、列数或格式损坏，应拒绝输入。STOP 只说明已消费的前缀通过相应校验，不能用来证明文件余下内容完好。

分片异常专项可运行 `python -m pytest -q Tools/BCIMotorLab/test_fragment_faults.py`，预期 123 项。模拟 250 Hz 和记录格式 512 Hz 均使用程序生成的信号。第二个分片同时含错误序号和无效点时，检查命令行拒绝写出文件。同片内在缺测前后插入布尔值或带引号的数字，也应拒绝该片，不能记为正常信号丢失。合法分片的第二点先失效时，应分别在 1116 ms 和 2133 ms 报 `invalid_signal`。末尾追加的损坏行不应被读取。

末块跨分片专项可运行 `python -m pytest -q Tools/BCIMotorLab/test_integrity.py -k fragmented_terminal`。两项参数化测试覆盖 250 Hz 的 1 至 24 点和 512 Hz 的 1 至 63 点短块。整段输入、跨块切分、尾部逐点输入的完整协议序列应一致。末窗恰好恒值一秒应报 `flat_channel`，少一个恒值点应报 `end`。末点无效或中间 NaN 应在首个无效点报 `invalid_signal`。

在 `python Tools/BCIMotorLab/run_csharp.py` 输出中检查 14 行 `fragmented tail`。250 Hz 下 flat、invalid、short、power 的末点为 1148 ms，中间 nan、range 或 masked 为 1128 ms。512 Hz 分别为 2188 和 2158 ms。每 25 ms 推进一次的报告要保留原采样时间，末包无预测或分数，停止后不能重放旧包。

时限专项可运行 `python -m pytest -q Tools/BCIMotorLab/test_integrity.py -k deadline`。每种采样率都以离线随机信号模拟完整 600 秒，实际运行无需等待十分钟。最后一秒整段恒值应得到 `flat_channel`。在相同恒值窗的最后一点同时标无效或遮蔽一个电极应得到 `invalid_signal`。全程正常应得到 `duration`。四种情况均只产生一个末尾 STOP。独立 C# 输出中分别核对 `250 Hz final flat window beats deadline`、`512 Hz final flat window beats deadline` 与相邻采样边界。

正常 36 秒合成示例应显示 `termination.status` 为 ended，末包在 36001 ms，独立决策 176 次。带明确无效样本或恒值通道的流显示 signal_loss，保留此前的有效决策。收到 STOP 后继续发送旧包的合成用例必须保持停止。旧版异常文件若保留了预测分数，新校验会拒绝，保留原文件并从原始信号重新解码。

## 离线阈值和融合预览

不需要 Unity 或硬件。以下命令在仓库根目录运行。示例仅需 Python 测试依赖。

```bash
python -m Tools.BCIMotorLab.evaluate --demo --out evaluation.json
python -m Tools.BCIMotorLab.evaluate --input BCILocal/demo.motor.jsonl --out coverage.json
```

第二条使用原始信号经过本项目解码后生成的 synthetic 或 recorded JSONL。没有标签时仍输出独立决策、接受、拒判和覆盖率，正确率和校准误差保留 null。若有与该会话匹配的独立目标表，追加 `--targets 文件 --label-source synthetic`。人工标注和任务计划分别使用 annotation、plan。合成流可用 synthetic，历史信号可用 annotation，任务计划在两种输入中均可用 plan。表格无表头，列为毫秒、OPEN / CLOSE / REST，时间严格递增。第一条之前不作对错判定。标签由评估器在预测结束后读取，不传给解码器。

目标、眼动和校准参考文件都支持在原有两列前加会话号。三列模式逐行精确匹配对应 JSONL 的 session，一个文件内不能混用两种格式。报告中的 `reference_binding` 按输入表注明 `session` 或 `time_only`，不会导出会话号。两列模式仅能核对时间，仍需确认表与试次的对应关系。

以下示例中，session 为 demo-a。第 1000 和 1200 毫秒的决策可评为 OPEN，第 1400 至 2000 毫秒之间没有可用标签，第 2000 毫秒起评为 REST，第 2200 毫秒起无标签。第二列为时间，最后一列留空会终止当前标签。未提供结束行时保持原行为，最后一个标签持续到 STOP。校准参考表遵守同一规则。

```csv
demo-a,1000,OPEN
demo-a,1400,
demo-a,2000,REST
demo-a,2200,
```

- 可选 `--gaze gaze.csv` 使用同一时钟的两列无表头文件，分别为毫秒和正整数目标编号。第二列为空代表丢失。相邻有效观察间隔最长 200 ms，连续驻留至少 800 ms，且连续两次独立 CLOSE 决策达到 0.60，才记录单次预览。目标变更、过期或拒判会撤销对应确认。不会修改任何指令。
- 可选 `--calibration 另一会话.motor.jsonl 另一会话.targets.csv` 只对最高分类分数进行等序回归。必须属于相同输入域和模型，使用独立会话且目标文件分开。工具拒绝同一会话、完全重复的决策流，以及两组数据中连续至少 20 次类别和分数均逐项相同且分数有变化的片段。该检查不能证明来源、受试者或原始窗口独立，较短重复、恒分数段或有舍入差异的片段可能无法检出。请使用预先分离的训练、校准和测试集。原阈值不会自动调整。
- 评价 JSON 不含原始波形或完整参考表。眼动事件含目标编号和相对时间，按研究资料本地保管。

## 二、执行测试

```powershell
& $py -m pytest -q Tools/BCIMotorLab
& $py Tools/BCIMotorLab/regression.py --urdf Library/RH5DG2-source/right.urdf
& $py Tools/BCIMotorLab/run_csharp.py
```

全套脚本用各自的原始命令行入口运行旧测试。严格审计使用 `G2Sources.json` 钉住的 URDF，可按已有 Tools/InspireG2/fetch_model.py 说明准备到本地缓存。无该文件时脚本明确跳过 12 项。历史打包默认用临时替身，有获准材料时追加 `--history-root BCILocal/verified`。纯 C# 需 .NET 8 和空闲的本机 UDP 17540 端口。先关闭实验台实时监听。

## 三、Unity 本地验收

Unity Hub 加载工程时需能获取 manifest 中的 PICO OpenXR Git 依赖。使用 Test Runner 的 EditMode 和 PlayMode 分别跑 `MotorGateTests` 与 `MotorLabPlay`，然后跑两套 InspireG2 程序集。也可关闭正在使用本工程的 Editor 后执行以下命令，按本地安装修改路径。

```powershell
$unity = "D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe"
foreach ($mode in @("EditMode","PlayMode")) {
    $assembly = if ($mode -eq "EditMode") { "Neuralife.InspireG2.EditorTests" } else { "Neuralife.InspireG2.PlayModeTests" }
    $argsLab = @("-batchmode","-projectPath",('"' + $PWD.Path + '"'),"-runTests","-testPlatform",$mode,"-assemblyNames",$assembly,"-testResults","BCILocal/$mode.xml","-logFile","BCILocal/$mode.log")
    Start-Process -FilePath $unity -ArgumentList $argsLab -Wait
}
```

检查 XML 中的实际完成状态、失败和跳过项，同时查看日志。PlayMode 要有图形上下文。不要只根据启动程序返回码判断成功。

- 在 Game 视图核查中文字体、波形与频谱更新、三相机、分数、拒判原因、时间线和导出。无 EEG 数据时不应出现合成占位曲线。
- 预设、合成、历史及外部来源分别试 0.5×、1×、2×。实时时钟固定 1×。对照停止后的三路空状态、失焦和手动接管。
- 圆柱试次检查三路 grip、released、dropped、geometry、穿透和实际腕高。即使某一路未抓稳也保留失败记录。辅助对照只接受连续两次完整、同输入且辅助相反的离线试次。
- 预设故障应计一次错误触发、一次拒判，随后超时。眼动预览不改变模型运动。核对 CSV 每 tick 三行、JSON 末帧无执行向量、HTML 无外部依赖。
