# Neuralife R3 A | 试次回看和单机复现

先看 [阶段状态](STATUS.md)，按 [独立复现](REPRODUCE.md) 生成 `offline/index.html`。本机原始联调记录也可打开 `A/results/demo02/index.html`。选 `cup-ok`，观察 780 ms 合手候选在 800 ms 收到同杯的新注视后确认，切到 `cup-switch` 比较 800 ms 换杯时的撤销。

| 入口 | 能复核的内容 | 数据性质 |
|---|---|---|
| `cup-ok`，切换 E / G / EG / EGH | 杯 A、杯 B 与水瓶。动作与目标分开显示，接触和持稳由事件单独证明 | 同一合成时钟的匿名夹具 |
| `no-wrist`、`cylinder-drop`、`touch-return`、`pour-support` | 依次检验缺腕点、非主动掉落、折返分段、双侧支撑 | 合成，不能评价真人 |
| 宿主 `T001`、`T002`、`T003` | 取杯、触碰返回、触碰后超时。选择左右腕或返回段，拖动时间轴查看速度和位置 | B1710-03 的 Unity FK 估算，未配对 EEG 或真实眼动 |
| 历史 `009-006` | 参考张手，切空间却给出合手。动作回执有接触与持稳，不能反推预测正确 | Ofner 公开 MI 加独立 SDK 回执，两个时钟 |
| 算法对照、信号与验证 | 三套阈值，两种分类器，四个训练与测试组合，静息事件，六路 LSL 和规则明细 | 历史、合成分别列出 |
| 现场 | 取得授权、配置与同步标注后另建批次 | 本轮未测，没有现场分数 |

## 在研发机重建

以下 PowerShell 从 **A 的仓库根** 运行。Python 3.12.10，依赖固定于 `Tools/R3A/requirements.txt`。测试或输出目录始终选空目录。完整 demo 会在独立会话发合成脉冲及 1× 历史文件，限本机 LSL，约六至七分钟。任何分块不一致会以非零状态退出。无 Unity、设备或网络下载依赖的最小运行只需标准库。

```powershell
# 从本仓库根目录运行，第二台电脑的独立路径见 REPRODUCE.md。
$root = $env:NEURALIFE_R3_ROOT
if (-not $root) { $root = Join-Path $env:LOCALAPPDATA 'Neuralife\R3_20261221' }
$a = Join-Path $root 'A'
$p = "$a\env\Scripts\python.exe"
$h = Join-Path $a "local-input"
$s1 = "$h\EEG-Data\Batch05\Ofner2017\S01_MI"
$s2 = "$h\EEG-Data\Ofner2017\S02_MI"
$s3 = "$a\data\Ofner2017\S03_MI"
$inputB = "$root\B\outbox\B1710-03"
$actions = "$a\results\legacy-traces\causal.csv"
$out = "$a\results\repro-$(Get-Date -Format yyyyMMdd-HHmmss)"
$env:PYTHONDONTWRITEBYTECODE = '1'
$env:OPENBLAS_NUM_THREADS = '1'
$env:MKL_NUM_THREADS = '1'
$env:MPLCONFIGDIR = "$a\mpl"
& $p -B -m Tools.R3A --help
& $p -B -m Tools.R3A validate --input $inputB
& $p -B -m Tools.R3A report --out "$out-fixtures"
```

完整演示只需这一条命令。打开 `$out\index.html`，运行记录见 `run.json`。

```powershell
& $p -B -u -m Tools.R3A demo --root $root --s1 $s1 --s2 $s2 --s3 $s3 --input $inputB --actions $actions --out $out
```

只需现有结果时可秒级重建界面。没有 B 快照或 SDK 回执时删除相应参数，留空状态会明确显示。`--s3` 可省略，此时只评估前三组。`--actions` 必须搭配历史实验。单独运行下列子命令可定位失败阶段。

```powershell
& $p -B -m Tools.R3A report --out "$out-view" --input $inputB --actions $actions --eeg "$out\eeg" --lsl "$out\lsl"
& $p -B -m Tools.R3A metrics --input $inputB --out "$out-motion"
& $p -B -m Tools.R3A replay --input Tests/R3A/fixtures/04_eg_switch.ndjson --out "$out-switch"
& $p -B -m Tools.R3A eeg --s1 $s1 --s2 $s2 --s3 $s3 --out "$out-eeg"
& $p -B -m Tools.R3A lsl --root $root --out "$out-pulse"
& $p -B Tests/R3A/site_sim.py --root $root --out "$out-sim"
& $p -B -m unittest discover -s Tests/R3A -v
& $p -B Tests/R3A/acceptance.py $out --legacy "$a\results" --input $inputB --first "$a\results\experiment" --out "$out-check.json"
```

