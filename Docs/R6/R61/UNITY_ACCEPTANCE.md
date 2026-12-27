# R6.1 桌面与现场复测

云端未装 Unity Editor。以下是待签收步骤。请先保存手头场景。复测时记录 git rev-parse HEAD、工作树、系统、Unity 和包版本、屏幕分辨率。仅用隔离实验场景。不要连接电机、串口、刺激器或真实外骨骼。

## 在没有 Unity 的机器先看整段

在仓库根目录打开终端。按 [交接](HANDOFF.md) 准备 Python 依赖。输出放新目录。

```bash
python -B Tools/R6/r61.py demo --task X05_key_unlock --source synthetic --coupled --report ../R61-live
```

每行输入一条，依次试 run、off、on、early、retry、open、stop 417、recover、regrasp、quit。依次应见完成、换姿误差、完成、过早握拳、新意图后完成、空中掉落、中止、回程深穿、恢复后完成。每条从同一初态重新算。这里用户选择策略、故障和停止步，腕轨迹、闭合输入与放手脚本由仿真提供。另可执行 `python -B Tools/R6/review.py ../key-review.html --verify`，浏览器逐帧看原始曲线。只读页无控制效力。

## 打开编辑器

1. Unity Hub 打开含 Assets、Packages、ProjectSettings 的仓库根目录。版本使用 ProjectSettings/ProjectVersion.txt 中的 **2022.3.62f3c1**，配好 Windows Build Support、Test Framework 和仓库锁定的包。先排除 Console 编译错误。不要通过升级全项目解决缺包。
2. 选择 **Neuralife → R6 → Open Lab** 或同级 A–F 菜单。按提示保存原场景。新建临时场景后点 Play。上排选模块，下排选 Lab、X01–05、Unlock。应看到 R6.1、tick、输入来源和阻塞原因。选错任务可切回 Lab 后重开。
3. R 重开，P 暂停，暂停时句点单步，空格切换握持，Esc 停止，E 导出。输入后端不读旧键盘时直接点同名按钮。导出到 Application.persistentDataPath 下 R61-会话号-步号.json，Windows 通常在 %USERPROFILE%\AppData\LocalLow\公司名\产品名。只留诊断摘要，不含原始 EMG。相同步号重复导出可能覆盖，请按场次归档。
4. 每项做成功、故障和停止后重开。停止后 tick 和执行计数不再增加，旧输入不能复活，重开 session 必须变化。切出窗口、失焦、禁用组件、积压超过 0.25 s 和退出也要核对。对同一带时间戳输入分别限 30/60/90 Hz，按 10 ms 模拟步比事件顺序、首次分歧、停止步和终态。不得按显示帧数计分。

| 顺序 | 操作与应见结果 | 能力边界 |
|---|---|---|
| A、X01 | Synthetic fist 后看波形与判定。Inject gap 后旧握拳不能触发。重开后切 Local 8ch replay。本地实录 X01 的 decision 表示分类，confirmed 表示又连续接受了 200 ms。收到原始流间隔超过 20 ms 时必须停。X01 有握持再 Turn lever 和 Pull door，单独拉门不解锁 | 实录文件是本地时序回放。没有文件时应拒绝并说明来源。无连续握力真值 |
| E、F、X04 | 选择 3/4/6，切 Input、IK / bind、Skin、Proxy，拖 Target。F 同目标切 None、Fixed、Need、Bounded 看叠图和正功。X04 去掉胸参考应停 | 桌面默认合成估计与单肘模型。E 可在 Inspector 绑定 measuredWrist、可读 SkinnedMeshRenderer wristMesh 和 wristProxy。缺网格应显示不可用。叠图不能替代 Python 全身验证 |
| D | 先 Close，双侧接触后上移滑块，观察 held 与 slip。切杯或钥匙，改 Slick、Boost、Roll。抬起后去掉 Thumb contact 或松手，应滑移、落下或拒绝持有。回桌再抓 | 受限指垫模型。无设备时由用户给合拢和目标高度 |
| B | Door、Drawer、Key、Driver、Shears 分别切换。先勾 Contact、Grip、Support，再 Advance 和相应 Twist。故意关 Center，观察偏位退回。重开启用 Center。去掉 Profile / edge 或 Support 不得伪造成功 | 五种简化机构，X03 是独立弹性孔缘代理。实物接触和衣料穿扣待验 |
| X05、X02、Unlock | 先重开，选 Exo、Plan、Center，等 reach 变 contact 才勾 Close，保持到 open 再松开。X05 只取放，X02 与 Unlock 共用含换姿、退回、重插、旋转、回正和拔出的链。分别提前闭合、空中松手、关闭纠偏和点停止 | 桌面用户给闭合和辅助开关。C# 用简化接触和程序轨迹，未移植完整 Python 耦合优化器。停后用 Reset 重来 |
| C | Sponge 拖动压下再释放。Towel、Page、Rope 先夹两端、拖动再松开。相同输入比较 2/4/8 steps 与三材料，导出。毛巾放手后看满 60 步 | 交互参数试验。CPU 完整碰撞、单角与等预算对照见 evidence/grid.json、fold.json |

