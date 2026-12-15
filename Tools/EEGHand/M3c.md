# M3c · 头皮脑电与右手单指伸展

本轮验证两个独立问题。第一，能否根据头皮脑电分清五个动作提示。第二，分类输出能否只改变虚拟右手中被选中的一指。每次动作发生在给定提示时刻之后，缺少异步动作起点检测、同试次手套轨迹及在线控制验证。没有将颅内记录并入头皮脑电或用其他人的手套值补帧。

## 在原有场景查看

1. 按[主指南](README.md)打开 `PhysicalGraspLab.unity`。空手时选择右手离线回放，加载 `M3c/UHD/development/playback/predictions/R07.jsonl`，建议原速。界面显示 **头皮 EEG · 单指分类指令**，日志来源为 `EEG_DIGIT_COMMAND`。运动想象数据不驱动该场景。
2. 每个指令到达时，五指先半屈 0.5 秒，预测指单独伸展 1 秒，回到半屈 0.5 秒。每指仅改变三路屈伸，侧展和对掌保持张手配置。空档与停止恢复初始姿态。保留原有左手、裸露手腕和前臂、碰撞及物体所有权逻辑。
3. 打开 `M3c/development.html` 复核 25 个开发验证试次。选择任一混淆矩阵单元可以定位对应的试次。拖动时间轴可对照原始分类结果和 Unity 日志中实际应用的归一化控制量。三路平均值来自最近一个已发生的物理步。基线和提示前对照只演示指令。概率不代表关节角度。
4. `M3c/pilot.html` 是先行的一轮校准实验。R02 随后进入 R01–06 训练集，不重复计入评估。

## 公开数据核查

截至 2026-12-15，本轮核查的公开资料中未确认一份可直接下载、同人同试次同时提供头皮 EEG、五个单指执行标签及实体手套逐指轨迹的数据集。此结论仅涵盖已核查的来源。