`acceptance.py` 独立读取样本时序、权重、混淆矩阵和三维腕点。`--legacy` 和 `--first` 为可选的本机参考目录。`--input` 的独立复算针对 B1710-03 双腕布局。使用 Node 与 Playwright 复核时令 `NODE_PATH` 指向已安装 playwright 的 node_modules，`CHROME_PATH` 指向 Chrome，运行 `node Tests/R3A/view.cjs $out "$out-render"`。该测试要求 S03、SDK 关联与 B1710-03 同时存在，检查四个窗口宽度、模式切换、事件定位、右腕返回和零外部请求。

## 换一台电脑

1. 在获准的环境复制本地分支，包括其基线的 `Tools/EEGHand`。共享根放到 Git 外。创建新环境，不要复制第一台的 venv。设置上面的环境变量与本机路径。
2. 用原始来源或内网批准的只读副本准备 S01、S02、S03 三个 MI 目录，每个目录保留 `provenance.json` 和原 GDF。可用下列单受试者命令，分别把 3 换为 1、2。只在允许联网时下载。
3. 通过获准的文件交换路径保留 B 快照原名和完整清单。若需要对应旧 SDK 回执，使用同版本的 `causal.csv`。不传个人标定、眼动原始数据或设备资料。运行 demo 与验收脚本，跨机器主要对照同一文件指纹、试次、类别、拒判及绝对分差 ≤ 1e-9。运行时钟、会话 ID、线程和浏览器截图允许不同。跨平台浮点若产生权重指纹差异，暂停 SDK 关联并复核依赖和 BLAS，不能放宽文件关联校验。
4. 没有硬件或 B 输出仍可执行标准库演示、文件解码、LSL、门控与轨迹反例。第二台电脑和 PC 到 PICO 由宿主侧安排独立验收，本模块不向旧 PRED 接收端注入新源。

```powershell
py -3.12 -m venv "$a\env"
& $p -m pip install -r Tools/R3A/requirements.txt
& $p -B Tools/EEGHand/fetch_ofner.py --subject 3 --session MI --out "$a\data"
& $p -B Tools/EEGHand/ofner_verify.py --metadata "$h\EEG-Data\zenodo.json" --input "$a\data\S03_MI.chunked.zip" --out "$a\data\Ofner2017" --subject 3 --session MI
```

原始资料为 P. Ofner、A. Schwarz、J. Pereira、G. R. Müller-Putz（2017）的 [公开数据](https://zenodo.org/records/834976)，CC BY 4.0。本工程使用其运动想象部分，计算滤波特征、分类、时间统计，未把原始数据放入代码库。环境隔离采用 [liblsl 配置](https://labstreaminglayer.readthedocs.io/projects/liblsl/guide/configuration.html) 的 LSLAPICFG，每次命令独立进程。

## 证据文件

| 文件 | 复核方法 |
|---|---|
| `eeg/audit.json`、`freeze.json` | 受试者、轮次、训练隔离、通道、单位、事件计数、窗长、模型和记录指纹。R07 与 R08 交叉阈值见 scores |
| `eeg/trials.ndjson`、`comparison.csv`、`scores.json` | 逐决策、三策略总表、混淆矩阵及分轮次指标。参考标签只用于离线评分 |
| `lsl/*-timing.ndjson`、`*-pred.ndjson`、`summary.json` | 采样、接收、计算、输出、质量和队列，历史回放保持 replay |
| `transport.ndjson`、`intent.ndjson`、`preview.ndjson` | 两种分块核对 72 条，单独保留 36 条去重的 S02 动作候选与 E 单模态预览 |
| `examples.ndjson`、`rules.csv`、`decisions.ndjson` | 可重算的合成输入、规则验收及带输入引用的试次预览 |
| `events.csv`、`cases.csv`、`availability.csv`、`metrics.csv`、`strata.csv` | 事件、试次元数据、指标可用性、逐试次值、按会话任务手侧来源辅助与计算方法分层的中位数和分母 |
| `trial-summary.ndjson`、`quality.json`、`index.html` | 本地回看。只在模拟输入画腕轨迹，不嵌入原始脑电、眼动坐标或个人视频 |

详见 [算法和验收报告](RESULTS.md) 与 [r3/1 交接和现场检查](INTERFACE.md)。
