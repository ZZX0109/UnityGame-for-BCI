# R07 与 B19 的离线脑电复核

`decision_audit.py` 只分析已经保存的决策，不发送控制命令。R3C 历史表、R4 公开记录新回放、32 通道合成演示和跨日自由静息各自出报告。原始信号、标注和导出留在仓库外。建议用 Python 3.12，按以下命令从本目录调用。所有程序输出路径均需是新文件。

## 已核对的范围

| 来源 | 评价单位 | 本次核对结果 | 证据边界 |
| --- | --- | --- | --- |
| [R3C 既有报告](https://github.com/ZZX0109/UnityGame-for-BCI/blob/9c9fd1dfb487fb735aab58391d3e8743be46f624/docs/R3C/RESULTS.md) | S01–15 各 R09、R10，540 次提示与 540 个异步段分别统计 | original / upstream 提示正确 245 / 288，拒判 94 / 0。两者均在 180 个静息提示段出现 65 次动作启动、74 段受影响、58 秒有动作输出 | 已核对旧报告与计分代码。未取得该次实验逐段导出或冻结全量分数库。65 是事件数，74 是受影响段数。360 秒分散在提示后窗口，不外推自由静息每分钟率 |
| [R4 解码器](https://github.com/ZZX0109/UnityGame-for-BCI/tree/ed1fd65b1451f38ba67cbdca54d1a958de9aea64/Tools/BCIMotorLab) 在 Ofner S01 MI 的新回放 | 61 通道、512 Hz，R01–06 训练，R07–08 留出未选择，R09–10 回放 | 两轮分别对齐 144 次决策。合计 55/288 正确、96/288 拒判，接受后 55/192 正确。全程解码后再提取标注，逐运行混淆矩阵与 R4 原版和可选 MotorReview 核对一致 | 一名公开历史参与者，提示只代表预期动作。历史测试折已查看，不能视为盲测。该结果使用 R4 tangent、阈值 0.60，无法替代旧 R3C 复算或临床验证 |
| R4 `fixture(train_sim(), 42)` | 32 通道、250 Hz，训练种子 1000–1011，与演示种子分离 | 176 次合成决策，118 正确、19 拒判。混淆矩阵与 R4 原版一致 | 仅检验协议与对齐 |
| B19 跨日自由静息 | 冻结后独立新日期的专用静息记录与重复张握 | 合成输入已覆盖分母、反向、拒判、延迟、重复文件、冻结条件 | 无现场数据。尚无真实每分钟误启动率或跨日结论 |

R4 S01 每次提示后取八个 250 ms 步进决策。R09、R10 都在最后一个已闭合提示段之后遇到 `invalid_signal` 而停止。报告保留 `truncated=true`，仅复核有效前缀内的完整标注。两轮分别有 1291、1308 次有效决策，其中各 144 次命中标注范围。空白区不当静息。

| S01 新回放 | 静息启动次数 / 受影响段数 / 静息段数 | 张手命中 | 握拳命中 | 出现反向 | 正确新启动 | 首次命中 P95（ms） |
| --- | --- | --- | --- | --- | --- | --- |
| R09 | 5 / 6 / 6 | 0/6 | 4/6 | 5/12 | 2/12 | 788.3（4 段） |
| R10 | 2 / 3 / 6 | 2/6 | 3/6 | 6/12 | 2/12 | 2008.6（5 段） |
| 合并 | 7 / 9 / 12 | 2/12 | 7/12 | 11/24 | 4/24 | 1725.8（9 段） |

每个动作段内至少一次输出目标即为命中。动作从上一段延续可以命中，但不计新启动。仅 REST 或 REJECT 进入动作才算启动。直接张握切换可以产生反向，不计重新启动。反向与命中可以在同段同时出现。合计 9 个命中段中有 7 个全程无反向，15 个动作段未命中，1 个动作段全拒判。延迟从原提示算到首次正确决策，仅在命中段上做线性分位数插值，合并时重新计算，不能平均两组 P95。它不包含手部执行、传输或渲染时延。

## 重放 S01 并检查来源

[数据说明](https://lampz.tugraz.at/~bci/database/001-2017/dataset_description.pdf)及 [Graz S01_MI.zip](https://lampz.tugraz.at/~bci/database/001-2017/S01_MI.zip) 对应 [Ofner 等公开数据](https://doi.org/10.5281/zenodo.834976)。本次下载包 SHA-256 为 `3aab9ecf0d9728cc5e8aa0d64214b5fcd5590cf3fe71ba4f65822d94109f9a9f`，已核 ZIP CRC，未获得独立发布方摘要。请遵守数据使用条件。只在本地受控目录操作。

令 `R4` 指向上述提交的可信独立工作区，`D` 指向解压后的外部目录。按原始文件名把 R01–06、R07–08、R09–10 分别放在 `train/`、`validation/`、`test/`。本次用 Python 3.12.14、mne 1.13.2、numpy 2.3.5、scipy 1.17.0、scikit-learn 1.8.0、threadpoolctl 3.6.0。下例用绝对路径变量。

```sh
for n in 9 10; do
  GDF="$D/test/motorimagination_subject1_run${n}.gdf"
  (cd "$R4" && python -B -m Tools.BCIMotorLab recorded "$D/r$n.jsonl" \
    --subject 1 --method tangent --input "$GDF" --train "$D/train") || exit 1
  python -B ofner_targets.py --r4 "$R4" --subject 1 --train "$D/train" \
    --reserved "$D/validation" --gdf "$GDF" --stream "$D/r$n.jsonl" \
    --out "$D/r$n.csv" > "$D/audit$n.json" || exit 1
  (cd "$R4" && python -B -m Tools.BCIMotorLab.evaluate --input "$D/r$n.jsonl" \
    --targets "$D/r$n.csv" --label-source annotation --out "$D/eval$n.json") || exit 1
done

python -B decision_audit.py --r4 "$D/r9.jsonl" "$D/r9.csv" --r4 "$D/r10.jsonl" "$D/r10.csv" \
  --kind annotation --cue-offset-ms 501 --ofner-audits "$D/audit9.json" "$D/audit10.json" \
  --out "$D/s01.json"
```

原生 JSONL 缺少原始 GDF 摘要。为避免靠文件名猜关联，`ofner_targets.py` 先查切分与文件摘要，在指定 R4 工作区重新训练并重放。逐包核对时钟、预测、动作、来源、停止原因与分数（绝对容差 1e-9），通过后才从测试 GDF 读取提示作为事后参考。标注不进入决策过程。审计信息从标准输出保存。复核多个运行时按顺序传入 `--ofner-audits`，校验两份导出的摘要、训练与保留集、代码版本和测试文件互异。摘要不能证明采集身份或采集日期。

GDF 的 1540、1541、1542 分别对应握拳、张手、静息。对提示样本 c，R3C 的时间窗为 (c/512 + 0.5, c/512 + 2.5] 秒。整数毫秒决定时刻对应 CSV 半开区间 `[floor(c*1000/512)+501, floor(c*1000/512)+2501)`。故用 `--cue-offset-ms 501` 把延迟原点还原到向下取整的提示毫秒，误差小于 1 ms。独立脚本已逐字节核对本例两份参考 CSV。请勿对普通直接标注或其他时钟沿用此偏移。

## 导入原生 R3C 归档或 R4 流

```sh
python -B decision_audit.py --r3c "$D/retest" --out "$D/r3c-check.json"
python -B decision_audit.py --r4 "$D/demo.jsonl" "$D/demo.csv" --kind synthetic --out "$D/demo-report.json"
python -B -m unittest discover -p test_decision_audit.py
```

上述分析只需标准库。可追加 `--motor-review "$BIO/Tools/MotorReview"` 指向可信肌骨分支，使用其 `rescore.score` 再核对混淆矩阵、覆盖率及准确率。该选项会导入代码。输入数据不能指定代码路径。

- R3C 需要 [replay.py](https://github.com/ZZX0109/UnityGame-for-BCI/blob/9c9fd1dfb487fb735aab58391d3e8743be46f624/Tools/R3C/replay.py) 输出的 `audit.json`、`trials.csv`、`segments.csv`。按方法、受试者、运行、试次配对，校验摘要、每轮六次每类、每方法 540 段、各方法同一参考与 30 份不同来源。按 [原算法](https://github.com/ZZX0109/UnityGame-for-BCI/blob/9c9fd1dfb487fb735aab58391d3e8743be46f624/Tools/R3C/metrics.py) 从右端点、128 样本网格和八条命令重算首次命中、反向及启动。归档没有窗外完整决策，前帧是否活跃依赖 `carry_in`。训练与选择切分沿用旧记录声明，无法从结果证明训练无泄漏。仅有预览 `decisions.ndjson` 或汇总表无法补出该信息。另用旧版 metrics 随机生成 2 × 540 段合成输入（种子 791），逐段核对计数与时刻。
- R4 使用 `neuralife.motor/1` 原生解码 JSONL 与无标题三列 CSV `session,tMs,OPEN|CLOSE|REST`。空第三列结束当前区间，时间严格递增，半开区间内只对齐有效决策。另两种来源为 `--kind annotation` 和 `--kind plan`。计划不能证明实际动作。无决策覆盖的已标注区间记入 `unobserved_intervals`，不计成有效段。无命中的 P95 留空。心跳不重复计数，重复会话、重复决策流、标签夹带、错序或模型不一致会报错。尾部信号丢失时仅允许在最后一段明确闭合后终止。
- 参考 `test_decision_audit.py` 中可直接运行的合成用例。R4 演示流和提示可由原版 `Tools.BCIMotorLab.evaluate.fixture(train_sim(),42)` 分别生成，CSV 各行在返回的时间与类别前加会话号。不要将合成数据标为记录回放。

## 跨日 B19 输入

`python -B decision_audit.py --study "$D/freeze.json" "$D/study.json" --out "$D/days.json"`

在查看新日期测试集前固定同一模型、阈值与代码版本。冻结文件示意如下，占位符均替换成小写 64 位 SHA-256。训练与选择记录以原始文件摘要登记。

```json
{"schema":"motor-freeze/1","frozen_on":"2026-05-01","model":"tangent","threshold":0.6,
 "decoder_sha256":"<模型及配置摘要>","train":["<训练记录摘要>"],"select":[]}
```

按日期列出每个独立记录。流和标注路径相对清单目录，摘要针对原文件字节。每个记录须有不同 session。下例只展示一条，另加 `phase=repeat` 记录和其他日期。

```json
{"schema":"motor-study/1","lock_sha256":"<冻结文件摘要>","runs":[
  {"day":"2026-05-02","phase":"free-rest","raw_sha256":"<原始记录摘要>",
   "decoder_sha256":"<模型及配置摘要>","stream":"rest.jsonl","stream_sha256":"<决策摘要>",
   "targets":"rest.csv","targets_sha256":"<参考摘要>"}
]}
```

只允许冻结日之后的 R4 recorded、独立事后标注与无丢失的完整运行。自由静息需声明为专门无提示记录，CSV 从 `session,0,REST` 连续到 STOP，中间不切段。按天累加从首次有效决策到 STOP 的暴露秒数，启动次数乘 60 后除以暴露秒数。没有专门记录时频率留空。重复任务的静息段单列，不参与每分钟率。每类至少两段且有专门静息记录时 `has_both_tasks` 为真，只描述覆盖情况。真实日期、模型冻结时间、原始文件身份和无提示条件依赖受控采集记录，工具无法自行鉴定。跨日测试和设备验收仍需现场完成。

## 找回旧目录后先清点

用 Python 3.11 或更高版本在已获准的本地目录运行。优先找当次 `retest` 导出，复核已保存的事件只需三份文件。要从头运行旧模型再查第二个目录。

```powershell
python -B r3c_files.py retest "D:\path\to\retest"
python -B r3c_files.py root "D:\Neuralife-R3C\root"
```

工具仅读取指定目录中预定的相对路径，使用文件字节摘要，不加载数组、不遍历其他文件夹。第一种检查 audit.json 和两张 CSV 的摘要，随后仍需用上面的 decision_audit 重算。第二种按 [R3C 数据接口](https://github.com/ZZX0109/UnityGame-for-BCI/blob/9c9fd1dfb487fb735aab58391d3e8743be46f624/Tools/R3C/data.py) 枚举 231 个文件，其中 212 个有上级清单摘要可核对，另 19 个只检查可读的非空 JSON 对象。报告列出缺件或链接、空文件、损坏、无参考摘要和内容改变。正常退出仅说明本地清单检查通过，仍需独立核对归档来源、外部冻结摘要、源版本和划分并执行旧版 validate-data。若只有新重建结果，须与旧实验分别报告。
