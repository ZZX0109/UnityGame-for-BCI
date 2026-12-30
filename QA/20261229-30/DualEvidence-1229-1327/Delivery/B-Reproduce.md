# B 增量核对与回退

## 先确认范围

- 仓库 ZZX0109/UnityGame-for-BCI，分支 feature/exo-okr-offline。新推送 edfc11696b4022185220b89b3fcb1033dd812a86 → deadee288a16e9e9239496283f6b6d20144ae70f。构建与原始测试取 0e32622ae279fec3f7d349266098918447cbbc93。最后一提交仅更新 CURRENT.md 与 HOURLY_PROGRESS.md。当前完整入口沿用 Docs/Integration/ExoOKR/B_REPRODUCE.md。
- 补丁针对 edfc1169。B-inputs.zip 内有 21 个变动源码、相应 .meta、Unity 版本、依赖锁、历史、清单和 B-change.patch。沿用的基础 UI、输入和事件适配见上一份 Neuralife-B-Handoff.zip 及 Git 中的 BPractice、BHandRig、DualPanel 与 Tools/DualTrack/b_events.py、b_station.py。只读 P，不修改 A 的持有权或 D 的计分。A 的分支有独立演进，合并需逐文件比对并经 A 验证。
- 以 review-A-latest.csv 的时间点为准。对照 A 5e68521ac3fb7b958b3538f706191bc7d68f5cdf 时，3 项相同、8 项仍在基线、3 项仅 B 有、7 项需人工比对。A 工作树 BenchView.cs 另有未提交修改。不要覆盖。对照包中不包含厂商网格、用户记录、设备命令、构建或外部依赖二进制文件。

## 冻结复算

以下在独立的干净 B 验证工程根运行，不复用正在写入的 Library。PowerShell 7、Unity 2022.3.62f3c1，离线 Python 依赖和此前的 19 批复算步骤见 B_REPRODUCE.md。把目录 N 设为一次新的外部目录。实际每次启动的参数保存在原批次 command.txt。每批分别留存工作区快照、输出、摘要及证据，检查本次生成的文件后再开下一批。

~~~powershell
git status --short --branch
git rev-parse HEAD HEAD:Assets HEAD:Packages HEAD:ProjectSettings
git diff --exit-code 0e32622a deadee28 -- Assets Tools Packages ProjectSettings
$n = Join-Path (Split-Path (Get-Location).Path) ("B-Repeat-"+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory $n -ErrorAction Stop
$u = 'D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Unity.exe'
python -B -m unittest discover -s Tools/DualTrack -t . -v
python -B Tools/R6/check.py --unified --preflight
python -B -m Tools.DualTrack.b_assist --transport "$n/Timing"
~~~

1. 每批创建新目录。设置 G2_SHA 为 git rev-parse HEAD，NL_RUN、NEURALIFE_RAIL_DIR、NL_ARM_EVIDENCE、NL_R3_SURVEY、NL_R3_TRACE 指向该批的 sync、rails、arm、survey、trace。先建 sync、trace。PlayMode 为需要的批次创建 adl 并设置 NL21_ADL。原始结果仅留本机。
2. 使用以下参数模板，分别替换批次名和测试模式。全量去掉 -testFilter。指定组另跑，查看完整名称和参数，不合并到全量计数。BFullPlay、BPlay2 的 NEURALIFE_G2_GEOMETRY 必须指向获准外部文件，SHA256 为 255834CC908F62432D662F304BB6B7733BB024DF2669EE4E5C5A97D5C9463403。文件不可用则单列环境阻塞，构建前清空该变量并确认没有网格进入工程。

~~~text
-batchmode -projectPath "<独立工程>" -logFile "<批次>/unity.log" -runTests -testPlatform PlayMode -testResults "<批次>/results.xml"
BEdit2    -testFilter "DualTests;BPracticeTests;HoiGeometryTests;WrapReturnTests;TransportBoundaries;CarryTests"
BPlay2    -testFilter "DualDeskTests;ArmSceneTests;NativeTransferTests;WrapLandingMap;IndependentLoadPosePauseLandingAndReturn;FixedAndFreeWristSameLanding;WrapEvidence;AssessmentPourManual;DeskExchangeCylinderFromLeft;DeskExchangeCylinderFromRight;DeskExchangeBoxFromRight;TwoHandsPlayConcurrentPianoChordFromSpatialContacts;TwoHandsTypeDifferentLettersWithConcurrentSpatialContacts;A1_Lid;CarryByTwoHandles;ContinuousDieRoll;ContinuousPenWalk;CapturePourControlReplay;CaptureUnsupportedPourMustNotScore"
~~~

3. BR2 需要已有 NEURALIFE_R2_INPUTS 和新建的 NEURALIFE_R2_SCREEN。BSignals 使用相同授权输入和本机 R09/R10 清单，核对校验码，另设 NL_REQUIRE_EEG=1 和 S02 的 -eegRuns、独立 -eegEvidence。BSurvey 单测 SurveyReachablePads。四个圆柱批次各建新的 NL06_EVIDENCE 目录。NL06_MATRIX 依次为 nine、compare、probe、30，过滤名称依次为 CylinderOriginalNineInputs、CylinderFixedFingerInput、CylinderPracticeProbe、CylinderMatrix。
4. 设置 NEURALIFE_UNIFIED_EXE 为新目录中的 Neuralife.exe，调用 Unity 的 -batchmode -projectPath "<独立工程>" -executeMethod UnifiedBuild.Windows -quit -buildTarget Win64 -logFile "<批次>/unity.log"。只运行离线启动检查。参数 -screen-fullscreen 0 -screen-width 1280 -screen-height 800 -neuralifeSmoke "<截图目录>" -logFile "<启动日志>"。核对末尾场景数与错误数。实际操作体验留给本人。
5. 同基线、同提交、同环境时复用 comparison_basis.json 并核实三项内容，不能直接用于其他源码。运行 python -B -m Tools.DualTrack.b_compare "<早期 play1.xml>" "<12 月 28 日证据目录>" "<本轮根目录>" "<新账本目录>" 后接 BPlay2、BR2、BSurvey、BSignals、BCyl0–BCyl3 的完整目录。自带工作区差异的实验不得列入该命令。另查 ClockReview/eight.csv 对照上轮八项，不能只看全量为零的失败计数。

## 回退和重新检查

若需复原，在隔离工作树按 edfc1169 打开旧版，或直接运行保留的 a1d56b28 旧包。不改写分支历史。对纯净 0e32622a 的代码差异可先执行 git apply --reverse --check "<B-change.patch>"，只用于核对。该补丁不含文档和既有的 B 基础实现。A 的工作树不能直接重放该补丁。首个异常和重复操作见 B-Acceptance.md。

仅对本地研发，使用获准的测试环境。所有输出按离线仿真记录。