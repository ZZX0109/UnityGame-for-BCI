# 第 05 批 · 从 Ofner 公开 EEG 到 Unity

**单机已验证历史文件的在线节奏回放。** 可用于排查数据和通信问题。静息误启动、跨人表现和本人重训结果均不支持现场控制。无实体联动、患者测量或疗效结论。原始 EEG、逐试次结果、日志与个人资料均不进 Git。

## 范围和证据

2026-12-21，仓库 ZZX0109/UnityGame-for-BCI，独立分支 `r2/eeg-intent`，干净起点 `113958c13cdf008b5745fe67cf3497477cf9975e`。用 Git HTTPS ls-remote 核对，EEG 和附件另六个分支的远端头均吻合。眼动 da3d22f8、PICO a9814bb9、桌面 12e0ee67、灵巧手 29f4d3bc、手套 d75ab368、VR 手套 b2babbf6。未合并其他工程或修改 Game01–03。构建 b05-v1，Windows x64，Unity 2022.3.62f3c1，Python 3.12.10，依赖见 `Tools/EEGHand/requirements-b05.txt`。

原版 `r2_intent.py` 缺少模拟包时退出 1，指定旧版不支持的 `--pred-only` 退出 2。原版对缺少 ME 的目录还会在 MI 计算后继续查找 ME。现在可独立使用 MI。旧版 `r2_intent.py KIT EXP OUT` 仍保留。输出在项目外的 `R2-evidence/EEG/Batch05`，路径相对于此目录。

|状态|检查|证据|
|---|---|---|
|PASS|复现 S02 原分组，完整 MI+ME 预测 CSV 新旧逐字节一致，SHA256 `d29df1cf523d90c5c42bb25e77b364639c5f901742419dfad6e562daee417e50`|`baseline`、`after-full`|
|PASS|原四来源 20 CSV 和清单全同，仅 MI 输入独立 PRED 两轮 10 CSV、36 决策一致|`legacy/verification.json`、`legacy/new-mi-verification.json`、`new-mi`、`legacy/new-mi-r09` 和 `legacy/new-mi-r10`|
|PASS|34 项连接器和 R2、197 项工具、14 项合成回归，Unity EditMode 58 项含原有 23 项|`connector-tests2.log`、`regression.log`、`scope.log`、`unity/edit.xml`|
|PASS|SHA、轮次、错误来源、标签字段、时序、失追和重复包负例。刻意删除或篡改单条 Unity 日志后，验证器按预期失败|`legacy/before-*.log`、`unity/smoke3.jsonl`、`negative-lost.json`、`negative-edit.json`|
|PASS|1× R09 两种分块的 18 个样本位置、类别、分数和拒判相同。R09、R10 原始预测与 Unity 收包和回执逐条比较|`chunk-check.json`、`real9`、`real9-157`、`real10`、`unity/real.jsonl`、`unity/real10.jsonl`、`reconcile9.json`、`reconcile10.json`|
|FAIL|模型仍误触发。S01 本人重训张开召回 0/12。无提示识别不能替代有提示回归|`final-audit/metrics.json` 和对应的每轮 JSONL|
|BLOCKED|本次没有第二台干净电脑的回执。跨机放行条件未满足|第二机结果留空|
|NOT RUN|PC→PICO、真实在线采集、真机眼动、交互画面人工验收|结果留空|

旧版失败、修复前的 `unity/smoke2.jsonl` 和 `connector-tests.log` 保留作诊断。Unity Mono 的 Stopwatch 与 Python 时钟原点不一致，Windows 同机用 QPC 后协议样本 4 个有效包通过、6 个坏包被拒。内存布局改变曾造成 1.33e-14 的浮点差，现统一通道归约顺序，严格相等测试通过。R09 的两次 1× 运行在这项内存布局修正前启动，修正后对同一数据重跑两种分块并与原始批处理比较，R10 的 1× 使用修正后的代码。

## 数据、模型与实验口径

