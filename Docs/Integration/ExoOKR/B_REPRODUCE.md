# B 交付边界、安装复核与回退

[运行与失败](B_ACCEPTANCE.md) · [单页操作卡](B_MANUAL.md) · [装配](B_MECHANICAL.md) · [既有脚本](REPRODUCE.md)

## 版本与责任

13:24 只读复核发现 A 本机候选 fc5b9d97d0920cb7b1c1149a89148e6e8a6e4f07 已经由 6e414d1d 接入 B 运行时、43b2da89 接入离线对照。86 个文件与 B 的 Git 对象逐一相同，范围内无额外工作区差异。再次正向校验因已有改动而拒绝，git apply --reverse --check 通过。**当前 A 候选不需要再应用补丁。** 早期 9ab250a3 的差异仅供复原和评审。此核对没有修改 A，也不说明 A 的当前全量结果。跨场景的权威接触、实际独立观测与计分仍需 A 验证。

- 使用本地 Dual，分支 feature/exo-okr-offline。已推送基线 4f5927221f60ccb74f819f40d49795c87cc8b084。专项开发前本地后继 2bba391b。首版运行时 4e26fee69ff20cb9425e59a010278cb4c88e0a8e，复核版 a1d56b280b87c6ba6e43e793bc3273179d9396ed，Unity 2022.3.62f3c1。后续离线分析至 602474282232a933318db91fda26ee9162bdbd85。使用 git rev-parse HEAD 核对交接文档提交。
- 根证据目录 E 为同级 DualEvidence-1229-0834。首包在 E/Windows-4e26fee6。复核版证据在 E/Release-a1d56b28，包在其 Windows-a1d56b28 子目录。BWindows/trees.txt 中 Assets、Packages、ProjectSettings 的树对象应与本地 git rev-parse HEAD:Assets HEAD:Packages HEAD:ProjectSettings 完全相同。Windows 不是 A 统一版，未签发安装或设备权限。
- A 比较基点 08c3dcdd 和统一版 dd37fb1d。先用 git diff --name-status 08c3dcdd HEAD -- Assets/VirtualHand 核对。ArmDrive.cs、DexArm.cs、手动抓取及掌内驱动、ProjectDashboard.cs、UnifiedDesk.cs 和 UnifiedBuild.cs 存在分支差异。不要整树替换。4f592722 至 2bba391b 含早期接触、轨迹、键盘与导出改动，须由 A 单独对照。七轴实际握持与共享冲突规则仍归 A。另查本机 Opt 的 9ab250a3，已选择性接入早期 B。3f216ef6 的界面保护已在 a1d56b28 同步。向该本机候选交付时只核对新的差异。12:32 再查本机 b3bd202577d3d392c6ee500028f0682cfe1265d7，本次 86 个交付源文件范围与 9ab250a3 相同。E/Delivery/B-against-9ab250a3.patch 仅 25 个文件，在这两个提交对应的工作树上 git apply --check --whitespace=error 均通过，未实际应用。包含节奏试验的最终补丁为 E/Delivery/B-60247428-against-9ab250a3.patch，替代前份，共 26 个文件。以本机 Opt 的 635a647686b9d5013e25802835bc747b2d19360a 对照，范围内 72 个已存在源文件仍与 9ab250a3 相同。已再次 git apply --check，仅在外部空目录提取 72 个基准文件并试应用，按 Git 内部 LF 核对 86 个文件全部相同。Windows 默认检出时部分文件可能是 CRLF。见 patch-proof.txt。无需在 A 工程叠加前后两份补丁。
- 本次 Unity 增量为 790bd024、4e26fee6 和 a1d56b28，基础面板原已存在。入口为 Neuralife.Integration.DualPanel，构造参数为从 0 开始的页面号、版本字符串。由既有 UnifiedDesk.OpenDual 调用，EX05 走页号 4 的独立场景分支。其余页面每帧 Advance、Draw，失焦 Stop，F5 建新试次。EX06 只读。BPractice 接本地输入与复盘，BHandRig 提供装配和正解，BView 负责显示，BCup 负责独立代理积分。保留旧 DualTests、DualDeskTests，另加 BPracticeTests。共享脚本和资源的原 .meta 必须匹配。不要给重复 GUID 新建第二份资产。
- 依赖原 R6 的 Neuralife.Rehab、Neuralife.VirtualHand.Runtime、Neuralife.UpperLimb.Core、Neuralife.VirtualHand.PhysicalGrasp 和 Neuralife.InspireG2。保留 R6 的 asmdef 与项目包锁，使用已授权安装中的 G2Model、ArmModel 和旧 Resources/DualExamples.json。旧压缩资源固定 11 对。新离线 12 对另存，勿复制回 Resources。A 在自己基线上审查差异后集成。
- b_events.Index(session, epochs, standalone=False, bindings=...) 只消费本地数据。每条绑定是物体、D 抓次、A 抓次三元组，跨会话重新建立。仅接受明确授权的同会话时钟和标识映射。B-index/1 单位 ms，simulation_ms，顺序验证后才评估。B 的 requested 为建议，applied 为空，A 负责记录实用量。b_seated 是固定工件的驻车夹具，b_intent 走现有 motor_gate。当前 D 夹具只支持 cup/desk/17/1，A、C、D 联机消息、原生手指接触和真实独立观测待适配。

