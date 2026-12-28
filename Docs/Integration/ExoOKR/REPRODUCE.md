# 离线验收与回退

工程根目录为 Dual。原始输出均在同级 DualEvidence-1228-1426。下列命令使用新目录。源码必须有 Git 历史，运行前确认 Packages/manifest.json、packages-lock.json 与目标提交一致，Unity 为 2022.3.62f3c1。测试脚本使用 Python 3.12、NumPy、SciPy、Playwright 和本机 Chromium。R6 的额外包见 Tools/R6/requirements.txt。原 R5 对照使用 .NET 8.0.34 运行时。分支、数据或依赖不符应先报告差异。

## 一条双轨命令

```powershell
python -B -m Tools.DualTrack --out ../DualDemo-New --all --pack
```

打开新目录 index.html。results.json 记录版本、输入、全部试次和分层结果。results.csv 对应 11 对主试次，matrix.csv 为 315 组基准，challenges/opposed.csv 为另设握距的 315 组，二者分别计数。每对的 input.json 是冻结输入，R.json、T.json 和同名 CSV 是独立积分记录。页面播放只显示已有结果。重新运行时指定 --input 会重新积分。Unity 资源 DualExamples.json 只含合成样本的稀疏时间点及首差和异常帧，来源为 9f763f20，禁止将外部数据打包。

```powershell
python -B -m unittest discover -s Tools/DualTrack -t . -v
python -B -m Tools.DualTrack --mode R --input ../DualDemo-New/bounded/input.json --out ../Rehab-New
python -B -m Tools.DualTrack --mode T --input ../DualDemo-New/bounded/input.json --out ../Tele-New
python -B -m Tools.DualTrack --input ../DualDemo-New/reference/input.json --out ../Compare-New
python -B Tools/DualTrack/ui_check.py ../DualDemo-New/index.html
python -B -m Tools.DualTrack.review ../DualDemo-New
python -B Tools/DualTrack/review_check.py ../DualDemo-New/assembly.html
python -B -m Tools.DualTrack.audit ../DualDemo-New ../Audit-New
python -B -m Tools.DualTrack.selection ../Selection-New
```

单路 R 的缺省为限速按需、强度 1。配对复算默认强度 0.55。重算时保持模型、策略、强度、采样和种子才可与某一已有结果比对。手动文件用 freeze 保存，单位与通道版本由 common.py 校验。带 --motor 时同时提供匹配的 --input，解码器文件为右手 neuralife.motor/1 外部 JSONL。末包必须 STOP，明确授权且时钟相同才能配对。无独立力矩时不推断真实主动功。输入不完整、缺外部许可或跨时钟不做生理判断。合成数据和自有假设不能作为实测标定。

## 原生验证

先在全新克隆运行 preflight，再由 Unity 在隔离副本解析原锁定依赖。外部输出目录须不存在。首次联网取包受阻时只采用同锁定版本且已解析的包缓存。不同 Unity 副本不能共用可写 Library。若退出码异常先检查原始 XML、报告和环境。原生测试会生成材质、骨架、场景或证据，保留差异，避免将生成物一起提交。

```powershell
git status --short --branch
git rev-parse HEAD
$root = (Get-Location).Path
$out = Join-Path (Split-Path $root) ("Evidence-" + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $out -ErrorAction Stop
python -B Tools/R6/check.py --unified --preflight
$unity = 'D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Unity.exe'
$env:NL_ARM_EVIDENCE = "$out/arm"
$env:NEURALIFE_RAIL_DIR = "$out/rail"
$env:NL_R3_SURVEY = "$out/survey"
$env:NL_R3_TRACE = "$out/trace"
$env:G2_SHA = git rev-parse HEAD
New-Item -ItemType Directory $env:NL_R3_TRACE
& $unity -batchmode -projectPath $root -executeMethod UnifiedBuild.CheckScenes -buildTarget Win64 -logFile "$out/scenes.log" -quit | Out-Null
& $unity -batchmode -projectPath $root -runTests -testPlatform EditMode -testFilter DualTests -testResults "$out/dual.xml" -logFile "$out/dual.log" | Out-Null
& $unity -batchmode -projectPath $root -runTests -testPlatform PlayMode -testFilter 'DualDeskTests;ArmSceneTests;NativeTransferTests;WrapLandingMap' -testResults "$out/target.xml" -logFile "$out/target.log" | Out-Null
& $unity -batchmode -projectPath $root -runTests -testPlatform EditMode -testResults "$out/edit.xml" -logFile "$out/edit.log" | Out-Null
$env:NEURALIFE_RAIL_DIR = "$out/rail-full"
& $unity -batchmode -projectPath $root -runTests -testPlatform PlayMode -testResults "$out/play.xml" -logFile "$out/play.log" | Out-Null
$env:NEURALIFE_UNIFIED_EXE = "$out/Windows/Neuralife.exe"
New-Item -ItemType Directory "$out/Windows"
& $unity -batchmode -projectPath $root -executeMethod UnifiedBuild.Windows -buildTarget Win64 -logFile "$out/build.log" -quit | Out-Null
& $env:NEURALIFE_UNIFIED_EXE -screen-fullscreen 0 -screen-width 1280 -screen-height 800 -neuralifeSmoke "$out/screens" -logFile "$out/smoke.log" | Out-Null
```

每个测试批次应使用新的 NL_R3_SURVEY、NL_R3_TRACE 和 NEURALIFE_RAIL_DIR，以上示例的定向批次不含 MeshContinuitySurvey。全量批次运行前另设新的 rail 目录，避免覆盖定向原始量。相机截图、脚本调用、屏幕实际呈现和本人接受程度分别记录。当前只验脚本和相机输出。

## 公共回归

```powershell
Push-Location Tools/R6
python -B -m unittest test_A test_B test_F test_X test_coupled -v
Pop-Location
python -B Tools/R6/check.py --unified --all --report "$out/R6"
dotnet build Tools/R5Rehab12
dotnet run --no-build --project Tools/R5Rehab12 -- test all
dotnet run --no-build --project Tools/R5Rehab12 -- M02 demo
dotnet run --no-build --project Tools/R5Rehab12 -- M08 fault
dotnet run --no-build --project Tools/R5Rehab12 -- M11 demo
python -B Tools/R5Rehab12/cloud_check.py --report "$out/R5-Replay.html"
python -B Tools/BCIMotorLab/run_csharp.py
python -B Tools/R4Interaction/check.py
python -B -m pytest Tools/BCIMotorLab Tests/R3A Tests/R3C
python -B -m pytest Tools/EEGHand Tools/EyeTracking
Push-Location Tools/R6/ResearchHub
python -B hub.py
python -B hub.py --check
node test_view.js
python -B ui_check.py
Pop-Location
git diff --check
git status --short
```

PyBullet 单独在 Python 3.11、NumPy 1.26.4、PyBullet 3.2.7 环境执行 python -B -m Tools.DualTrack.corners ../Corner-New。使用 DIRECT 模式。不要混入主环境的二进制包。DEX 核对由 Tools.DualTrack.reach.check 接受 Matched 的输出目录 Path 和新的 CSV 路径 Path。读取 arm-pair0 至 4 的 jsonl。角度单位、法兰、关节轴和基座均取原 ArmModel。

## 恢复

在干净目录用 git clone --local --no-hardlinks Dual Dual-Rebuild，从本地保留的提交恢复。回到原基线时在新副本执行 git switch --detach dd37fb1dfa4c0840642c12521e3835feb44036b8。保持现有开发树和原 Win5 不动。原始测试数据、可执行文件及可选详细网格不在源码内。回退核验见 [当前交接](CURRENT.md)。