有许可的本地 UCI 缓存可执行 `python -B Tools/R6/replay_emg.py ../r61-local.csv --unity --data ../R61-cache`，将生成文件仅在本机复制到上述持久目录。绝不提交、共享或将患者标识写入文件名。

## 批处理与桌面构建

Windows PowerShell 从项目根目录执行。将 Unity.exe 位置替换为 Hub 实际安装路径。关闭同项目的 Editor，确认有可用授权。每次用新输出目录。

```powershell
$unity = "C:\Unity\2022.3.62f3c1\Editor\Unity.exe"
$root = (Get-Location).Path
$out = Join-Path (Split-Path $root) ("R61-" + (Get-Date -Format yyyyMMdd-HHmmss))
New-Item -ItemType Directory -Path $out | Out-Null
foreach ($m in @("EditMode","PlayMode")) {
  $xml = "$out\$m.xml"
  & $unity -batchmode -projectPath $root -runTests -testPlatform $m -assemblyNames "Neuralife.R6.$m" -testResults $xml -logFile "$out\$m.log" | Out-Host
  if ($LASTEXITCODE -ne 0 -or !(Test-Path $xml)) { throw "$m failed or missing XML" }
  $r = ([xml](Get-Content -Raw $xml)).'test-run'
  if ([int]$r.passed -lt 1 -or [int]$r.failed -gt 0 -or [int]$r.skipped -gt 0 -or $r.result -ne "Passed") { throw "Inspect $xml" }
}
$env:NEURALIFE_R61_EXE = "$out\R61.exe"
& $unity -batchmode -quit -projectPath $root -buildTarget Win64 -executeMethod Neuralife.R6.Editor.OpenLab.BuildStandalone -logFile "$out\build.log" | Out-Host
if ($LASTEXITCODE -ne 0 -or !(Test-Path $env:NEURALIFE_R61_EXE)) { throw "Build failed" }
& $env:NEURALIFE_R61_EXE -logFile "$out\player.log"
```

检查 XML 实际数量和全部日志。构建仅包含临时 R6 场景，结束应清除临时场景且原 Build Settings 不变。用独立播放器重复上表，检查材质显示、字体、窗口缩放、场景切换和导出文件。分别签收 Editor、构建和播放器。仅有 exe 不能签收交互。

## PICO 现场

使用公司的隔离 XR 测试场景和已授权 SDK 配置。先在相同数据源、物体尺寸、左右手、轨迹和版本下比桌面及设备回放，再测实时。将已有 XRHandsPoseProvider 拖到 R6Lab.optical，选 D 或 E 的 Optical 26 并确认手侧。检查有效 device 来源、非镜像、26 点布局、原点和递增时间戳。首帧建立时基，缺源、过期或换原点应阻塞。控制器姿态不能代替光学关节。未接入适配器的任务仅按合成或人工输入登记。

同一人同一场景左右手各 10 轮，逐轮测握放、遮挡及恢复、旋腕、交接、拿钥匙、抓杯。交接用原隔离场景额外复验。留匿名表，列版本、头显型号、刷新率、SDK、输入源、左右、任务、轮次、追踪丢帧、尝试、完成、掉落、误释放、重复所有权、峰值穿透、滑移、恢复毫秒、停止后执行数。Profiler 导出帧时、物理耗时及 GC 分配的 P50/P95，对照 1000/刷新率 ms。未采到的项填 NA。禁止默认录制视频。发现停止后继续执行、自动吸附、过期重放或非有限值时立即停止该路径，保存匿名证据。

## 续作肩肘耦合入口