引用 P. Ofner、A. Schwarz、J. Pereira、G. R. Müller-Putz，2017，[公开记录及许可 CC BY 4.0](https://zenodo.org/records/834976)，[实验说明](https://lampz.tugraz.at/~bci/database/001-2017/dataset_description.pdf)。本轮使用健康人公开历史运动想象。CUE 为理想标签对照。SIM、FAULT 和 Synthetic 均为模拟。PRED 为估计量。`Live` 仅定义扩展接口。没有来自当前佩戴者的 EEG。

- `fetch_ofner.py` 和 `ofner_verify.py` 支持选择受试者。先核对记录 DOI、文件名、大小、MD5、ZIP CRC 和 SHA256 清单。原始 MI 单独建目录，每轮只留一份。保留同目录 `provenance.json`。单独裸 GDF 没有清单时只能核对文件名、头及计算摘要，不能据此证明来源。复现实验必须使用已校验目录。
- `signal_connector.py` 的 File 只读取前 61 路 EEG，核对 512 Hz 和通道顺序。S01 和 S02 辅助通道布局不同，均不进入模型。当前 GDF 物理单位码 0，记录为未指定，不把数值擅自解释为伏或微伏。源编号从 0 开始，决策样本为窗口右开端。ReplayStream 按该块末样本的绝对时限释放，未跳过文件开头和末尾。块内非有限值单独标记，滤波状态清空，重新积满两秒再判。R09、R10 的尾部坏样本为 135、55，均已登记，异步结果包含其拒判。
- `r2_ofner.py` 延用 MI R01–06 训练、R07–08 选模、R09–10 历史回归。S02 选定 tangent，固定原 8–30 Hz 因果滤波、平均参考、21 路中心通道协方差、切空间和 LogisticRegression，种子 42。模型指纹 `4062746dad2b3e9a0eab0caf72675a69ef98420d7cbebd872a637d04afa6d263`。S01 留出完全使用 S02 权重，重训只用 S01 R01–06 拟合这套固定算法，不对 S01 重新选模或改阈值。每个评估均用 R09–10。禁止把两种结果混合。
- `r2_stream.py` 的 cued 依赖已知手部试次时刻，取提示后 0.5–2.5 秒。模型只接收 EEG 张量，标签、文件名、手套和运动数据不作为输入。async 从第 1024 样本起每 128 点决策一次，全程不看提示。`r2_signal_audit.py` 事后用末样本在上述区间内的窗统计，其他窗保留但无真值的时段不当作静息。每组 2602 窗中 288 窗可按此口径对照。跨界窗可能覆盖前一时段，重叠窗口并非独立试次。替换两轮第 10 次决策以后的 EEG，前 10 次完全不变，每轮后 8 次分数均改变。
- `r2_intent.py` 先绑定 summary 和 CSV 摘要、模型排名、受试者、分组、试次及来源。仅已知两套旧归档和带摘要的新结果可作独立导出。旧 CSV 的首条决策映射到 1 秒、100 ms 心跳和 2 秒辅助保持只用于展示。真实 R09 首次可判时刻是 46.673828125 秒。`r2_reconcile.py` 只对照源时刻，不用重映射推算延迟。

### 结果

有提示每类 12 次，score 未校准，低于 0.60 拒判且留在分母。矩阵行依次为握合、张开、静息，列为握合、张开、静息、拒判。

|评估|阈值前正确|覆盖|阈值后正确及平衡准确率|三类召回|混淆矩阵|
|---|---:|---:|---|---|---|
|S02 原人历史|24/36|32/36|20/36，55.56%|6、5、9 / 各12|6 4 0 2 / 5 5 0 2 / 1 2 9 0|
|S01 跨人留出|16/36|27/36|12/36，33.33%|6、5、1 / 各12|6 4 0 2 / 4 5 1 2 / 3 3 1 5|
|S01 本人重训|9/36|25/36|4/36，11.11%|1、0、3 / 各12|1 5 3 3 / 2 0 4 6 / 4 3 3 2|

S02 阈值前 R09 为 8/18，R10 为 16/18。4 次拒判都来自 R10，恰好都是原先判对的动作。静息试次被判为动作依次为 3、6、7 次。传输一致不代表预测正确，例如 R09 第一个试次 009-006 的参考是 OPEN，预测和 Unity 接收均为 CLOSE。

|无提示事后对照|覆盖|平衡准确率|静息动作窗 / 96|从非动作到动作的静息新启动|
|---|---:|---:|---:|---:|
|S02 原人历史|210/288|38.19%|25|8|
|S01 跨人留出|211/288|33.68%|54|6|
|S01 本人重训|192/288|19.10%|34|7|

### 本机 1× 实测

|轮次和分块|实耗秒|独立导出 / Unity 回执|拒判|块等待中位 ms|计算中位 ms|RTT 中位 / P95 ms|
|---|---:|---|---:|---:|---:|---|
|R09，32 点|325.0004|18 / 18|0|29.84|1.11|7.03 / 14.48|
|R09，157 点|325.0019|18 / |0|147.63|1.22| |
|R10，32 点|329.0067|18 / 18|4|27.75|1.33|12.91 / 39.59|

157 点一轮仅测 Python。两次 Unity 共 36 条，全部已对账，源时刻、试次、指令和分数均一致。与原批量模型分数最大绝对差 3.34e-16 以内。块等待从源窗口结束算起，计算从到块至该决策完成，RTT 从准备发包到同一电脑收到 ACK，均不含采集设备或显示屏耗时。真实采集端到端延迟留空。`real9/pred.jsonl` 与 `real10/pred.jsonl` 是实际发送端记录，`acks.jsonl` 在各自同目录。编辑器日志有 Unity 服务证书连接告警，两个本机接收进程均退出 0。

### Unity 边界

`EegPredBatch.cs` 是无界面实收的编辑器入口，`EegPredReceiver.cs` 严格校验 20 字段、序号、时间和来源，回执 accepted 表示协议验收，包含有效 REJECT。无手动补包或自动计分。断流最多 2 秒清空展示，REST、REJECT、错误包立即清空，缺序后停止承认后续序号，需新会话重启。真实网络仅在受控隔离网使用，UDP 没有身份认证和重传。

要在测试场景查看，可在空对象上添加 `EegPredDisplay` 并播放，再运行发送命令。默认仅监听回环。只显示历史预测，不改已有场景、所有权、手部物理或设备。可配置 OpenXR GazeSensor 和指定的目标 Collider。仅当前连续注视同一目标达到 0.8 秒、CLOSE 在本次注视中发出并在 150 ms 内有后续有效眼动样本时，允许一次显示确认。切换、失追、时间倒退、过期会撤销。跨机未校时禁用确认。`EegPredReceiverTests.cs` 验证逻辑，批处理未伪造眼动。

## 单机运行与第二台电脑复现

一台 Windows 电脑内先运行下面的本机实验。第二台电脑从干净的 `113958c13cdf008b5745fe67cf3497477cf9975e` 和同一份本地补丁开始，核对交付包 SHA256 及 `git rev-parse HEAD`。使用 Git bundle 时，在已有基线仓库中执行 `git bundle verify D:/B05/b05.bundle`、`git fetch D:/B05/b05.bundle refs/heads/r2/eeg-intent`、`git switch --detach FETCH_HEAD`。不要在包含个人改动的工作树上切换。Git LFS、Unity 依赖和编辑器许可按原工程准备，运行批处理前关闭该工程的编辑器。

在仓库根目录打开 PowerShell。以下示例的 D:/B05 为本地解压位置，修改路径后执行。第二机使用相同版本的 CPython x64 和 Unity，安装好对应解释器后执行。

```powershell
$B = 'D:/B05'
$T = 'Tools/EEGHand'
$U = 'D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Unity.exe'
py -3.12 -m venv "$B/env"
$P = "$B/env/Scripts/python.exe"
& $P -m pip install -r "$T/requirements-b05.txt"
$env:OPENBLAS_NUM_THREADS = '1'
$env:MKL_NUM_THREADS = '1'
$env:MPLCONFIGDIR = "$B/mpl"
$D = "$B/data"
New-Item -ItemType Directory -Path $D -Force
Invoke-WebRequest -Uri https://zenodo.org/api/records/834976 -OutFile "$D/metadata.json"
foreach ($s in 2,1) {
    & $P "$T/fetch_ofner.py" --out $D --subject $s --session MI --workers 8
    & $P "$T/ofner_verify.py" --metadata "$D/metadata.json" --input "$D/S0${s}_MI.chunked.zip" --out "$D/Ofner2017" --session MI --subject $s
}
$S2 = "$D/Ofner2017/S02_MI"
$S1 = "$D/Ofner2017/S01_MI"
& "$T/r2_loopback.ps1" -Data $S2 -Evidence "$B/run9" -Python $P -Unity $U -Run 9 -Reference "$B/fast9"
& "$T/r2_loopback.ps1" -Data $S2 -Evidence "$B/run10" -Python $P -Unity $U -Run 10 -Reference "$B/fast10"
& $P "$T/r2_signal_audit.py" $S2 "$B/run9/experiment" "$B/evaluation" --extra $S1
```

使用现有已核验数据可直接设置 `$S2` 和 `$S1`，跳过下载。首次电脑没有对照时省略 `-Reference`。加 `-Offline` 可先跑不启动 Unity 的分块检查。实际本机按相同的各段命令运行了两个 Unity 会话，包装脚本另实测了 R10 的 Offline 路径。所有输出用新目录。Unity 包首次导入可能耗时，等 `unity.jsonl.ready` 后才发包。两轮约需 11 分钟。单独运行时可选用下列命令，各行按需使用。

```powershell
& $P "$T/r2_ofner.py" $S2 "$B/mi" --subject S02
& $P "$T/r2_intent.py" "$B/mi" "$B/pred" --pred-only --subject S02 --run R09
& $P "$T/r2_stream.py" $S2 "$B/async" --subject 2 --run 9 --mode async --chunk 157
& $P "$T/r2_stream.py" $S2 "$B/preview" --subject 2 --run 9 --chunk 32 --realtime --port 51205
& $P "$T/r2_reconcile.py" "$B/run9/realtime" "$B/fast9" "$B/check9.json" --unity "$B/run9/unity.jsonl" --export "$B/run9/export/provenance.json"
Push-Location $T
& $P -B -m unittest test_signal_connector test_r2_intent test_r2_moving
& $P -B -m unittest discover -s tests
Push-Location Synthetic
& $P -B -m unittest test_scope
Pop-Location
Pop-Location
Start-Process -WindowStyle Hidden -Wait -FilePath $U -ArgumentList ('-batchmode -nographics -projectPath "' + $PWD.Path + '" -runTests -testPlatform EditMode -testFilter Neuralife.VirtualHand.Tests.Eeg -testResults "' + $B + '/edit.xml" -logFile "' + $B + '/edit.log"')
```

**放行核对**　S02 R09 `d5197afb43f171335e66a115525f9f8ae74e85d455ca67274c26dc613152665e`，R10 `1632f55dade25e058612b284946551a683aea6693d5eca541f0ed20877965e7d`。按包内 `input-sha256.json` 比对全部文件，可用 `Get-FileHash -Algorithm SHA256` 逐一检查。两机训练摘要、权重指纹、预处理、试次、sample、指令、拒判必须相同，分数绝对差不超过 1e-9。每轮 18 条且无缺包、重复或协议拒绝，R09 模型拒判 0，R10 为 4。检查 `pc2.json` 与 `reconcile.json`。指纹漂移时记录 CPU、BLAS、包版本并暂停跨机放行。每机各自记录分块等待、计算、收包、RTT 中位数及 P95，不要求不同电脑耗时一致。源时长 325、329 秒，至少完整回放，任何提前释放、静默跳样或漏记均失败。

## 第二机通过后才做 PC → PICO 通信

1. 使用获准的隔离局域网、固定双方 IPv4、端口 51205 和新的会话。测试接收器只显示历史来源，无控制权限。先用第二台电脑执行相同编辑器入口，额外传 `-eegBind 接收机IPv4 -eegPeer 发送机IPv4`。PICO 侧后续测试 APK 需要用 `new EegPredReceiver(51205, IPAddress.Parse(localIPv4), IPAddress.Parse(pcIPv4))`，每帧有界轮询 `Poll`，把每个返回的 JSON 原样记在应用专属日志，并在退出和失焦时释放。当前默认预览组件只绑定回环。未打包、安装或启动头显程序。
2. 电脑运行 `r2_stream.py` 的 preview 命令，加 `--host 接收机IPv4 --allow-peer`。只发带时间和来源的 PRED，禁止传 EEG、真值和轨迹。先做 R09 和 R10 正常回放。用 `r2_reconcile.py` 比对发送日志、本机回执和取回的接收端日志。未校时禁用眼动确认，不报告跨机单向延迟。
3. 分独立会话做基线、延迟波动、重复、乱序、丢单包、断开超过 2 秒再恢复。记录接收数量、序号间隙、接收间隔相对源间隔的偏差、RTT 中位数和 P95、掉线后清空与重新建会话的时间。正常会话按单机完整性验收。故障会话必须显式报告异常，重复和乱序不得重新激活，断流时距最后有效包至多 2 秒加一个轮询帧清空。断开后重建接收器与会话，禁止补发旧动作。延迟与抖动仅报告实测分布，未制定性能放行阈值。
4. `SignalConnector.blocks(size)` 可接入后续 Live 适配器。需保留设备时钟、采集质量、单位和缺样信息并单独验证。当前接收契约拒绝 live 标记。没有设备、眼动和操作者授权时保持离线。

## 回退

本地交付为一个相对上述基线的提交。先关闭专用监听和测试进程，在干净的独立分支上执行 `git revert <该交付提交>`。如仅需停用，移除自行添加的 EegPredDisplay 并停止 Python 发送端即可。保留外部证据目录，旧四来源命令继续可用。
