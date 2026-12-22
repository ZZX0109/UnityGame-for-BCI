# 第二台电脑独立复现

Windows PowerShell，已安装 Git 和 Python 3.12.10。开发机使用 64 位解释器。先用标准库运行最小试次，随后选择是否准备公开历史数据。GitHub 仓库如为私有，需要已有只读访问。所有输出在仓库外，使用新的空目录。不要把设备配置和数据放进克隆目录。

## 1 · 取得代码与运行合成验证

下列命令在新的 PowerShell 窗口运行。Git 按已发布分支检出，另用 `git rev-parse HEAD` 对照交付 SHA。若之后分支有更新，可用 `git switch --detach <交付SHA>` 复验原版。

```powershell
$ErrorActionPreference = 'Stop'
$env:GIT_LFS_SKIP_SMUDGE = '1'
$env:PYTHONDONTWRITEBYTECODE = '1'
$env:PYTHONUTF8 = '1'
$env:MKL_NUM_THREADS = '1'
$env:OPENBLAS_NUM_THREADS = '1'
$stamp = Get-Date -Format yyyyMMdd-HHmmss
$repo = Join-Path $HOME "Neuralife-R3A-$stamp"
$branch = 'r3/a-analysis-20261221-1709'
git clone --branch $branch --single-branch --filter=blob:none --sparse https://github.com/ZZX0109/UnityGame-for-BCI.git "$repo"
if ($LASTEXITCODE) { throw 'clone failed' }
Set-Location -LiteralPath $repo
git sparse-checkout set Tools/EEGHand Tools/R3A Tests/R3A docs/R3A
git rev-parse HEAD
$root = $env:NEURALIFE_R3_ROOT
if (-not $root) { $root = Join-Path $env:LOCALAPPDATA 'Neuralife\R3_20261221' }
$run = Join-Path $root "A\results\pc2-$stamp"
New-Item -ItemType Directory -Path $run | Out-Null
$env:MPLCONFIGDIR = "$run\mpl"
py -3.12 -m venv "$run\env"
$p = "$run\env\Scripts\python.exe"
function Invoke-R3Analysis {
    & $p -B @args
    if ($LASTEXITCODE) { throw "R3A exited $LASTEXITCODE" }
}
Invoke-R3Analysis -m Tools.R3A --help
Invoke-R3Analysis -m Tools.R3A validate
Invoke-R3Analysis -m Tools.R3A report --out "$run\offline"
Invoke-R3Analysis -m Tools.R3A replay --input Tests/R3A/fixtures/04_eg_switch.ndjson --out "$run\switch"
Invoke-R3Analysis -m Tools.R3A metrics --input Tests/R3A/fixtures/02_motion_gap.ndjson --out "$run\gap"
Invoke-R3Analysis Tests/R3A/stage_metrics.py --out "$run\contrast"
```

预期 `offline/index.html` 中有 10 条夹具记录，`rules.csv` 有 22 条检查，`contrast/conditions.csv` 有 32 行。C01 为 70 mm、5/7，删点后效率为空。换杯只产生等待和撤销，不能触发抓取。无需 Unity 和外设。

## 2 · 准备科学计算和本机 LSL

```powershell
Invoke-R3Analysis -m pip install -r Tools/R3A/requirements.txt
Invoke-R3Analysis -m unittest discover -s Tests/R3A -v
Invoke-R3Analysis Tests/R3A/site_sim.py --root $root --out "$run\sim"
Invoke-R3Analysis -m Tools.R3A lsl --root $root --out "$run\pulse"
```

预期完整环境 31 项通过。缺少可选依赖时部分测试会跳过，不能算完整通过。两次命令分别获取和释放 lsl.lock，遇到别人的锁时等对方释放。这里只产生本机合成流，不能连接外部设备。模拟入口要求 liblsl 能在本机发现固定标识的流。

## 3 · 公开历史 EEG

已备好三个经校验的目录时，直接令 `$verified` 指向其父目录，保留 provenance.json。首次在允许下载的电脑上执行以下命令。每个受试者的原压缩包和十个原始 GDF 均留在本机。若网络不可用，可从批准的内网介质取得相同的 ZIP 与 Zenodo 元数据后使用相同校验命令。核验器拒绝覆盖已有目录。

```powershell
$raw = "$run\archives"
$verified = "$run\verified"
New-Item -ItemType Directory -Path $raw | Out-Null
Invoke-WebRequest -UseBasicParsing -Uri 'https://zenodo.org/api/records/834976' -OutFile "$raw\record.json"
foreach ($id in 1,2,3) {
    $file = 'S{0:D2}_MI.chunked.zip' -f $id
    Invoke-R3Analysis Tools/EEGHand/fetch_ofner.py --subject $id --session MI --out $raw
    Invoke-R3Analysis Tools/EEGHand/ofner_verify.py --metadata "$raw\record.json" --input "$raw\$file" --out $verified --subject $id --session MI
}
```

## 4 · 完整历史实验和单机验收

```powershell
$s1 = "$verified\S01_MI"
$s2 = "$verified\S02_MI"
$s3 = "$verified\S03_MI"
Invoke-R3Analysis -u -m Tools.R3A demo --root $root --s1 $s1 --s2 $s2 --s3 $s3 --out "$run\demo"
Invoke-R3Analysis Tests/R3A/acceptance.py "$run\demo" --out "$run\acceptance.json"
Invoke-R3Analysis Tests/R3A/stage_metrics.py --s2 $s2 --out "$run\bench"
Get-Content "$run\demo\run.json" -Raw
Get-Content "$run\bench\timing.json" -Raw
```

无 B 日志时，报告有 10 个合成记录与 36 个历史试次。1× 运行约 6 至 7 分钟。预期 22 个文件、4 组对比、2 个模型、6 个本机 LSL 检查。R09、R10 分别拒判 0 和 4。72 个传输对照的最大分差低于 1e-9。浏览器打开 `$run\demo\index.html`。`eeg/comparison.csv`、`eeg/scores.json` 和 `bench/timing.json` 为表格与耗时依据。单窗计时因电脑而异。

## 5 · 可选的宿主联合核对

外部协作包没有随 Git 发布。只有取得批准的原 B1710-03 和原 S21 导出回执后才运行此段，去掉 `--actions` 可单独看 B。输入保持只读，不复制 Unity 项目或个人标定。

```powershell
$inputB = Join-Path $root 'B\outbox\B1710-03'
$receipt = Join-Path $root 'A\results\legacy-traces\causal.csv'
Invoke-R3Analysis -m Tools.R3A validate --input $inputB
Invoke-R3Analysis -m Tools.R3A report --eeg "$run\demo\eeg" --lsl "$run\demo\lsl" --input $inputB --actions $receipt --out "$run\joint"
Invoke-R3Analysis -m Tools.R3A metrics --input $inputB --out "$run\host"
```

预期 joint 增至 49 条，host/metrics.csv 含 117 条，host/decisions.ndjson 为空。A 收到新批次的回传与复算见 [INTERFACE.md](INTERFACE.md)。如需跑浏览器回归，在已安装 Node、Playwright 和 Chrome 的环境中设置 NODE_PATH 与 CHROME_PATH，执行 `node Tests/R3A/view.cjs "$run\joint" "$run\screens"`。该回归需要完整的三组历史、B03 及 SDK 证据。

第二台物理电脑未实测。上述步骤针对已验证的单机流程拆分，先用公开数据单独运行。跨机若权重散列因数值库而变化，不放宽 SDK 配对门槛。不得将本机采样时钟当作另一台电脑或头显的时间轴。