### 驻车与早餐对接

C 的 317aa999 在 E50Station.cs 暴露 StationState，D 的 9f674c38 在 BreakfastStation.cs 输出 StationResult。读取的是获准的同步快照值。不要把源事件的 physics/us 与 UnityRealtime/s 视为同一时钟。B 的 b_station.Station 使用独立仿真读数时间。启动时提供会话、C 票据代次、各适配器代次、布局、种子、尝试号、杯标识、D 字符串抓次和 A 抓次。只处理指定的右侧杯，不假设三端编号一致。需要 E50、table、已停、已锁驾驶、新鲜和有效座椅到桌面刚体变换。驾驶、仅到站、姿态变化、错手、旧票、挂起和未完成均不计分。D 的 completed 还必须对应 A 同一抓次主动释放且有支撑。该夹具不写入任务权限，也不恢复驾驶。Python 值测试与真实进程联动分开。

## 复算

PowerShell 7 从工程根运行，输出只写每次新建的外部目录。使用已有 Python 3.12.10 环境，NumPy 2.3.5、SciPy 1.17.0、MuJoCo 3.17.0、Playwright 1.66.1，R6 依赖见 Tools/R6/requirements.txt。离线网页检查用 CHROMIUM_PATH 指向本机 Chrome。原 PyBullet 独立使用 3.11.9。依赖缺失先隔离未运行组，不更改包锁。

