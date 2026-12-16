# M3b · 单指提示、同步手套与五路运动

截至 2026-12-15，可在原场景逐帧复核五路屈伸。尚未证实头皮 EEG 能可靠地独立控制五指。未改变 [M3](M3.md) 的 S02 模型、中指校准、左手、腕部、裸露前臂、抓握和接触逻辑。

按[编辑器指南](README.md)打开 PhysicalGraspLab，空手时在右手离线面板加载 `M3b/Miller/predictions/R01.jsonl` 并以 1× 播放。标题标记 ECoG，日志来源为 `ECOG_OFFLINE_PREDICTION`。只载入预测文件。试次曲线与手套观测在独立的 `Miller/index.html` 查看。文件可离线打开，选择记录、试次、手指和时间点。五分类结果在首秒结束时给出，不进入屈伸回归。

## 数据与适用范围

| 来源 | 单指提示 | 同步手套 | 本轮用途 |
|---|---|---|---|
| [Sun 等，2024](https://link.springer.com/article/10.1186/s12984-024-01533-4) | 右手五指及组合动作 | 5DT，按试次同步 | 16 人，58 通道 1 kHz 头皮 EEG。论文的数据可用性声明要求向通讯作者申请，尚未取得或训练 |
| [Damm、Jiang、Demosthenous，OpenNeuro ds008446 v1.0.1](https://openneuro.org/datasets/ds008446/versions/1.0.1) | 五类运动想象 | 无 | CC0。只评估头皮 EEG 对提示类别的区分，手侧未确认 |
| [Ofner 等，2017](https://zenodo.org/records/834976) | 整手张开、静息、握合 | 原生 64 Hz | CC BY 4.0。独立筛查小指传感器，训练单路头皮 EEG 回归 |
| [Kai J. Miller，Stanford fingerflex](https://purl.stanford.edu/zk881ps0522) | 五类单指执行 | 五通道 5DT | [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)。颅内皮层电图 ECoG，单独验证五路输出、手套参考及 Unity 回放 |

Miller 参考[实验论文](https://doi.org/10.1371/journal.pcbi.1002655)和[数据合集说明](https://www.nature.com/articles/s41562-019-0678-3)。本项目进行分段、归一化、模型拟合、评分和回放。Miller 衍生数据按原 CC BY-SA 4.0 许可共享。发表前请查阅原包 `README_fingerflex_dataset_notes.docx` 对来源和伦理声明的要求。原始记录与逐帧派生结果均保存在本地工程外。

## 头皮 EEG

**OpenNeuro 单指想象。** 只用随机提示的两轮，事件表时钟按 `round(onset × 512²)` 还原并逐样本对齐 EDF Marker。只取 21 个 FC/C/CP 头皮通道，排除 Marker、Ref 和非脑电信号。因果 8–30 Hz 滤波、空间中位数参考。比较 [1,5) 秒宽频对数功率与相对 [−2.5,−0.5) 秒基线的 8–13、13–20、20–30 Hz 对数功率比。每人独立标准化并拟合平衡逻辑回归。第一轮前 60 次训练，首两人的末 15 次用于选择，在第二轮每人 75 次上评测。新增两人直接复验固定方案，不使用末 15 次调参。检查预测不依赖后续采样和触发码。

| 组别 | 宽频 | 分频比值 | 准确率差 |
|---|---:|---:|---:|
| sub-01、02 | 28/150 | 35/150 | +4.67 个百分点 |
| sub-03、04 独立复验 | 33/150 | 35/150 | +1.33 个百分点 |
| 四人描述性合计 | 61/300 | 70/300 | +3.00 个百分点 |

按每人连续 5 个试次分块重采样，合计差值 95% 区间 [−1.33, +7.33] 个百分点，双侧配对 McNemar p=0.362。当组分块置换与 20% 随机水平比较，候选单侧 p=0.0863。sub-04 从 21 降至 17 次正确。区间以这四人为条件，提示图像可能混入解码信号。未据此替换现用模型或生成右手命令。

**Ofner 小指。** [原 S02](M3.md) 主参考仍为空，代理缺失 111/864 帧。没有跨人填补、用环指代替或把缺测记为零。S01、S03、S04 按整手传感器要求筛查，均未通过。扩展到 S05 起先检查 R01，再允许单独的小指结论。S05、S06 未通过初筛。S07 为首个通过者，R01–06 校准，R07–08 验证，冻结后评估 R09–10。中指与环指未通过，停止扩展。

- S07 远端 `litte_far` 的张开、握合在训练各 36 次方向一致。留出两轮有 6,912/6,912 个原生读数，8 Hz 为 864/864，均满足预定的高值与大位移联合检查。两轮的张开中位数均低于静息，握合均高于静息。
- 事后更严格地屏蔽原值 ≥0.95 **或** 相对中立位偏差 >0.4 的样点，保留 6,863/6,912 和 858/864。两轮中位数顺序不变，张开 10/12、握合 12/12 次覆盖充足且超过训练噪声带。保留原评分与筛选决定。
- 只用过去一秒的 61 通道头皮 EEG，对同一时间轴的一个小指传感器回归。验证集选回 M2 特征。留出平均绝对误差（MAE）0.15181，相关 0.142。训练均值 0.14940，时间模板 0.15073。传感器可测，模型未超过简单对照。

## 颅内 ECoG 和同步五指

从原始 `cue` 提取 150 个完整提示的记录为 bp、cc、ht、wc、zt。jc、jp、mv、wm 分别只有 131、116、1、110 个，按预设条件排除。各记录前 90 次训练、91–120 验证、121–150 测试，按时间分割。原始矩阵整份读取，拟合前切掉测试历史窗。根据对侧动作与电极位置筛选右手显示记录，选首条 bp。cc 参与统计，不用于右手。Unity 拒绝不合格记录、错误手侧、试次错配和试次内时间缺口。

手套在 1 kHz 时间轴每 40 ms 更新一次。在每指提示前 [−640,−120) ms 取 13 点中至少 11 个有效点的中位数作中立位。训练所提示指正向位移的试次内 90 分位数再取跨试次中位数，要求大于其他动作背景的两倍。每指独立归一化，只用当前可见的手套记录评分。全部 2,400 个小指参考点有读数。bp-126、bp-138 的提示指运动幅度不足量程 5%，其中 bp-138 提示小指。保留原读数和标签。

以提示后 125 ms 为首帧，每试次 16 帧。低频、近期多频段和高频历史特征均只访问帧末之前的采样，最长一秒，早期帧可以包含提示前历史。训练各指及五指均值的独立岭回归，以验证 MAE 选取特征和正则强度。另用逻辑回归预测提示类别，首秒结束时五分类准确率从低频 40/150（26.67%）到验证选择的 71/150（47.33%），平衡准确率 26.21% 到 46.20%。小指命中从 7/25 到 14/25。分类每试次只计一次。

| 指别 | 复制整手 MAE | 五路 MAE | 相关 r | 同步时偏差 MAE | 五路偏差 MAE | 追加收缩后偏差 MAE |
|---|---:|---:|---:|---:|---:|---:|
| 拇 | .14001 | .11417 | .380 | .12442 | .11740 | .11764 |
| 食 | .11728 | .12324 | .400 | .08961 | .09964 | .08947 |
| 中 | .11972 | .11669 | .478 | .09691 | .10084 | .09584 |
| 环 | .12080 | .11982 | .489 | .08594 | .09480 | .08579 |
| 小 | .11607 | .10951 | .522 | .08986 | .09420 | .08913 |
| 汇总 | .12277 | .11669 | .445 | .09735 | .10138 | .09558 |

误差使用限幅前预测，单位为归一化屈伸量。每帧对可测各指分别减去当帧参考均值和预测均值，比较偏差与全零偏差。原五路在此指标上较差。提示指相对其余四指的平均幅度差为 0.03665，手套为 0.25939，模型明显低估分离幅度。

**探索性追加分析。** 看过主试验结果后，新增保留预测均值的逐帧软阈值，依据 91–120 的完整验证帧选择阈值。复用同一测试集，偏差误差降低，但整体 MAE 增至 0.11826，偏差相关从 0.320 降至 0.264。仅 1,354/2,400 帧仍有非零指间差异，主要收益来自 cc。未将此结果视作独立复验，Unity 继续回放原始五路预测。

## 复现

在 Game04 根目录使用[主指南](README.md)的 Python 环境、`$Data`、`$Evidence`、Unity 路径和 `Invoke-HandReplayTests`。每次使用新输出目录。以下函数在任一步骤失败时停止。`--proxy` 仅供支持该参数的下载器按需指定本地 HTTP CONNECT 代理。

```powershell
$M3b = "$Evidence/M3b"
function Invoke-FingerStudy([string]$Script) {
    python -I -B "Tools/EEGHand/$Script.py" @args
    if ($LASTEXITCODE) { throw "Failed $Script" }
}

# OpenNeuro
$InputMI = "$Data/FingerMI"
$StudyMI = "$M3b/FingerMI"
$Replicate = "$M3b/FingerMI-replication"
Invoke-FingerStudy finger_mi_fetch --data $InputMI
Invoke-FingerStudy finger_mi lock --data $InputMI --out $StudyMI
Invoke-FingerStudy finger_mi_fetch --data $InputMI --test
Invoke-FingerStudy finger_mi evaluate --data $InputMI --out $StudyMI
Invoke-FingerStudy finger_mi_check --data $InputMI --root $StudyMI
Invoke-FingerStudy finger_mi_replication_fetch --data $InputMI
Invoke-FingerStudy finger_mi_replication lock --data $InputMI --original $StudyMI --out $Replicate
Invoke-FingerStudy finger_mi_replication_fetch --data $InputMI --test
Invoke-FingerStudy finger_mi_replication evaluate --data $InputMI --original $StudyMI --out $Replicate

# Ofner ME，沿用 M1 的 Zenodo metadata.json
$Cohort = "$M3b/GloveCohort"
$Source = @('--data', "$Data/GloveCohort", '--metadata', "$Data/metadata.json")
$Study = @('--out', $Cohort)
function Invoke-GloveStage([int]$Subject, [string]$Stage) {
    Invoke-FingerStudy glove_cohort_fetch @Source @Study --subject $Subject --stage $Stage
    Invoke-FingerStudy glove_cohort @Source @Study --subject $Subject --stage $Stage
}
Invoke-GloveStage 1 screen
Invoke-GloveStage 3 screen
Invoke-GloveStage 3 train
Invoke-GloveStage 4 screen
foreach ($s in 5,6,7) { Invoke-GloveStage $s pilot }
foreach ($stage in 'screen','train','val') { Invoke-GloveStage 7 $stage }
Invoke-FingerStudy little_decode @Source --cohort $Cohort --out "$M3b/Little"
Invoke-GloveStage 7 test
Invoke-FingerStudy little_decode @Source --cohort $Cohort --out "$M3b/Little" --evaluate-frozen
Invoke-FingerStudy glove_cohort @Source @Study --stage summary
Invoke-FingerStudy glove_cohort @Source @Study --stage sensitivity

# Miller ECoG，校验归档后直接读取矩阵
$Flex = "$M3b/Miller"
$SourceFlex = @('--archive', "$Data/Miller/fingerflex.zip", '--root', $Flex)
Invoke-FingerStudy fetch_fingerflex --out "$Data/Miller"
Invoke-FingerStudy flex_benchmark @SourceFlex
Invoke-FingerStudy flex_benchmark @SourceFlex --evaluate-frozen
Invoke-FingerStudy flex_score --root $Flex
Invoke-FingerStudy flex_check @SourceFlex
Invoke-FingerStudy flex_report --root $Flex
Invoke-FingerStudy flex_residual @SourceFlex --out "$M3b/Residual-final"
Invoke-FingerStudy flex_residual @SourceFlex --out "$M3b/Residual-final" --evaluate-frozen

# Unity
Invoke-HandReplayTests m3b-final-edit EditMode 'EegDecisionTests;PhysicalGraspSceneTests;PhysicalGraspExecutorTests' '-nographics'
Invoke-HandReplayTests m3b-final-regression PlayMode 'EegPlaybackTests.S002;EegPlaybackTests.Exclusive;EegPlaybackTests.ThreeClass;EegContactPlayTests;EegPlaybackTests.FiveIsolated' "-eegEvidence `"$M3b/regression-final`""
Invoke-HandReplayTests m3b-final-fingers PlayMode 'EegPlaybackTests.HeldOutRunsUsePredictionFilesAlone' "-nographics -eegEvidence `"$M3b/Unity-final`" -eegRuns `"$M3b/Miller`" -eegDataset MillerECoG -eegSession ME -eegMode fingers -eegSpeed 1"
Invoke-FingerStudy replay_audit --pred "$Flex/predictions/R01.jsonl" --session "$M3b/Unity-final/MillerECoG-R01" --inventory "$Flex/inventory.json" --require-complete
```

`flex_check` 置换提示类别后重建所有帧，扰动第二秒的神经信号，检查首秒输出与分类不变，再独立核对参考、标签和显示文件。完整重复训练与评分生成的 15 份核心文件逐字节一致。Unity 将首条测试提示前一秒作为回放原点，保留 1 kHz 绝对采样号及各试次间隔。首帧位于 1.125 秒。

2026-12-15 验收通过 EEG 工具 134 项、原工具 17 项、Unity EditMode 48 项、选定 PlayMode 回归 5 项、留出回放 1 项。未重跑会改写历史 R19 轨迹的全套抓握测试。bp 右手 30 次合计 480 帧全数路由，跳过、拒绝、持物绑定均为零，全部在有效期内达到 0.02 通道偏差阈值，帧末最大偏差 0.00003066 以内。回放时钟最大延迟 15 ms。该数值不包括采集和解码耗时。
