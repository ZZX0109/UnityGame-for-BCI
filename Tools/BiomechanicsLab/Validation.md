# B08、B13、B20 离线验证

## 能从历史记录确认什么

在包含下表提交的 UnityGame-for-BCI 检出目录，进入 `Tools/BiomechanicsLab`，使用 [现有依赖](requirements-physics.txt) 和 Python 3.12。以下命令通过 Git 对象读取既有软件测试和预测结果，不检出旧场景，不输出个人记录。如果是浅克隆，需先取得对应提交。程序不下载额外生理数据。

```sh
python -B history_probe.py
python -B -m unittest -v test_validation
python -B -m unittest -q
```

| 证据 | 本次重算 | 不适用的判断 |
|---|---|---|
| [B6 旧 Unity 保存模型](https://github.com/ZZX0109/UnityGame-for-BCI/tree/ed1fd65b1451f38ba67cbdca54d1a958de9aea64/evidence/B6/game04-upper-limb-entry-r1) 的 `upperlimb-bilateral-motion-v4.ndjson.gz` | 3,934 帧，左右各 1,967。使用记录段长和七自由度默认实验室轴时最大腕位差约 332.5 mm。分别用每侧首帧确定局部节段向量，再仅用后续记录的肩位和两段旋转重放，余 3,932 帧最大位置残差约 0.000216 mm。 | 旧骨架的中立位与默认轴不能直接互换。后一个结果只检验同一软件骨架的坐标一致性，不是独立人体测量。 |
| [B7 旧 Unity 记录器](https://github.com/ZZX0109/UnityGame-for-BCI/tree/ed1fd65b1451f38ba67cbdca54d1a958de9aea64/evidence/B7/shared-runtime-r1/game04-traces) 的 `upper-limb-v5-20261207T185146000Z-e26d58f7718e4abd8de6539d23c66a7c.ndjson` | 按逐帧协议识别左侧 v5 和右侧 v4 各 1 帧。连同 B6 共 3,936 帧经 `motion.analyze_rows` 检查，全部缺外载，0 帧可给出已知外力下的净力矩。 | 没有为缺失负载补零，没有用仿真算出的力矩替代参照仪。 |
| [历史 M0 预测与标注](https://github.com/ZZX0109/UnityGame-for-BCI/tree/62e9d49877e3ca724eeeb7b09bd7d084a04237b3/Assets/StreamingAssets/Replays/eeg) 的 `eeg_predictions_all.jsonl`、`eeg_truth_all.jsonl` | 用匿名对象、轮次、开始时间、时长配对，157 对中 39 对四分类相同。另三份提交 aa6f04bc、9c9fd1df、ed1fd65b 引用相同内容，程序核对 Git 对象后仅计算一次。 | 四类为左、右、双侧和静息，不能解释为张握命中、取杯成功或跨日增益。 |
| [历史眼动](https://github.com/ZZX0109/UnityGame-for-BCI/tree/d5572b040a53f6d5877c1ba3de3bef95ad294543/Tools/EyeTracking/Evidence-1215) | `filter-comparison.csv` 中 15 行都是 Synthetic。`scene-summary.json` 声明鼠标与合成时间。 | 缺少与上述 EEG 同一会话的眼、手和肌电。禁止跨实验拼接。 |

在 Unity 工程中还按路径筛查了相关历史分支的候选数据文件。路径检索不覆盖文件全部内容或现场离线存储。结合 [DB8 导出脚本](https://github.com/ZZX0109/UnityGame-for-BCI/blob/6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5/Tools/db8_export.py#L3-L25)、[R3A 已知缺口](https://github.com/ZZX0109/UnityGame-for-BCI/blob/05d6921166c53fca5fcf91334c4e680063f6dd00/docs/R3A/KNOWN_ISSUES.md) 和 [R3A 状态](https://github.com/ZZX0109/UnityGame-for-BCI/blob/05d6921166c53fca5fcf91334c4e680063f6dd00/docs/R3A/STATUS.md)，可确认所查 DB8 手套与肌电在对侧，归一化手指量不提供关节角度。未找到满足 B13 或 B20 的完整配对记录，两项历史增益均留空。

## 先复跑合成夹具

```sh
python -B validation_demo.py --out check-01
python -B validation.py freeze B08.plan
```

第一条命令生成 `elbow` 和 `cup` 两个独立目录，分别包含 `plan.json`、`ledger.json`、输入及 `report.json`。合成输入、测量仪器和审批字段的单测替身均不构成实测证据。第二条命令核对本版 [B08 工程方案样例](B08.plan) 对应的代码和配置，规范化 SHA-256 为 `1bcbba4035b7e49b97505db736f7f31a361ba940b6de9c91421bdf10334c6ad9`。示例日期与人物均为构造值，不能作为现场预注册。

## 冻结与留出

1. **采集前**　在获准的本地环境运行 `python -B validation.py template elbow` 或 `python -B validation.py template cup`，将输出保存为一份新方案。按实际场景填写匿名对象、批次、侧别、设备别名、日期、试次与阈值。脱敏现场输入的方案及清单用 `origin=deidentified`，填写内部授权索引 `approval`。不上传现场材料。B08 与 B20 分开冻结。
2. 执行 `python -B validation.py freeze plan.json`，在采集前将打印的第一份摘要、日期、依赖版本与方案一起独立归档。工程代码、阈值或划分变化后须按新方案重新验证。采集、调参、验证各阶段使用相应方案。日期要求为冻结日早于调参日，调参日早于留出日。
3. **采集后、评分前**　参照夹具建立 `upper-limb-ledger/1` 清单。每条记录绑定匿名对象、批次、侧别、日期、会话、辅助状态、划分和相应文件的相对路径与原始字节 SHA-256。不得有同一文件重复、越出目录、漏项、额外试次或同会话跨组。执行 `python -B validation.py seal ledger.json`，另行保管第二份摘要。
4. **独立复算**　使用前面两次保管的摘要。完整样例如下，其中大写参数需要替换为先前记录值。

```sh
python -B validation.py run plan.json ledger.json --plan-pin PLAN_SHA256 --ledger-pin LEDGER_SHA256
```

摘要用于发现内容变化，不能证明时间、审批或仪器来源。复算时临时重算双方摘要会失去篡改检查意义。独立归档、仪器校准、标签盲法、同步来源和物理独立性仍需现场核验。

## B08 与 B13　固定肩位的肘屈曲保持

- 选择上臂竖直、腕中立、躯干静止、无辅助的一段同侧保持。演示前臂 0.26 m、手端延伸 0.08 m，单一竖直向下外力作用于距肘 0.34 m 处。训练载荷 0、0.10、0.20、0.30 kg，留出另一天的 0.15、0.25、0.35 kg。每个对象每个重量一条独立试次。先核对肘角零位和轴方向，超出场景时另建协议。
- 同侧角度、外力、屈伸肌电、独立测力仪用四个不同标识。要求实测角度来源 `provenance=6`、外力 `origin=sensor`，其余字段沿用 [运动与外力协议](README.md)。每条 `elbow-loads/1` 行额外写入 `batch`、`subject`、`session` 和 `day`，与清单一致。同步时间、侧别、epoch、revision、运动文件摘要、质量标志与电极位置逐项核验。首帧作为段起点，之后至少 10 个有效物理样本。动态段、缺外力、供力不足或信号缺失均停止正式比较。
- 仪器误差示例上限为独立测力 0.025 N·m、竖直力 0.1 N、位置 2 mm。单试次 `uncertainty` 记录实校误差。对外力项采用保守上界 `参照误差 + 力误差 × 作用距离 + (最大载荷重力 + 力误差) × 位置误差`，约 0.0661 N·m。这个范围未包含人体段参数、运动学偏差等误差。
- 保留未经拟合的净力矩基线。同时用完全一致的有效帧和试次，对照运动学、加外力与肌电、再加净力矩、再加六条路径特征。仅训练集标准化和拟合，评分时才使用留出力矩。按对象报告误差、退化试次、极值及 1,000 次配对重采样描述区间。未拟合净力矩和完整组须同时满足 MAE ≤ 0.25 N·m、最大单试次误差 ≤ 0.5 N·m。相对信号组和净力矩组的两组误差变化区间上界均须 ≤ −0.10 N·m，才进入下一次离线复核。默认保留简单基线。少量留出称重试次不支持人群推断。

## B20　同次取杯的四路对照

每个匿名对象在相同批次、侧别、无辅助的想象和尝试条件下分别留出新一天。现场接入口复用 [B17–B20 算法](Study.md)，特征窗口为 100 ms。要求 `cup-clocks/1` 各流具有同一会话和匹配的时钟事件、同一批次、对象、条件、侧别、日期、仪器标识和 `role=observed_feature`，会话填写已冻结的特征版本和 `labels=independent_cues`。确认特征在训练期冻结，禁止把提示或标签编码为预测输入。数据是已脱敏的因果窗口分数，程序不解析原始波形。

- 每条试次都保留眼动、动作、肌电、脑电四路。错批、重复窗口文件、缺窗、校时超限、无法满足共同误触预算或无足够共同命中时拒绝输出增益。至少 3 位对象，每个方向至少 5 次，静息至少 60 秒。
- 四种方案分别在调参日选择阈值，留出日共同要求静息误启动每分钟不超过 1 次、只看和取消等对照零启动。保留张握召回、拒判与反向。按人分张握配对重采样召回差，延迟只比较共同正确的试次，另存命中数，避免将漏选当成快速响应。
- 按条件对人配对重采样。只有脑电相对肌电的平衡召回差区间下界大于零、平均延迟差区间上界不大于零且无召回退化者，才进入额外离线评审。只读评估工具不连接硬件，任何结果都不授权启用控制。