在 F 或 X04 勾选 Coupled shoulder + elbow，选 Low、Mid、High 和 None、Fixed、Need、Bounded、Trim、Settle 或 Fast。切换时重开会话，100 Hz 运行 301 步后自动暂停。检查腕误差、正功、介入时间，导出核对 wristMm、axisMm、peakNm、aidMs 与 reachMode。目标是终点不超过 35 mm、每轴不超过 2 Nm、正功不超过 10 J，未达到应显示 missed。X04 去掉胸部参考要立即停止。此模式使用固定 88% 合成输入与坐姿参考，不读取电机。关掉复选框恢复单肘模型及拖动对照。

在 X05 或 Unlock 勾 2 joints / Trim，Exo 勾选时使用 Trim，取消时使用无辅助。切换这两项会重开。等进入 contact 再 Close，直至 open 时取消 Close。若 301 步未达到，须显示 endpoint 并禁止抓取。达到后撤销肩肘辅助，把接触许可交给原 C# 抓握模型。对比过早勾选、安全停止、重开后 session 变化。该模式只用腕误差把关，后续指垫和锁是桌面简化模型，不具有完整 Python 物理。复验 EditMode 的 ShoulderElbowHandoff 和 PlayMode 的 ShoulderElbowResetAndHalt。上述交互、编辑器测试和构建均待签收。

## 八项续作的优先复测

下列模式是新增加的可选路径。上表的旧路径保留。首次运行先在 Editor 确认编译无错，执行上面的 EditMode、PlayMode 与独立播放器检查。重点看 FoldUsesSixtyHzAndStops 和 3D 抓取的更新、停止、重开。桌面控制面板可滚动。切模式会重开，请先 Export。核对 Application.persistentDataPath 下 R61-{session}-{tick}.json 的输入源、停止原因和判定，切勿把录制中的用户动作与脚本轨迹混记。

1. **D 抓取。** 在 D 勾 3D contact solver / 50 Hz。先用 Keyboard / mouse，选择 Pinch、Tripod 或 Wrap。试钥匙和 Cup instead of key，依次选择 Normal、Reduced、Slick。勾 Thumb contact、Close，观察稳定接触后上推高度，勾 Move 横移，试 Roll 和 Boost。下降回桌后才松 Close。检查接触数、受力残差、摩擦裕量、滑移、释放。分别去拇指、空中松手和失追，落下或明确停止才合理。不可仅因接近而持有。单独切 Optical 26 时以首个有效指垫中点标定，需实际提供关节，禁用陈旧输入。此路径与 PyBullet 对照夹具分别登记。
2. **取放和开锁。** 选 X05 pick、X02 或 Unlock，启用 3D contact solver、2 joints / Trim、Exo、Plan、Center、Thumb 以及 Relief + one recovery。Close 在 reach 阶段关闭，contact 后开启，到 open 再关。脚本给指垫路径，光学模式只给握放。逐步核查取放和开锁，导出 slipMm、freeMm、stableRelease，滑移 ≤8 mm，回桌且稳定后才能成功。逐个重开，试关闭 Center、提前握、移动中连续失去 Thumb。均应失败。另在移动段仅点击一次 Lose thumb for one step，核对有限重抓、自由位移计费及最终回正拔出。单步和连续失接要区别记录。14 阶段各首末一次 Stop / signal loss，停止后继续执行步数必须是 0。对应脚本时钟参考见 [八项实测](DEEP.md)，手工操作耗时单记。
3. **C 毛巾。** Towel 下选 Two-way 7 x 7 / scripted 160 ticks。Soft、4 steps 开始，60 Hz，第 160 步暂停，查看覆盖和峰值穿透。重开改成 2 / 8 steps，再逐次试 Release L / R、Slick。要求双角 4、8 子步松手 60 步后按原覆盖和穿透线判定。2 子步、丢角、极滑不可误报成功。指垫按预设目标走，布反力参与求解。
4. **X03。** 选 Deformable annulus / 200 Hz，初始偏移滑块调到 9 mm，开启 Limited rim response。勾 Contact、Grip、Profile / edge、Support、Twist、Advance。检查剪开一次，再保持支撑和推进 49 步。检查孔缘应变、轴向穿过和支撑。重置后在相同偏移关反馈或中途去支撑，不应通过。此处剪刀仍是独立机构。
5. 每组先验证单步、暂停和重置，复核会话号变化、无旧抓握残留、取消后不可续跑。检查 30 / 72 / 90 / 120 Hz 输入重放是否出现首个分歧。记录实际帧耗时、分配、异常帧和现场遮挡，未取得的数值填 NA。通过 .NET 回归不能签收这些项目。