| 原始来源 | 可用内容 | 对本任务的限制及处理 |
|---|---|---|
| [Lee 等，2022](https://doi.org/10.3389/fnins.2022.1009878) · [OSF 4dwjt](https://osf.io/4dwjt/) · [数据字典](https://api.osf.io/v2/wikis/rdcwh/content/) | 右手 S2，256 通道 600 Hz 头皮 EEG，五指单独伸展的同步提示码 | 虚拟手是实验提示。原始矩阵无手套反馈。用于本轮执行分类与离线回放。OSF 项目未列明独立数据许可，不随代码分发原始文件 |
| [Damm、Jiang、Demosthenous，ds008446 v1.0.1](https://openneuro.org/datasets/ds008446/versions/1.0.1) · [说明](https://github.com/OpenNeuroDatasets/ds008446) | CC0，20 人，随机及顺序单指运动想象 | 只取随机条件，研究五类提示。手侧没有确认，无执行轨迹 |
| [Sun 等，2024](https://link.springer.com/article/10.1186/s12984-024-01533-4) | 右手单指动作，58 通道头皮 EEG 与实体 5DT 手套逐试次同步 | 数据需向通讯作者合理申请，非直接开放下载。未获取、未联系作者 |
| [Ding 等，2025](https://doi.org/10.1038/s41467-025-61064-x) · [CMU 数据](https://doi.org/10.1184/R1/29104040.v2) | CC BY-NC 4.0，公开 EEG 和在线机器人指令 | 未确认逐指手套测量。模型输出不能用作运动真值 |
| [MOVING](https://doi.org/10.3390/s24165207) · [Ofner 等](https://zenodo.org/records/834976) | 前者有同步光学运动追踪，后者有同步实体手套 | 前者使用虚拟手套，敲击没有提供五种独立指令类别。后者是整手动作。[M3b](M3b.md) 对后者已核查 S07 小指参考 |
| [Miller fingerflex](https://purl.stanford.edu/zk881ps0522) | 单指执行和同步手套 | 颅内皮层电图，保留在 [M3b](M3b.md) 独立工程实验中 |

## 单指执行实验

**输入和时钟。** 严格校验官方文件长度、MD5、SHA-256、电极坐标、600 Hz 采样率和时间序列。MAT 变量 `y` 第 1 行为时间，2–257 行为脑电，258 行为事件。只用码 2–6 提取拇、食、中、环、小指提示。0、1 和尾码 7 均不作为指令。数据字典的每轮 50 次和动作名与论文有出入，已取得的七轮实际每轮五类各 5 次、每次 3,000 个采样点，与论文的 25 次伸展吻合。最后一次切入码 7 时保留全部有效样本。试次标签只用于监督、评分及对齐检查。

**先行试验。** R01 以连续五试次为一组做五折训练内部选择，R02 独立检查。宽频模型命中 5/25，其中 24 次猜中指、1 次猜小指。提示前对照 3/25。原始宽频对数功率跨轮偏移明显。在前三轮训练数据中，其中位数约为 4.63、4.95、5.71，相对同次静息的分频特征中位数为 −0.02、−0.01、−0.04。记录该失效案例，保留全部误判和执行日志。


**跨轮偏差校正。** 为减少模型持续猜中指的情况，另测一种无需动作标签的校正。对当前五类对数概率逐项减去此前对数概率的累积均值，使用五条均匀预测作初始值。每轮重置，不用后续概率和类别计数配额。此方法在发现 R02 失效后设计，回看 R02 从 5/25 到 8/25，仍猜中指 21 次，不能作为独立提升的证据。

**开发验证。** 对 R01–06 每轮单独留出，预处理和模型只在其余五轮拟合。对照 11 个候选，另留提示前负对照。按偏差校正后的总命中数选取 `spectral`，即宽频、分频、静息相对变化、时间分段、局部拉普拉斯五种概率的平均。只用 R01–06 训练并固定后预测 R07。重新导出逐试次数据后与首次开发验证文件逐字节对照一致。

| 数据 | 宽频 | 分频融合 | 分频融合加校正 | 提示前对照 |
|---|---|---|---|---|
| R01–06 训练内部整轮交叉验证 | 41/150 | 41/150 | 49/150 | 33/150 |
| R07 开发验证 | 6/25 | 5/25 | 5/25 | 8/25 |

R07 校正后拇、食、中、环、小指各预测 7、1、9、4、4 次，分别正确 1、1、2、1、0 次。五类平衡准确率 20%，每类仅 5 次。把全部 25 个指令身份循环置换，并把 256 通道的决策后 [3, 5) 秒样本置空，重新计算三种概率，最大差为 0。开发验证仅检查流程和跨轮稳定性，不能证明真实意图识别。

**已验证的 Unity 回放。** R02、R07 分别复核 10,915 和 10,905 个物理步，含每轮 2,500 个指令步。每次决策对应 3 条指令，两轮各 75 条均提交、应用、到位并在结束后还原。没有跳过、拒绝、持物或绑定。每条指令开始时检查左手目标不变。每个伸指阶段检查完整 50 个物理步，非目标 17 路相对初值 0.5 的最大绝对偏差 0.00000558，目标三路末帧最小伸展量 0.4999944。全部数值为 Unity 归一化控制量。以 R07 第 25 次为例，提示是拇指，模型错误预测小指，场景按预测伸小指，未用标签修正。编辑器测试 49 项、选定场景回归 5 项、两次模型回放各 1 项通过。Python 专项测试 193 项、原有工具测试 17 项通过。

**待完成的两轮留出实验。** 已校验 S2 第 1–7 轮及电极坐标。第 8 轮 OSF 下载多次在 TLS 握手阶段中断。只保留分块缓存，不读取未通过整文件校验的记录。第 8 轮不完整，正式模型尚未锁定，第 9–10 轮未下载、未评分。以下是已实现的方案，尚无留出结果。

R01–06 各自整轮留出交叉验证，R07–08 用于选择，R09–10 仅在模型文件锁定后下载评估。拟合只使用前六轮。对于每个候选，前六轮轮外命中数与两轮验证命中数的三倍相加，最高者胜出，等分取靠前者。两组试次的总权重相同。训练期先行试验与方法探索均未接触最终两轮。开发验证的第 7 轮重复用于选择，不能再当成独立测试。

- 每次只读相对提示 [−3, +3) 秒的 EEG，各试次不重叠。前 3 秒用于滤波预热和基线。两次因果 10 点滑动平均抑制 60 Hz 及谐波，频带滤波单向进行。提示后第 3 秒给出一个分类结果，不使用其后的记录。
- 以 8–30 Hz 对数功率为基线，另比较分频功率、静息相对变化、时间分段、慢电位、局部拉普拉斯及概率平均。训练中位数与绝对中位差控制离群值。空间分支只用电极坐标构造 32 个局部均值，比较区域功率、正则化协方差矩阵的对数、相对静息变化和一对其余四类的滤波器组共空间模式。提示前两秒宽频功率作负对照，不能入选。
- 离线独立评分配对所有试次，保留混淆矩阵、逐指召回率、错误列表及相对基线的配对检验。轮内置换 100,000 次，报告双侧值、单侧值和三模型 Holm 校正。无法排除视觉提示或动作伪迹。单名参与者跨轮结果不能外推到新用户。


## 随机提示运动想象复验

`ds008446` 的 20 人均检查随机顺序的第一轮。只训练每人首轮最初 60 个试次，余下 15 个不再拟合，第二轮全部 75 个试次测试。每个试次每种模型只给一个答案。入组的是新参与者，每人仍需自己的第一轮校准。先核对原文件 SHA-256、事件表与 EDF Marker 时钟、导联名称、五次一组的标签结构。每组第二轮在模型锁定后才获取。每人每个五试次块内置换标签，计算高于随机的单侧概率。配对区间按人分层重抽五试次块，反映当前受试者内的波动。

| 阶段 | 人数与试次 | 宽频 | 相对频带 | 融合 | 空间协方差 | 提示前对照 |
|---|---|---|---|---|---|---|
| 01–04 开发 | 4 人，300 次 | 61 | 70 | 83 | 64 | 69 |
| 05–12 融合模型复验 | 8 人，600 次 | 118 | 101 | 124 | 140 | 125 |
| 13–20 空间模型复验 | 7 人，525 次 | 112 | 104 | 117 | 113 | 103 |

- **原方案。** 复用 [M3b](M3b.md) 前四人选择特征。融合取中央区早期 0–1 秒诱发响应与 1–5 秒相对频带模型的概率均值。早期成分可能携带视觉提示信息。05–08 和 09–12 两组各命中 62/300，合计 20.67%，与 20% 随机水平的比较 p = 0.3563。与预先指定的相对频带基线相比多命中 23 次，差值 +3.83 个百分点，配对分块 95% 区间 [+0.50, +7.17]，McNemar 双侧 p = 0.0451。相对宽频基线仅 +1.00 个百分点，区间 [−2.67, +4.83]，p = 0.7015。不能据此判定可用。
- **单独复验。** 在 05–12 的 11 项结果中，事后发现空间协方差最高，140/600，23.33%。未经多重校正的单侧 p = 0.0169 仅作探索。随后固定 21 个 FC/C/CP 导联、8–13、13–20、20–30 Hz 三个频段、[1, 5) 秒时间窗、按迹归一化和 5% 收缩的协方差矩阵对数、L2 逻辑回归。仅用 13–20 的合格记录复验。第 18 人首轮记录 693.58 秒，只有 56 个完整提示，末个 2,858/3,072 点。排除该人，未下载其第二轮或用其他人替代。
- **结果。** 空间模型复验命中 113/525，21.52%，单侧 p = 0.1381。相对宽频基线仅多命中 1 次，差值 +0.19 个百分点，配对分块 95% 区间 [−3.24, +3.62]，McNemar 双侧 p = 1。拇、食、中、环、小指分别命中 22、28、11、34、18 次，每指 105 次。先前观察到的优势未独立复现。不按这组结果再挑选算法。

**边界。** 此处均为单指提示识别。现有 S02 小指参考缺失保持原状，S07 的有效小指读数只能评价整手动作。没有用事件码、其他手指或其他数据集填补小指轨迹。连续五指弯曲估计的验收仍需要同试次的真实逐指测量，以及比复制整手开合量更好的逐指残差预测。

## 复现实验

从 Game04 根目录运行。依赖和 Unity 的 `Invoke-HandReplayTests` 函数见[主指南](README.md)。环境和 M3b 一致。原始数据、模型和含有参考标签的证据目录均留在 Unity 项目之外。为实验分配全新输出目录。锁文件记录脚本及权重的字节哈希，复核已有结果时需保持源文件换行和依赖版本一致。初次运行 Lee 数据约 2.8 GB，OpenNeuro 只下载随机条件的必要文件。中断后可复用已通过校验的原始文件。

```powershell
$Data = [IO.Path]::GetFullPath("$PWD/../EEG-Data")
$Evidence = [IO.Path]::GetFullPath("$PWD/../EEG-Evidence")
$M3c = "$Evidence/M3c"
$InputMI = "$Data/FingerMI"
$Scalp = "$M3c/Scalp"
$UHD = "$M3c/UHD"
function Invoke-FingerStudy([string]$Script) {
    python -I -B "Tools/EEGHand/$Script.py" @args
    if ($LASTEXITCODE) { throw "Failed $Script" }
}

# 开发集只复用 M3b 的原始文件。尚未下载时执行这四次获取。
foreach ($Script in 'finger_mi_fetch','finger_mi_replication_fetch') {
    Invoke-FingerStudy $Script --data $InputMI
    Invoke-FingerStudy $Script --data $InputMI --test
}
foreach ($Group in 1,2) {
    $People = (1..4) | ForEach-Object { 'sub-{0:00}' -f (4*$Group + $_) }
    Invoke-FingerStudy finger_mi_extra_fetch --data $InputMI --subjects @People --resume
    Invoke-FingerStudy finger_spatial lock --data $InputMI --out $Scalp --group $Group
    Invoke-FingerStudy finger_mi_extra_fetch --data $InputMI --subjects @People --test --resume
    Invoke-FingerStudy finger_spatial evaluate --data $InputMI --out $Scalp --group $Group
}
Invoke-FingerStudy finger_spatial_check --data $InputMI --root $Scalp
foreach ($Group in 3,4) {
    $People = (1..4) | ForEach-Object { 'sub-{0:00}' -f (4*$Group + $_) }
    Invoke-FingerStudy finger_mi_extra_fetch --data $InputMI --subjects @People --resume
    Invoke-FingerStudy finger_confirm lock --data $InputMI --root $Scalp --group $Group
    $Complete = $People | Where-Object { $_ -ne 'sub-18' }
    Invoke-FingerStudy finger_mi_extra_fetch --data $InputMI --subjects @Complete --test --resume
}
Invoke-FingerStudy finger_confirm evaluate --data $InputMI --root $Scalp

Invoke-FingerStudy uhd_fetch --out "$Data/UHD" --runs 1 --montage --workers 14
Invoke-FingerStudy uhd_decode lock --pilot --data "$Data/UHD" --root $UHD
Invoke-FingerStudy uhd_fetch --out "$Data/UHD" --runs 2-7 --workers 14
Invoke-FingerStudy uhd_decode evaluate --pilot --data "$Data/UHD" --root $UHD
Invoke-FingerStudy uhd_drift pilot --root $UHD
Invoke-FingerStudy uhd_training lock --data "$Data/UHD" --root $UHD
Invoke-FingerStudy uhd_training validate --data "$Data/UHD" --root $UHD
foreach ($Split in 'pilot','development') {
    Invoke-FingerStudy uhd_score --root $UHD --split $Split
    Invoke-FingerStudy uhd_commands --root $UHD --split $Split
    Invoke-FingerStudy uhd_check --data "$Data/UHD" --root $UHD --split $Split
}

# 独立的后续验证。前两份回放不依赖这一段。
Invoke-FingerStudy uhd_fetch --out "$Data/UHD" --runs 8 --workers 5
Invoke-FingerStudy uhd_filterbank lock --data "$Data/UHD" --root $UHD
Invoke-FingerStudy uhd_score --root $UHD --split validation
Invoke-FingerStudy uhd_drift lock --root $UHD
Invoke-FingerStudy uhd_fetch --out "$Data/UHD" --runs 9-10 --workers 14
Invoke-FingerStudy uhd_filterbank evaluate --data "$Data/UHD" --root $UHD
Invoke-FingerStudy uhd_drift evaluate --root $UHD
Invoke-FingerStudy uhd_score --root $UHD --split test
Invoke-FingerStudy uhd_commands --root $UHD --split test
Invoke-FingerStudy uhd_check --data "$Data/UHD" --root $UHD --split test
```

关闭目标工程的编辑器窗口，设置 `$Unity` 并加载主指南的测试函数。播放器只打开 `playback/predictions` 下的指令。各组回放目录相互独立。

```powershell
Invoke-HandReplayTests m3c-pilot PlayMode 'EegPlaybackTests.HeldOutRunsUsePredictionFilesAlone' "-nographics -eegEvidence `"$M3c/Unity-pilot`" -eegRuns `"$M3c/UHD/pilot/playback`" -eegDataset LeeUHD -eegSession ME -eegMode fingers -eegSpeed 1 -eegPilot 1"
Invoke-HandReplayTests m3c-development PlayMode 'EegPlaybackTests.HeldOutRunsUsePredictionFilesAlone' "-nographics -eegEvidence `"$M3c/Unity-development`" -eegRuns `"$M3c/UHD/development/playback`" -eegDataset LeeUHD -eegSession ME -eegMode fingers -eegSpeed 1 -eegDevelopment 1"
# 完成 R09–10 评估后取消下一行注释并执行，并在下面的循环中加入 'test'。
# Invoke-HandReplayTests m3c-test PlayMode 'EegPlaybackTests.HeldOutRunsUsePredictionFilesAlone' "-nographics -eegEvidence `"$M3c/Unity-test`" -eegRuns `"$M3c/UHD/test/playback`" -eegDataset LeeUHD -eegSession ME -eegMode fingers -eegSpeed 1"
foreach ($Split in 'pilot','development') {
    $Replay = "$UHD/$Split/playback"
    $Runs = if ($Split -eq 'pilot') { 'R02' } elseif ($Split -eq 'development') { 'R07' } else { 'R09','R10' }
    foreach ($Run in $Runs) {
        Invoke-FingerStudy replay_audit --pred "$Replay/predictions/$Run.jsonl" --session "$M3c/Unity-$Split/LeeUHD-$Run" --inventory "$Replay/inventory.json" --require-complete
    }
    Invoke-FingerStudy uhd_trace --root $M3c --split $Split
    Invoke-FingerStudy uhd_report --root $M3c --split $Split
}
python -I -B -m unittest discover -s Tools/EEGHand/tests -v
python -I -B Tools/test_tools.py
```

仅查看分类对错时，可在生成指令后单独运行 `uhd_report`。缺少 Unity 实测时页面不会填入模拟观测。`scores.json` 与 `errors.csv` 包含全部对照。`reconstruction.json` 在打乱指令身份并破坏决策后 2 秒信号后复验预测。`isolation.json` 逐试次列出非目标偏移和目标屈伸幅度。`Scalp/combined.json` 和 `Scalp/confirmation/scores.json` 分开保留两次运动想象分析。
