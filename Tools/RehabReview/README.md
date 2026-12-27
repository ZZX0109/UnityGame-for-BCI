# 三分支训练复盘与离线回归

[W02 运行时观察及手腕和指尖复核](Station.md)支持可选会话中止与逐帧工位检查。

新增[标定、计划、故障及版本复盘](Phase3.md)。用 `review.py` 读取已导出的本地摘要，生成一份 HTML 总览、JSON 和 CSV。用 `run_checks.py` 在三个独立工作区里执行工程回归。无须合并代码或修改 Unity 设置。

[R07 与 B19 脑电复核](DecisionAudit.md)包含 R3C 导出校验、R4 公开记录回放、标注对齐和跨日自由静息统计。

## 只查看分析报告

`review.py` 只用 Python 标准库。输入任选一项或多项，使用新的输出目录。下面假设已有经过授权的本地导出文件。

```sh
python -B review.py --grip path/first-release.json --stability path/windows-result.json --game path/rounds.csv --game-origin editor --arm path/results.json --out path/overview
```

打开 `overview/index.html` 并切换模块。与计算相关的数值可在 `metrics.csv` 查看。百分比保留分子、分母，零分母留空。每条命令仅接受每种输入一份文件。不同构建、采集条件和辅助设置分别出报告。不要根据文件顺序配对人或试次。

| 选项 | 上游 | 如何解读 |
| --- | --- | --- |
| `--grip` | [GripReview](../GripReview/README.md) 的 `first-release.json` | 按来源、模式和策略分开统计物体试次。旧格式缺少策略则单列。解除事件只表示所有权变化。 |
| `--stability` | [独立标注](../GripReview/guarded-pour.md) 的 `stability.py` 标准输出 | 左右手分别查看未建立持有、搬运中断、负例误抓、延迟及未知窗口。120 ms 是工程观察阈值。 |
| `--game` | 游戏分支 `Tools/GooseCove/report.py` 生成的 CSV | 必须同时传 `--game-origin synthetic`、`editor` 或 `device`。按练习、评测、旧版未知用途及构建分开，再按控制来源、手侧、策略和关卡分栏。满槽失败与重置或中止分别统计。设备版 v2 必须有构建 GUID。配置被拒绝的开局单列，重置或未结束的开局仍在分母内。不同布局及用户几何未严格配对，配对分析另用游戏分支的 `pairs.py`。 |
| `--transfer` | 游戏分支 `cup_transfer.py` 的 `goose-cup-comparison/1` | 只读取上游已检查的单对取杯结果。计算完成时间差前核对两次都观察到达标搬运。实验映射需独立登记。 |
| `--arm` | 肌骨分支 `Tools/BiomechanicsLab/arm_lab.py` 的 `results.json` | 报告支撑前后同帧各轴需求差的中位数。静态不可行和实际模型残差超限分开统计。前馈模式仅限合成轨迹。 |
| `--checks` | 本目录 `run_checks.py` 导出的 JSON | 模块通过、失败及未完整执行分列。无结果的检查不得当作通过。 |

本工具不重建原始时间轴，不识别受试者，不输出诊断、个人肌力或设备控制量。上游须核实脱敏、来源与标定。真实数据只在批准的本地环境内处理。即使不含姓名，行为时序和生理记录也不得随工程提交。

## 复现三分支工程检查

在可信的三个独立工作区分别检出 `codex/vr-grasp-stability`、`codex/vr-goose-sorting`、`codex/upper-limb-musculoskeletal`。在抓取分支本目录执行。建议 Python 3.12，激活装有肌骨分支 `Tools/BiomechanicsLab/requirements-physics.txt` 的环境。全套检查还需要 C++17 编译器 g++、Bash、Node.js 22 或新版和 .NET 8 SDK，设置 `DOTNET_ROOT` 为 SDK 安装目录。

```sh
python -B -m unittest discover -v
python -B run_checks.py --goose /path/to/goose --arm /path/to/bio --out /path/to/checks.json
python -B demo.py --goose /path/to/goose --arm /path/to/bio --checks /path/to/checks.json --out /path/to/demo
```

第二条命令运行 14 组检查。包含本工具、抓取、游戏、肌骨的 Python 测试，抓取、观察会话、游戏和肌骨轨迹的独立 C# 回归，游戏的 Node 用例与模型结构，以及肌骨物理环境检查。MuJoCo 的刚体数值对照在肌骨 Python 测试中执行。任何命令失败、超时或发现 Python 或 Node 跳过用例，整体返回非零。默认每组超时 120 秒。终端保留具体原因，JSON 保留提交号、检查状态和用时。命令会运行指定工作区的代码，请使用已核实的工作区。

第三条命令也可省略 `--checks`，只需满足 Python 及 MuJoCo 依赖。它用合成输入运行四个实际导出程序，生成 `overview/index.html`、`arm/index.html` 和 `arm-preview/index.html`。游戏样例为人工事件序列，检查导出和汇总，未运行 Unity。最后一个页面使用已知下一帧的合成目标，只验证方程内部一致性。

## 验收边界

本工具的分支只有抓取实验和汇总代码，游戏和肌骨代码仍在各自分支。不同分支独立运行离线检查。后续在 Unity 2022.3.62f3c1 执行 EditMode 和 PlayMode，用 PICO 复核穿模、误掉、粘手、取消恢复、帧耗和输入可达范围。肌骨对照另需 Unity 实际轨迹、独立外力仪器和同侧肌电。保留不满足阈值的结果及所有失败尝试。