### C14 双层翻页

在 C 选择 Page，勾 Two sheets / scripted 106010。青色为上页，金色为下页，来自同一组几何、间距和材料。勾选 One outward retry per tip 应在第 85 个 60 Hz 步后暂停，导出 solver 应为 PagePair，upperCaught=2、lowerCaught=0、extraProbes=2、pagePins=0、pagePassed=true。关掉该选项重跑应抓到下页，doubleTurn=true、pagePassed=false。开启重试后分别在开始、翻动中途、结束前停止。停止应解除挂点，继续按 Step 不能增加 pageSteps，Reset 应新建会话。核对 PlayMode 的 TwoSheetsStopAndRetry。这里重播预设的两张 4×4 网格，固定 2 子步，非手指追踪。关掉双层选项保留单页手动入口。

## B 六自由度模拟工具

切换 Lab → B Tools → Key 或 Driver，勾选 6 DOF / 50 Hz。先运行 EditMode 的 PilotNeedsContactAndHasBoundedRecovery 和 PlayMode 的 SimulatedToolHonoursClockAndGripLoss。按以下步骤将导出 JSON 留在本机。

1. 起始 18 mm，Bounded，Profile 和 Contact 打开。选 Grip 和 Advance。暂停后 Step 每两个 10 ms 时钟推进一次。左右手各复测一轮，预期纠偏两次，钥匙完整插入、旋转、回正并拔出，螺丝刀螺距累计至少 2 mm。Export 中检查 solver=ToolPilot、pilotPassed、pilotReason、pilotSteps、pilotRetries、depthMm、turnDegrees、feedMm、correctionMm 和 correctionDeg。设置变化新开会话，先导出再切换。
2. 同样初态改 Axial only 或 Hint，偏心过大时最多三次重试后锁止，不能偷偷纠偏。Hint 金色线表示建议方向。拖动偏移滑条后需重新握持。失去 Profile 或 Contact 不得穿过联锁。反转、阻滞与中途失接触另存记录。Reverse 不是撤销。
3. 推进时取消 Grip、停止或切后台。恢复后操作不得再前进，重置才能重开。再进入原 Door、Drawer、Shears 和 Unlock 检查旧模式未被替换。控制器输入为脚本轴向指令，未接入光学手和受力手指。

## D 四候选旋转控制器

Lab → D Grip，桌面输入，选 D、3D contact solver、Key roll。分别选 Manual、Hint、Plan，点击 Close、Run。固定初始 −40°，第 15–44 步输入每步 0.9°，读角延迟两步，50 Hz、94 步。切换条件自动重置。无失联的 Plan 应达到持有、上移 >25 mm、滑移 ≤8 mm、最终绝对角度 ≤5°。Manual 与 Hint 不自动纠偏，轨迹应一致。Export 复查 fingerPolicy、fingerPassed、fingerAidDeg ≤50、fingerPeakDeg ≤2、slipMm、rollDeg、indexLoss 与 extraFinger。勾选食指丢失重做三组，检查 46–52 步触点数变化。松开 Close 或失焦必须锁止。退出后复查原自由抓取和光学输入。运行 PlayMode 的 RollHasAnIndependentClockAndStops。

模拟器使用接触点代理。临时增加辅助指与食指缺失是离散试验条件，指位切换未解算完整手部解剖或自碰撞。该页未写入光学手姿，也不代替 PyBullet 极滑物体试验。

## C 毛巾网格切换

先跑 MeshMatchesControllerResolution。C XPBD → Towel 开双夹爪响应，默认 7×7。分别选择 5、7、9 网格，切换后核对会话更新、初始尺寸不跳变、无残余点或越界、节点数为 25、49、81。每组跑 4 子步软材料，再测 2/8 子步、硬/中材料、Slick、单侧提前松开和 Stop。导出 foldSize、foldSteps、foldPassed、coverageXZ、coverage3D、stretch、peakDepthMm。检查 CPU 帧时间、GC 与 simulation backlog，9×9 是压力测试，不能靠跳步维持帧率。对照同网格 Python 记录，失败也需一致。

