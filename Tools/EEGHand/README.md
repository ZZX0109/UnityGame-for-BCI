# Game04 右手 EEG 离线回放

**[M3c · 头皮脑电单指伸展与跨轮验证](M3c.md)** 新增 Lee S2 头皮 EEG 五分类、逐物理步单指隔离检查和 OpenNeuro 独立复验。右手加载 `M3c/UHD/development/playback/predictions/R07.jsonl`，日志标为 `EEG_DIGIT_COMMAND`。该轮用于开发和回放，每次决策选择一指伸展，实体手套角度仍缺测。第 8 轮下载中断，第 9–10 轮保留未测。

**[M3b · 单指数据与五指控制复核](M3b.md)** 新增 OpenNeuro 五类头皮运动想象、Ofner S07 小指参考和 Miller 同步手套实验。只有最后一项使用颅内 ECoG，界面和日志单独标记为 `ECOG_OFFLINE_PREDICTION`。对应的右手回放文件是 `M3b/Miller/predictions/R01.jsonl`。

基线 [1598fed3](https://github.com/ZZX0109/UnityGame-for-BCI/commit/1598fed343b3f596421493cb58843ac41be3a369)。支持旧四分类预测（M0）、Ofner 2017 三分类（M1）、[连续开合度（M2）](M2.md) 和 [五路屈伸回放及运动想象分类对照（M3）](M3.md)。控制范围限现有右手的 20 个归一化手指通道，保留 Elena 原生模型、裸露手腕与前臂、左手、双腕位置、桌面接触和抓握权限。眼动无需开启。

## 在编辑器中查看

1. 打开 `Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity` 并运行。结束自动演示、预设或双手任务，保持空手。勾选桌面面板的 **EEG · 右手离线回放**。默认关闭，不自动读取文件。
2. 点击 **S002** 选择 R12，或在 **选择…** 中打开 `predictions/R09.jsonl`、`predictions/R10.jsonl`。Run 留空选首轮。相对路径从 `StreamingAssets` 起算。依次点击 **加载** 和 **播放**。无效输入整份拒绝。切换文件后要重新加载。
3. 首次建议 1×。0.5×、1×、2× 在启动前选择。暂停保持目标和时钟，物理求解继续运行。**重播** 从该轮 0 秒开始。**停止** 后可恢复手动控制。失焦、禁用和桌面重建也停止回放。若发生持物，交还原抓握流程。
4. 打开 **查看本次控制日志**。每次播放单独保存到 `Application.persistentDataPath/EEGHand/<session_id>/`。`session.json` 记录预测文件 SHA-256、实际模型、初态、端点、版本和计数。`control_trace.jsonl` 记录物理步、源时间、播放时刻、20 通道请求与实际值、手腕、接触观测和绑定状态。`contactObserved=false` 时不能把间距解释为接触。日志来源为 `EEG_OFFLINE_PREDICTION`。

### 如何理解动作

- M0 保留 `HandMotionFrame` 版本 1 的原始意图。`right / both` 请求握合，`left / rest` 回启动姿态。S002 R12 在 2.5、6.6、10.7、14.8、18.9 秒依次预测 `rest / right / right / right / rest`。6.6 秒的提示是左拳，10.7 秒为静息，右手都应合拢。
- M1 只接受每行一个 `eeg-hand/1` 对象的 UTF-8 JSONL。单文件单轮，`source=prediction`、`side=R`、`mode=class`，动作 `OPEN / REST / CLOSE` 在原生张手与握拳姿态间默认映射为 0、0.5、1。分数未校准，仅记录。
- M2 的 `mode=grip` 每帧有一个 `values` 数值，直接在原生张手和握拳之间插值。在同一试次内重复 `trial_id`，各帧有独立时间与序号。仅接受预测，拒绝手套参考和额外标签。
- M3 的 `mode=fingers` 按拇、食、中、环、小指接收五个 [0,1] 数值，各自控制三路屈伸。对掌和侧展取张手配置。S02 的小指只作实验估计，无法提供完整的双向标定。使用 `M3/ME/predictions` 查看五指，使用 `M3/gate/MI/predictions` 查看二阶段三分类。
- 只有一个 FixedUpdate 时钟。写入在上肢处理前完成，之后核对同一步路由。区间左闭右开，空档 `NO_DATA` 返回启动姿态，和 `REST` 分开统计。初始姿态已张开时，`OPEN` 可以没有可见位移。2× 时 0.5 秒命令只有约 0.25 秒的物理时间，平滑过程可能来不及完成。
- 预测入口不能加载 `reference`、`truth`、手套或关节数组。分类评分单独离线配对。持物必须以原工程的物理约束与所有权为准。

## 从数据到预测

以下 PowerShell 命令从 Game04 根目录运行。使用独立的 Python 3.12 环境。实测 Python 3.12.10、NumPy 2.5.4、SciPy 1.18.1、MNE 1.13.2、scikit-learn 1.9.1 和 Unity 2022.3.62f3c1。原始数据、真值和测试输出均放在项目之外。重跑使用新的输出目录。

```powershell
python -m pip install -r Tools/requirements.txt
python -I Tools/test_tools.py
python -B -m unittest discover -s Tools/EEGHand/tests -v
$Evidence = [IO.Path]::GetFullPath("$PWD/../EEG-Evidence")
$Data = [IO.Path]::GetFullPath("$PWD/../EEG-Data")
python Tools/EEGHand/legacy_score.py --out "$Evidence/legacy"
python -B -u Tools/EEGHand/fetch_ofner.py --out "$Data" --workers 8
Invoke-WebRequest -Uri https://zenodo.org/api/records/834976 -OutFile "$Data/metadata.json"
```

已有作者 ZIP 或存放 GDF 文件的目录时可以跳过下载。`fetch_ofner.py` 支持续传、`--session ME` 和可选的 `--proxy`。先做每轮长度及 MD5 比对，完整通过后才生成 `Ofner2017/S02_ME` 或 `S02_MI` 及各自的 `provenance.json`。已验证的目录可直接从 inspect 开始。单轮可独立 inspect，训练需要指定的全部轮次。

```powershell
foreach ($Mode in 'ME','MI') {
    $Out = "$Evidence/S02/$Mode"
    python -I Tools/EEGHand/ofner_verify.py --metadata "$Data/metadata.json" --input "$Data/S02_$Mode.chunked.zip" --out "$Data/Ofner2017" --session $Mode
    if ($LASTEXITCODE) { throw 'GDF verification failed' }
    python -I Tools/EEGHand/ofner.py inspect --data "$Data/Ofner2017" --subject 2 --session $Mode --out "$Out"
    if ($LASTEXITCODE) { throw 'Inspection failed' }
    python -I Tools/EEGHand/ofner.py decode --data "$Data/Ofner2017" --subject 2 --session $Mode --train 1,2,3,4,5,6 --val 7,8 --test 9,10 --seed 42 --out "$Out"
    if ($LASTEXITCODE) { throw 'Decoding failed' }
    foreach ($Group in "$Out/validation",$Out) {
        python -I Tools/EEGHand/score.py --pred "$Group/predictions" --truth "$Group/reference" --out "$Group/report"
        if ($LASTEXITCODE) { throw 'Scoring failed' }
    }
    python -I Tools/EEGHand/ofner_check.py --data "$Data/Ofner2017" --out "$Out"
    if ($LASTEXITCODE) { throw 'Isolation audit failed' }
}
```

| 输出 | 可复核内容 |
| --- | --- |
| `inventory.json`、`auxiliary_quality.csv` | 原始文件 SHA-256、软件版本、96 路通道和剔除理由、标注频次、窗口采样点、辅助通道质量 |
| `split.json`、`model_meta.json` | 整轮划分、原始试次序号、拟合轮、类别顺序、时间窗和批量推理耗时 |
| `predictions`、`reference` | 测试轮分文件输出，使用受试者、模式、轮次与 trial_id 配对。验证轮另存 `validation/` |
| `report/metrics.json`、`confusion.csv`、`errors.csv` | 全部试次、分轮结果、静息误触发、训练多数类基线和错例。缺失、重复、错配直接报错 |
| `isolation.json` | 重新拟合复现预测。轮换提示类别并替换辅助通道，比较窗口及预测。扰动每轮中点之后的 EEG，检查之前的预测逐条不变 |

只用前 61 路 512 Hz EEG 做公共平均参考。每轮单独从头因果滤波，四阶 Butterworth 8–30 Hz。按原始提示 1540 握合、1541 张开、1542 静息取 [0.5, 2.5) 秒窗口，每条 61 × 1024。CSP 六分量、标准化与收缩 LDA 只在训练轮拟合。按分类器类别顺序读取分数。提示后 2.5 秒发布，保持 0.5 秒。验证、测试都不拒识，不对结果补标。辅助信号质量审计使用原始 64 Hz 样本，避免尾端空值在重采样后扩散。该读取依赖 MNE 的 GDF 头字段并核验布局，升级 MNE 后需要重新验证。

## Unity 自动验收与逐条审计

用隔离的副本运行，原工程抓握回归会重写 `evidence/R19/traces`。以下示例用同一套测试依次生成 M0 截图与 M1 日志。M0 保留前五条，主动停止，所以不要求完整播放。M1 必须完整。可将 `-eegSpeed 1` 换为 2，并把输出写到另一个目录。测试运行器只加快模拟步执行，不改变固定步长。

```powershell
$Unity = 'D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe'
function Invoke-HandReplayTests($Label, $Mode, $Filter, $Extra) {
    $ArgsText = "-batchmode -projectPath `"$PWD`" -runTests -testPlatform $Mode -testFilter $Filter -testResults `"$Evidence/$Label.xml`" -logFile `"$Evidence/$Label.log`" $Extra"
    $Started = [DateTime]::UtcNow
    $Process = Start-Process -FilePath $Unity -ArgumentList $ArgsText -WindowStyle Hidden -Wait -PassThru
    $XmlFile = Get-Item -LiteralPath "$Evidence/$Label.xml" -ErrorAction Stop
    if ($Process.ExitCode -or $XmlFile.LastWriteTimeUtc -lt $Started) { throw "Unity failed $Label" }
    $Result = [xml](Get-Content "$Evidence/$Label.xml" -Encoding UTF8 -Raw)
    if ($Result.'test-run'.result -ne 'Passed') { throw "Review $Label.xml" }
}
Invoke-HandReplayTests edit EditMode 'EegDecisionTests;PhysicalGraspSceneTests;PhysicalGraspExecutorTests' '-nographics'
Invoke-HandReplayTests m0 PlayMode 'EegPlaybackTests.S002;EegPlaybackTests.Exclusive;EegPlaybackTests.ThreeClass;EegContactPlayTests;PhysicalGraspLabScenePlayModeTests;PhysicalGraspPhysicsPlayModeTests' "-eegEvidence `"$Evidence/m0-final`""
python -I Tools/EEGHand/replay_audit.py --pred Assets/StreamingAssets/Replays/eeg/eeg_S002_predictions.jsonl --session "$Evidence/m0-final/S002-R12"
foreach ($Mode in 'ME','MI') {
    Invoke-HandReplayTests "normal-$Mode" PlayMode 'EegPlaybackTests.HeldOutRunsUsePredictionFilesAlone' "-nographics -eegEvidence `"$Evidence/normal`" -eegRuns `"$Evidence/S02`" -eegSession $Mode -eegSpeed 1"
    foreach ($Run in 'R09','R10') {
        python -I Tools/EEGHand/replay_audit.py --pred "$Evidence/S02/$Mode/predictions/$Run.jsonl" --session "$Evidence/normal/$Mode-$Run" --inventory "$Evidence/S02/$Mode/inventory.json" --require-complete
        if ($LASTEXITCODE) { throw "Replay mismatch $Mode $Run" }
    }
}
```

`replay.csv` 和 `replay.json` 从原始预测与 Unity 日志独立生成。核对源文件哈希、时间、序号、分数、请求向量、同一步应用和实际偏差。`settled_fixed_s` 为最后一次超过 0.02 后的首个稳定采样距离首次提交的模拟秒数，空值表示观察期内未达到。`delay_s` 用回放时钟计量。不要将其当成设备延迟。

## 2026-12-15 首轮结果

Ofner S02 的两种模式各有 10 个 GDF、420 个提示，排除其余四种动作后各保留 180 个窗口。按 108 / 36 / 36 个试次分组。训练集每类各 36 个，固定多数类按预设顺序取 CLOSE，测试平衡准确率为 33.33%。

| 条件 | 验证正确 | R09 | R10 | 测试平衡准确率 | 宏 F1 | 张开 / 握合 / 静息各 12 次中的正确数 |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 执行 ME | 20/36 | 11/18 | 12/18 | 63.89% | 0.6181 | 4 / 9 / 10 |
| 想象 MI | 15/36 | 8/18 | 11/18 | 52.78% | 0.4722 | 8 / 0 / 11 |

**MI 的 12 次想象握合全部误判为张开。** 现有结果无法支持可靠的想象握合控制。原速下四个测试轮的 72 条预测均按文件送达，无跳过或拒绝，期末 20 通道最大绝对偏差均小于 0.000006。最长回放时钟延迟 19.922 ms。右手照常执行错判。独立接触测试保留黄球表面限位，未建立绑定。

20 份 EEG 的哈希各异，但 ME R03–10 与 MI R01–08 各有相同的提示顺序和采样时刻。将来研究跨模式泛化时需考虑这项重合。当前模型各自独立拟合，不使用试次顺序。

## 数据与适用边界

Ofner P.、Schwarz A.、Pereira J.、Müller-Putz G. R.（2017），[BNCI 001-2017](https://bnci-horizon-2020.eu/database/data-sets) · [Zenodo 834976](https://zenodo.org/records/834976) · [作者说明](https://lampz.tugraz.at/~bci/database/001-2017/dataset_description.pdf) · [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/)。本实验筛选三种提示、滤波、切窗、分类并生成衍生结果。旧样例来自 [PhysioNet EEGMMIDB](https://physionet.org/content/eegmmidb/1.0.0/)。不同数据集的 S002 和 S02 独立处理。

任务提示只用于定位、训练和独立评分。ME 与 MI 分开训练，手套和外骨骼均不进入分类。单人、已知提示时间的离线结果不能说明自主控制、临床效果或硬件性能。M3 已验证虚拟手五路控制互相隔离。现有整手任务未证实脑电能独立预测五根手指。