~~~powershell
$e = (Resolve-Path ../DualEvidence-1229-0834).Path
$prior = (Resolve-Path ../DualEvidence-1228-1426).Path
$n = Join-Path (Split-Path (Get-Location).Path) ("B-Repeat-"+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $n -ErrorAction Stop
python -B -m unittest discover -s Tools/DualTrack -t . -v
python -B Tools/R6/check.py --unified --preflight
python -B -m Tools.DualTrack --out "$n/Run" --all --pack
python -B -m Tools.DualTrack.audit "$n/Run" "$n/Audit"
python -B -m Tools.DualTrack.review "$n/Run"
python -B -m Tools.DualTrack.selection "$n/Selection"
python -B -m Tools.DualTrack.b_station "$n/Station"
python -B -m Tools.DualTrack.b_assist --transport "$n/Timing"
python -B -m Tools.DualTrack.b_study "$n/Run" "$n/Repeat" --arm "$e/Release-a1d56b28/BPlay2/arm" --package "$e/Release-a1d56b28/Windows-a1d56b28" --recordings "$prior/external-cc"
foreach ($task in 'economy','observed','palm','grid','mount') {
    python -B -m Tools.DualTrack.b_extension $task "$n/$task"
}
python -B -m Tools.DualTrack.b_report "$n/Repeat" "$n/B-Review.html" "$n"
python -B -m Tools.DualTrack.b_review_check "$n/B-Review.html"
python -B -m Tools.DualTrack.b_verify "$e" "$n/OriginalAudit"
~~~

b_study 也可直接以 E/Resume 作第一参数。只允许使用获准的本地记录与可信构建。省略 --recordings、--arm 或 --package 会将相应外部输入标成 missing_input，缺包时跳过跨引擎网页。检查每个 .log、batches.csv 及进程退出码。b_verify 针对本次归档原目录命名。相同输入的首差、原失败窗口与补充样本不可互换。Review 是冻结的 11 对，Resume 是带离合续行的 12 对。BRebuilt 由 312b0477 一次性复跑，五组附加分析在 Recheck-15cd7159。不得分发个人数据。

## Unity 独立验证

使用专用验证副本和独立 Library，每次先记录 HEAD、三棵树、git status --short 和 git diff --binary。保留失败和测试生成物，下一批从干净的相同源开始。每批独立 command.txt、unity.log、results.xml。所有定向和全量分开计数。退出码 2 若有完整 XML，逐项读取结果。缺 XML 不打分。参考 E/BEdit2、BPlay1、BFullEdit、BFullPlay、BWindows、BSmoke2。

~~~powershell
$unity='D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Unity.exe'
$root=(Get-Location).Path
$env:G2_SHA=git rev-parse HEAD
function Invoke-NeuralifeBCheck([string]$batch,[string]$platform,[string]$filter) {
    $p=Join-Path $n $batch
    New-Item -ItemType Directory $p -ErrorAction Stop
    if(git status --porcelain){throw 'Use a clean independent validation copy'}
    $env:NL_RUN="$p/sync"
    $env:NL_R3_TRACE="$p/trace"
    $env:NL_R3_SURVEY="$p/survey"
    $env:NEURALIFE_RAIL_DIR="$p/rails"
    $env:NL_ARM_EVIDENCE="$p/arm"
    New-Item -ItemType Directory $env:NL_RUN,$env:NL_R3_TRACE
    git rev-parse HEAD HEAD:Assets HEAD:Packages HEAD:ProjectSettings | Set-Content "$p/trees.txt"
    git diff --binary --output="$p/source.patch"
    [IO.File]::WriteAllLines("$p/status.txt",[string[]]@(git status --short))
    $options=@()
    if($filter){$options=@('-testFilter',$filter)}
    & $unity -batchmode -projectPath $root -runTests -testPlatform $platform -testResults "$p/results.xml" -logFile "$p/unity.log" @options | Out-Null
    $LASTEXITCODE | Set-Content "$p/exit.txt"
}
Invoke-NeuralifeBCheck BEdit2 EditMode 'DualTests;BPracticeTests;HoiGeometryTests;WrapReturnTests'
Invoke-NeuralifeBCheck BPlay2 PlayMode 'DualDeskTests;ArmSceneTests;NativeTransferTests;WrapLandingMap;AssessmentPourManual;DeskExchangeCylinderFromLeft;TwoHandsPlayConcurrentPianoChordFromSpatialContacts;TwoHandsTypeDifferentLettersWithConcurrentSpatialContacts;A1_Lid;DeskExchangeBoxFromRight'
Invoke-NeuralifeBCheck BFullEdit EditMode ''
Invoke-NeuralifeBCheck BFullPlay PlayMode ''
$env:NEURALIFE_UNIFIED_EXE="$n/Windows/Neuralife.exe"
New-Item -ItemType Directory "$n/Windows" -ErrorAction Stop
& $unity -batchmode -projectPath $root -executeMethod UnifiedBuild.Windows -quit -buildTarget Win64 -logFile "$n/build.log" | Out-Null
& $env:NEURALIFE_UNIFIED_EXE -screen-fullscreen 0 -screen-width 1280 -screen-height 800 -neuralifeSmoke "$n/screens" -logFile "$n/smoke.log" | Out-Null
~~~

截图目录由冒烟程序新建。仅在旧包之外生成新包。PlayMode 的首批定向 BPlay1 源为 790bd024，后续 4e26fee6 增加配置定位和手套假设。部分早期批次空状态未落单独 status.txt，保留开跑前的干净条件、空补丁和源码树摘要。不能据此补造当时状态文件。B8 全量按 XML 对照，严格批次审计需把缺项单列。复核版各批单独落空状态文件。

~~~powershell
$batch = "$e/Release-a1d56b28"
python -B -m Tools.DualTrack.b_compare D:/NeuralifeQA/UnifiedEvidence-1228/play1.xml "$prior" "$batch" "$n/Ledger" "$batch/BPlay2"
~~~

### 复核版定向补测

均从相同 a1d56b28 的独立验证副本执行。各批的 command.txt 记录了实际参数，输出目录每次新建。开跑前检查没有其他编辑器占用这个副本。每批退出后保留测试生成物、状态与补丁，在后续干净副本上继续。下表只列不同的设置。结果以 results.xml 为准。输入限定本机已有授权副本。

|批次|筛选和额外设置|
|---|---|
|BR2|EditMode MatchedVirtualBench，NEURALIFE_R2_INPUTS 为旧外部 r2-inputs1，NEURALIFE_R2_SCREEN 为新建的输出目录。|
|BSurvey / BExchange|PlayMode 分别筛选 SurveyReachablePads 和 DeskExchangeCylinderFromLeft、DeskExchangeBoxFromRight。多个过滤词用半角分号连接。|
|BWrap|本机旧 mesh-wrap 的 G2Geometry.bytes 及配套 .meta，先核验 V/BWrap/input-sha.json，在专用副本的 Assets/VirtualHand/Experiments/InspireG2/Resources 下临时导入。筛选 WrapEvidence。临时副本已在结束后核验并移出，未入包。|
|BSignals|核验旧 sdk-check/Replays 下 R09、R10 各两文件和清单摘要。在专用副本根目录临时提供 Replays。NEURALIFE_R2_INPUTS 同 BR2，NL_REQUIRE_EEG 为 1。用 -eegRuns 指向获准的 EEG-Evidence/S02，-eegEvidence 为该批新目录下的 historical。筛选 R2ClipInterop、PackageFailureIsAtomicAndRetryable、SdkElena、HeldOutRunsUsePredictionFilesAlone。输入校验记录 V/BSignals/input-sha.json，运行后临时副本已移出。|
|BCyl0 至 BCyl3|每批单独新建 NL06_EVIDENCE，分别设 NL06_MATRIX 为 nine、compare、probe、30。依次筛选 CylinderOriginalNineInputs、CylinderFixedFingerInput、CylinderPracticeProbe、CylinderMatrix。检查 matrix/matrix.csv 中 success、interrupted 和每次的结果。|

带临时输入的两批先在未导入前核对源码干净。导入后另核对授权清单，保留状态。BSignals 的 status.txt 有未跟踪的 Replays 目录，BWrap 网格被忽略，均未加入版本控制。其余批次禁用这些输入。不要在主工程拼装个人数据。首次完整对照和后续补测可分别复算，输出须选空闲的新路径。

~~~powershell
$batch = "$e/Release-a1d56b28"
$extra = 'BPlay2','BR2','BSurvey','BExchange','BWrap','BSignals','BCyl0','BCyl1','BCyl2','BCyl3' | ForEach-Object {Join-Path $batch $_}
python -B -m Tools.DualTrack.b_compare D:/NeuralifeQA/UnifiedEvidence-1228/play1.xml "$prior" "$batch" "$n/LedgerWithRepeats" @extra
python -B "$e/Delivery/inspect_B.py" "$batch" Docs/Integration/ExoOKR/REGRESSION.csv "$n/Diagnosis"
~~~

inspect_B.py 针对本次归档的 HOI 目录名和原始步号，只读解析本机轨迹，不包含轨迹本身。若须补测余下的 EditMode，在配对 PICO 双侧实录和长轨迹获准后，先核对可见性、时间和有效位，再设 NEURALIFE_CONTACT_REPLAY、NEURALIFE_LONG_CONTACT_REPLAY，单独运行 DailyTaskTests 和 HandContactReplayTests。

## 回退

关闭独立副本，旧桌面程序仍在同级 DualEvidence-1228-1426/Windows-9b0f8f51。源码回看可用 git show 或从本地仓库新建隔离副本检出 4f592722。只回退本轮 Unity 时在隔离副本对照 2bba391b 的 Assets，现有用户工程和个人记录不动。不要用旧版读取新版个人文件来覆盖试次。若只移除后续观察策略，按 15cd7159、d3524929、acb62a2f 的文件差异逆序审查，保留主线和历史证据。仅回退新增的节奏对照时在独立本地副本检查 60247428 的两处 Python 差异。回到已推送的基线可在 Dual 所在目录的上一级运行以下命令，自动使用新的目录名。

~~~powershell
$check = Join-Path (Get-Location) ("B-Base-"+[guid]::NewGuid().ToString("N"))
git clone --local --no-hardlinks --no-checkout Dual $check
if ($LASTEXITCODE -eq 0) { git -C $check switch --detach 4f5927221f60ccb74f819f40d49795c87cc8b084 }
~~~
