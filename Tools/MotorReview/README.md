# EEG 决策离线复算

在本目录运行 Python 3.11+，不依赖 Unity。只处理已经冻结的预测，不训练、不修改原分类器，不写设备。

```sh
python -B -m unittest -v
python -B rescore.py --legacy ../../Assets/StreamingAssets/Replays/eeg --out legacy.json
python -B rescore.py --demo --out demo.json
python -c "import json,rescore;print(json.dumps(rescore.demo()))" > example.json
python -B rescore.py --input example.json --out scores.json
```

- 旧 M0 用项目的 EEGHand/legacy_score.py 配对主键和文件摘要。eeg_decode.py 中训练轮为 04/06，验证轮为 08/10，复测为 12/14。复算仓库 c654e88 的提示分类得到 S001 10/52、S002 12/53、S003 17/52。原预测没有拒判，未重做训练或推断在线效果。
- motor-eval/1 每个文件一种来源和模式。sim32 为 32 路 250 Hz，history61 为 61 路 512 Hz。参考 [R4 的架构说明](https://github.com/ZZX0109/UnityGame-for-BCI/blob/5b84784f8ddaaebaca12b231750cd6e332ee86d0/Docs/BCIMotorLab/ARCHITECTURE.md)。合成演示种子 42 与训练 1000–1011 分开。历史 Ofner M1 按被试和条件固定训练轮 01–06、验证 07–08、测试 09–10。用稳定的来源、被试、条件和轮次组合标识 recording。工具检查分区重叠、逐窗唯一性和标签串入决策，不能凭清单证明原训练无泄漏。示例仅手写了三个决策，未读取实际 EEG。
- cued、async、demo 各文件独立汇报。[R3C 原表](https://github.com/ZZX0109/UnityGame-for-BCI/blob/9c9fd1dfb487fb735aab58391d3e8743be46f624/docs/R3C/RESULTS.md)的 180 个静息提示窗内有 65 次新启动、74 个受影响窗。二者含义不同，延续自窗口前的动作也会影响窗口。未取得原批逐窗文件，未独立复算。不能换算为现场每分钟误启动次数。不要和 M0、演示或异步事件合并。
- 行为真值，列为预测，末列 null 为拒判。coverage 为非拒判数除以全部窗数。accuracy_all 分母含拒判，accuracy_accepted 只计有判决的窗。每类 F1 为 2×命中数除以真值数与预测数之和。真值存在但无命中记 0，无真值记 null。
- 只有等频、无拒判、准确率至少达到随机水平的提示分类，且明确声明等概率、独立选择、对称错误假设 assume_symmetric=true，提供正的完整 elapsed_s（含等待、提示和休息）时才给出 Wolpaw 模型的理论 bit/min。其余为空。不能用重叠窗口长度之和当总耗时。

R4 基线 5b84784 通过独立工作树复验。按 Tools/BCIMotorLab/regression.py --urdf 和 run_csharp.py 运行，Linux 下 211 项 Python 通过，Windows 文件锁一项未运行，独立 C# 34 项通过。Unity、Windows 构建及硬件均未验收。此目录是独立工具，未修改另一个工程的计分器。

## R05 三格式对账

对同次离线导出的 neuralife.motor.results/1 目录运行 `python -B reconcile.py /path/to/report`。要求包含完整的 results.json、frames.csv 和 report.html。以 JSON 时序重算决策、拒判、有目标时的误触和 HTML 事件顺序。逐帧核对三路 CSV、STOP 空向量和 HTML 主表请求数、成功率与掉落数。零尝试时成功率和无真值时误触必须为空。只核对导出一致性，不重跑物理，不校验可选的历史配对附表。HTML 结构变更时需同步升级解析器。

在 R4 5b84784 独立 .NET 8 逻辑测试的脚本夹具中，保留该次临时导出后核对了 361 帧、1,083 行和 9 条事件。三路各 1 次请求，第二路模拟脱手 1 次。此处的三路为虚拟反馈。


## 与旧结果对照

`python -B confidence.py /path/series.json --out review.json` 按完整置信度序列重算强制选择、全窗含拒判与仅已接受三种口径。全窗中拒判计入真值类别的漏判。宏 F1 按存在真值的类别等权，已接受子集若丢失某类则分母也发生变化，须对照每类 support。示例见 test_confidence.py。文件须在项目外，禁止上传原始信号或可识别记录。

```json
{"schema":"confidence-series/1","origin":"fixture","labels":["A","B"],"threshold":0.6,"truth":["A","B"],"methods":{"example":{"predicted":["A","A"],"confidence":[0.6,0.7]}}}
```

只允许完整等长的单次独立预测序列。生产记录须由上游先按同一唯一事件键对齐。截短的置信度预览不能用于复算。恰好等于阈值时接受。示例完整宏 F1 为 1/3，漏判的类别为 0。只有满足上文 ITR 条件且显式传入 `elapsed_s` 与 `symmetric` 才会出数。

## B24 独立核对提示对照

复用 [M3c 的冻结流程](../EEGHand/M3c.md) 和项目的 EEGHand 依赖。用该文档中的随机条件获取、分批锁定和评估命令，完成 finger_confirm evaluate 后执行下列命令。若只有最终统计表而无数据、锁文件与模型，脚本会停止。

```sh
python -B finger_review.py --data /path/FingerMI --root /path/Scalp --out review-fingers.json
python -B -m unittest discover -v
```

数据来自 [Damm、Jiang、Demosthenous，OpenNeuro ds008446 v1.0.1](https://openneuro.org/datasets/ds008446/versions/1.0.1)，CC0。仅复算已公开的既往结果。使用 13–20 号确认组，18 号首轮不完整，按旧规则排除。检查摘要、来源、通道、触发点与五试次分块。每人第 1 轮前 60 个试次校准，另 15 个不拟合，第 2 轮 75 个试次评价。复核训练结果，实际评价只读冻结参数。

主方法为提示后 1–5 秒中央区空间协方差。对照分别为提示前 1 秒中央区特征和提示后第 1 秒后部电极的诱发反应。后一项为补充的视觉相关对照，无法代替独立的仅看提示条件。每 5 个试次包含每指各 1 次，分块正确率的等权均值等于平衡准确率。每人分别重抽 15 个完整块，同一批索引用于所有方法。20,000 次重采样得到条件百分位区间。合计区间反映本组内部波动，不能外推新受试者。

实际重新运行 7 人、525 次，主方法 113 次命中，提示前 103 次，后部诱发 122 次。主方法相对两组对照的差值区间都包含 0。无新受试者、独立视觉条件或同步手套，手侧未确认，不启用控制。