Guard 额外允许在可靠对指仍接触时补一次支撑。复验和 Plan 相同的失联和无失联输入，分别导出 extraFinger、辅助角度和失败原因。此支撑是合成触点开关，不是无名指姿势跟踪。

TransferPilot 是纯算法组件，通过 .NET 匿名管道和云端 PyBullet 做闭环，未安装为 Unity 场景的物理引擎。用 Python 3.11 环境运行 transfer_parity.py 核对交互。在 Unity 检查程序集导入与测试后还需另验 PhysX 接触、力单位和固定步长，切勿把仿真命令输出到硬件。

## D Grip · 原生刚体闭环复测

**状态为已实现待测。** 项目版本 2022.3.62f3c1。云端做过 UnityEngine.Modules 2021.3.33 的类型编译和独立 CPU PhysX 运行，二者都没有启动 Unity。以下步骤只用于模拟。关闭真实设备输出。

1. 进入本分支，记录工作树和 SHA，核对 ProjectSettings/ProjectVersion.txt。在编辑器保存已有场景，通过 Neuralife → R6 → Open Lab 打开隔离实验，Play 后选 D Grip、Lab、桌面输入，点 Native PhysX / box transfer。原实验时钟暂停，独立 PhysicsScene 启动并停在第 0 步。若出现重力错误，检查全局重力是否为 (0,−9.81,0)，代码不会改写项目设置。
2. 先用默认 140 g、54 mm、摩擦 0.55，点 Step，随后 Run。青色为两侧动力学指垫，金色为自由方块。图形跟随解算结果。面板给出左右法向反力估计、桌面反力、横移、双重滑移上界、侵入、稳定帧、落桌支撑帧、释放时刻和张开帧。P 暂停，句点单步，Esc 停止，R 重建试次。Stop 和失焦后的物理调用不得增加，只能复位。Back to D 销毁本地场景并重置 D。禁用组件也应卸载本地场景。检查场景列表没有持续累积的 R61-Rail 对象。
3. 在 Next trial 选预设，切换 0.18，勾选补偿，点 Reset trial 后才应用。131008 为 237.55 g，131013 为 251.60 g，131039 为 222.61 g。逐个 Run，点 Export CSV，按界面路径拷贝文件。取消补偿后重复测试。第一次 131008 在云端代理解算器通过，后两例分别滑移超限和触桌反力断续。实际 Unity 判定允许与代理结果不同，必须记录差异。将 131008 切至 0.04，拒抓或落回台面可解释，虚假持有严禁放行。
4. 在 Window → General → Test Runner → PlayMode 运行 NativeTransferTests。三个刷新率均须使默认工况在 264 次解算后严格完成，停止后不多走一步。另测极滑重物拒抓、取消和超 250 ms 的时钟积压。按本页原批处理命令补跑全套 EditMode、PlayMode 和 Win64。保存 XML、编辑器日志、版本、CSV、录屏与首差异帧。五个新增测试未在云端执行。
5. 在仓库根目录执行下例。第二个输入是交付包中对应编号、摩擦、模式的实际 CPU PhysX 轨迹。位置组文件名用 pd，补偿组用 new。仅支持完整 264 步和同一组输入。比较方块与两指位置、方块姿态、双侧接触与支撑边沿、释放和最终结果，分别允许 1 mm、1°、1 物理步。结果相符和抓取成功分开。退出 1 需查差异，禁止放宽阈值。跨引擎之间有材料合成、解算器和冲量输出差异，二者常会偏离。此项也不能替代两语言同模型逐步一致性验证。

~~~bash
python -B Tools/R6/rail_compare.py /path/to/rail-session-264.csv /path/to/physconfirm/131008-0.18-new.json ../trial-131008.json
~~~

每组严格通过须双侧承载离桌，在 118–149 步至少 30 步离桌高度 >50 mm、双侧有接触且无桌面支撑。横移 ≥25 mm，落点误差、升程滞后、相对指中点和相对指令中心的累计最大位移分别 ≤8 mm。211–217 步至少一次双侧接触且有桌面支撑，连续三次支撑后才允许主动释放。末十步至少八步张开无夹持、已落桌且高度误差 <2 mm，不得中止或误持有。

PICO 和现场复测仍按本页原流程。此入口只有脚本双指和方块，不能把它当作手追踪、无凸缘底角指尖、钥匙、杯子或患者稳定性实测。若要评价患者稳定性，另需经许可的标定、手侧、时钟、失追、主动放手意图和物体轨迹记录。
