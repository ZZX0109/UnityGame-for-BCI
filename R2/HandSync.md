# HS03.1 · 三模型同步实验台

核心代码 `34b429d39b949673bb59929b55ee40df2800af8c`，Windows 构建与界面预览 `87b8378951996fece080e02cc7c2217d1ff603af`。构建 ID 为 `2efb84a03411493883e97a86efbb5175`。

第 03 批，Windows x64，Unity 2022.3.62f3c1。仅限离线仿真与合成夹具。右手。无设备写出、SDK 轮询、现场数据读取、真人干预或临床结论。保持原 InspireG2Lab 和 Game01–03 不变。

## 使用

在本地交付目录打开 Windows/HandSync.exe，保留同目录数据文件。源码场景为 `Assets/VirtualHand/Experiments/InspireG2/HandSyncLab.unity`。从左到右依次观察 Elena、ZRH300 图片拟合和 RH5。按暂停，再拖动时间轴。回退会从头重算，避免使用未来状态。焦点丢失后需点播放。

- 张手用于检查零位，握拳从第 32 帧开始弯曲，第 64 帧保持，第 240 帧发出 OPEN。捏合使用 Elena 原生捏姿与 RH5 拇食对指轨迹。五路手套无法独立对掌，明确拒绝。轨迹不证明指腹已经相触。
- 圆柱模式三路各自演化一件同规格负载。只比较接触、抬起、滑移、释放与指尖间隙。预设动作和握合请求均不能作为成功证据。
- 故障回放在第 72 帧去掉中指有效位，手套锁存失效，另两路继续。第 80 帧 REJECT，第 96 帧 STOP。重新开始才会复位。意图回放使用随场景提供的 HandSyncIntent.csv，接入同一 R2Replay。PRED 标签只可表示既有离线回放。
- 连续调节模式选拇、食、中、环、小，再拖四条滑块，支持组合动作。每路柱高依自身量程显示，白线表示目标。重新点击手势可从头开始。点击“回放本次调节”可重演最近这次输入并拖动时间轴，最多缓存 120 秒，切换模式即清空。记录后续帧会将当前帧和后续帧保存至 `Application.persistentDataPath/HandSync`，Player.log 中有输出路径。切换试次、结束记录或拖动时间轴停止写入。记录中途开始的圆柱试次不能计完成。
- 打开 report/index.html 浏览三路逐通道对照与抓取事件。按试次选取，移动图上光标对齐同一帧。feedback/channels.csv 是独立构造的反馈挑战，不能与 Unity 轨迹拼成实测跟踪精度。

## 复用和量纲

一次 Step 对应 25 ms。主键为 session、trial、seq，单调时钟 t_ms=25×seq。内置样本使用同一合成会话，交互记录每次创建独立 ID。origin、source、nature、assist 独立记录，device_authorized 固定 false。未获得的压力和传感器弯曲标记 unavailable。数值缺失用空值表示，输出按 trial 与通道分列，不计算跨单位均值。

- HandSyncTrial 调用现有 HandRigDriver 姿态和 G2Model、Retarget、Bench、FK。20 路依拇到小排列，拇指为 CMC/MCP/IP/对掌，其他为 MCP/PIP/DIP/侧摆。屈曲 0–1，对掌与侧摆中点 0.5。Map 按名称重排，拒绝错手、重名、缺失与越界。RH5 以零位、符号和限位转为模型弧度。四指 MCP/PIP 对应主动关节，食中指侧摆方向反转。拇指 MCP 取 CMC 和 MCP 的平均，IP 对应 DIP，拇指弯曲与对掌共同确定 yaw。独立 DIP、无名指及小指侧摆无对应独立执行通道。5 个从动角由 Link.Read 推算。捏合与包络使用原 Inputs.Pinch 和 GraspPose.Wrap。
- 手套分支运行时仅引入 IGloveDataSource、GloveFrame、GloveVisualBinder 和所需右手资产。原 R2GloveBench 输出 Estimated，弯曲预设为每指 3 路屈曲均值 ×0.72，沿用 0.4 s 一阶响应及原补偿。实际压力、弯曲和执行反馈未知。图像基线、实物空表、独立生成步骤及授权待核清单见 [手套标定](../Tools/Glove/README.md)。
- 仅使用同钟且独立的合成反馈做负例复验。命令、ACK、回显、估计、模拟回读、实测分列。设备绝对角度与模型相对弧度保留两份，八区为五指和掌面三个代理，厂家次序与实际标定待核。详见 [反馈说明](../Tools/R2/HandSyncFeedback.md)。

## 圆柱与负例

- 三件负载均为直径 38 mm、长度 100 mm、质量 60 g 的理想圆柱，摩擦系数 0.85。每路独立使用原 Bench.SideWrap、Transport 与 ContactGeometry。方向固定，仅平动。指尖相对圆柱的带符号间隙为 mm。RH5 用原触点与分节代理。Elena 和佩戴体用指端骨骼、三节中点及掌垫，指代理半径分别 6 和 7 mm。手套触点为佩戴姿态代理。模型比例和接触区域不同，不能由此推断抓握力。手套仍使用图片拟合版。
- 以腕至中指掌指关节和食指至小指掌指关节连线正交化，在掌指关节近端 22 mm 注册掌面。张开时从 Elena BakeMesh 找到掌侧最近投影点，估计掌垫偏移约 19.43 mm。沿食指与小指掌指关节跨度居中放置负载。Elena 拇指先外展，再依次弯曲 CMC、MCP 和 IP，按反向次序退出。内收时重算掌系，用有限次逐指二分约束手指闭合。限制的是虚拟姿态，物体不会自动跟随手指。发生抓空时不带载起升。
- 800 ms 请求闭合，2,800 ms 计划上移 80 mm，3,800 ms 计划横移 100 mm，4,900 ms 下降，6,000 ms 请求松手。抓稳沿用掌面、对侧拇指、至少三指和连续三帧支撑。抬起要求 grip 且高度超过 60 mm。通过需要完整 300 帧，按序出现请求、手指接触、持稳、抬起、请求张手和释放，无掉落且各帧有有效几何。min_proxy_gap_mm 为当步约束评估的全部代理最小间隙，容差沿用 0.025 mm。gap_mm 为本步负载积分后的五指端点间隙。未持稳不报告滑移。
- 早期缓慢松手在载荷仍悬空时失去支撑，RH5 在 6,100 ms 判掉落。改为明确 OPEN 后，一度观察到正常释放事件，但空中松开时第 243–246 帧仍有代理穿透，最深约 18.825 mm。保留两组负例，最终加入下降阶段及全帧几何检查。没有修改原物理解算或放宽容差。首轮旧记录缺少独立掌托字段，不能作为通过证据。

## 复现和结果

- 原基线 29f4d3bc 的 R2PredictionFollowsManualJointPath 读入 PRED 夹具，时间 0、20、200、400 ms，对应 REST、CLOSE、HOLD、STOP。旧场景走手动通道并取得合法 RH5 角度，通用 CLOSE 采用捏姿，手套为五路预设。原始 before.xml 1/1，写入 XML 后 Unity 关闭时出现云配置证书错误和超时，单独终止该测试进程，退出码 −1。保留原实验的正常回归。
- 新场景用相同 PRED 输入在 25 ms 采样到 CLOSE，三路响应按同一个试次记录，400 ms 停止。对照项还包括按名称重排、错手拒绝、通道故障锁存、手动连续输入可复播，以及丢包、反向、超调、冻结、重复与过期帧。原反馈对照会误纳发送回显、非独立读回和异钟输入。修订后拒绝三者，保留正常合成序列的每指 0.1 bend01 平均绝对误差。
- PASS · Windows 程序加载 RH5 原始几何、Elena 右手及图片版右手套。定向 PlayMode 3/3，EditMode 3/3。Python 反馈 23/23、报告 5/5、标定 3/3。26/26 组反馈场景判定符合预期，其中 2 组正常、6 组异常定位、18 组拒绝。所有数字仅描述软件夹具。EditMode 写完 XML 后也受同一 CDN 超时影响，等待关停后进程退出码 −1。PlayMode 退出码 0。七个合成试次包括张手、握拳、捏合、圆柱、故障、R2 回放和 81 帧手动调节输入。
- 具体证据见 [HandSyncResults.json](HandSyncResults.json) 的构建 ID、源码 SHA、试次、传感器故障、各通道摘要、负例与摘要散列。交付目录提供三个 XML、Trials/*.sync.ndjson、report/index.html、feedback/summary.json、fit-0/1/2.json、Negative/、Version.json、changes.txt、SHA256SUMS.txt。历史负例的原几何定义与本版有差别，以各自所在目录及字段判断，不能并入最终单次成功率。Trials 中的相机拼图仅供检查几何，捏合及故障失效时手套列留黑，Preview.png 为三列界面。个人数据和设备私有资料不入库。

## 单次结果

每路一次，不能推断成功概率。事件时刻单位为 ms，破折号为缺测。计时以固定回放步为准，不等同于机器延迟。

| 路径 | 初始掌托 | 首次手指接触 | 持稳 | 抬起 | 释放 | 最大滑移 mm | 几何无效帧 | 完成 |
|---|---|---|---|---|---|---|---|---|
| Elena | 有 | 1375 | — | — | — | — | 0 | FAIL 0/1 |
| ZRH300 图片版 | 有 | 1775 | — | — | — | — | 0 | FAIL 0/1 |
| RH5 DG2 | 有 | 1625 | 1700 | 3175 | 6075 | 0 | 0 | PASS 1/1 |

两路失败均未形成持续的对向支撑组合。Elena 在先前的同时闭合方案中曾出现单帧拇指屈曲突变约 0.259，分阶段闭合并改用前一姿态包围接触根后，本试次最大单帧拇指 CMC 变化约 0.039。最终两路拇指端点最小间隙约 6.02 和 5.68 mm。改善了轨迹连续性，仍需继续做手型与圆柱的适配。未将碰触端盖、接近或合手视为搬运成功。RH5 抬起帧数从空中松开的 116 帧降至 74 帧，原因是提前下降。零滑移来自本模拟工况，真实物体滑移未知。

## 使用限制

- 保留图片拟合版作为基线。三种姿态在实际蒙皮上分别检验 30,325 个顶点和 84,113 条不重复索引边。掌侧衬垫距离中位数约 0.075 mm。伸展、半握、握拳时全网格近交边数依次为 1,863、1,909、2,584，衬垫近交边数为 36、35、541。握拳风险上升。该数包含擦边，开放腕口不能给出封闭体穿透深度，需人工复核掌侧及指根。不能据此认定无穿模或实物贴合。
- BLOCKED · 缺少经批准的实物尺寸、标尺视图、正式只读接口、独立回读和设备时钟。现场跟踪精度、端到端延迟、RH5 零位与八区实物线序、手套真实压力和实测弯曲均未知。
- NOT RUN · 实物版三姿态验证、设备读写、真人或临床试验、左手同步、PICO 和全工程回归。无自动外发，无控制器链路。

## 在新环境复验

使用已授权的项目包缓存、Unity 2022.3.62f3c1、Python 3.11+ 与已有 NumPy。未添加新包。RH5 三角网格不进 Git。本机从已有离线副本逐一核对 G2Sources.json 的 32 个 STL 摘要，按原顺序恢复 G2Geometry.bytes，SHA-256 为 255834cc908f62432d662f304bb6b7733bb024df2669ee4e5c5a97d5c9463403。缺少时按 [原工程说明](../Tools/InspireG2/README.md) 在关闭 Unity 后使用 `python Tools/InspireG2/fetch_model.py` 获取固定源并校验。否则沿用 BenchView 简化显示，不能据此验收原网格。

在根目录使用 PowerShell，下面沿用本机路径。按机器配置调整 Unity 和 Python 位置。

```powershell
$u='D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe'
$py='C:\Program Files\PsychoPy\python.exe'
$out='BuildOutput/HandSync'
New-Item -ItemType Directory -Force -Path $out
function Invoke-HandSyncUnity([string]$options) {
    $argsHS='-batchmode -force-d3d11 -buildTarget StandaloneWindows64 -projectPath "'+$PWD.Path+'" '+$options
    $p=Start-Process -FilePath $u -ArgumentList $argsHS -WindowStyle Hidden -PassThru -Wait
    if ($p.ExitCode) {throw $p.ExitCode}
}
Invoke-HandSyncUnity "-runTests -testPlatform EditMode -testFilter Neuralife.G2.Tests.HandSyncChecks;Neuralife.G2.Tests.R2IntentBenchTests.FingerFaultAndLossStayLatched -testResults $out/edit.xml -logFile $out/edit.log"
Invoke-HandSyncUnity "-runTests -testPlatform PlayMode -testFilter Neuralife.G2.Play.HandSyncPlay;Neuralife.G2.Play.LabPlay.R2PredictionFollowsManualJointPath -testResults $out/play.xml -logFile $out/play.log"
Invoke-HandSyncUnity "-quit -executeMethod Neuralife.G2.Editor.HandSyncBuild.Windows -logFile $out/build.log"
& $py -B -m unittest discover -s Tools/R2 -p 'test*feedback.py'
python -B -m unittest discover -s Tools/R2 -p 'test_hand_sync_report.py'
python -B -m unittest discover -s Tools/Glove -p 'test_calibrate.py'
& $py -B Tools/R2/hand_sync_feedback.py --build (git rev-parse HEAD)
python -B Tools/R2/hand_sync_report.py "$out/Trials" "$out/report"
```

输出目录保留七个合成试次的 NDJSON、网格证据、交互曲线、反馈夹具与 XML。记录文件夹也可作为 hand_sync_report.py 的首个参数。每份试次各自校验 seq、session、hand、clock 和 t_ms，非零起帧保留绝对时标，跳帧拒绝。不要用真实数据替换夹具。使用 `--hs03-preview` 启动 Windows 程序会跑圆柱第 160 帧并自动退出，Player.log 报告临时截图位置。常规体验无需此参数。

每次构建在内存中暂时清空 Standalone XR 加载器，结束时还原，未改 PICO 配置。Windows 构建默认可能随 Unity 拷贝项目已有的 StreamingAssets。制作本批本地交付时应排除 StreamingAssets/Replays，保留原工程文件不动。使用独立新目录，例如从仓库根执行以下命令，目标路径由操作者选定。

```powershell
python -B -c "import sys, shutil; shutil.copytree('BuildOutput/HandSync/Windows',sys.argv[1],ignore=shutil.ignore_patterns('Replays','*DoNotShip*','*BurstDebugInformation*'))" "$env:HS03_WINDOWS_NEW"
```

首次独立预览继承了项目 OpenXR，现场无运行时，未读到现场设备。隐藏窗口的交换链截图全黑。最终构建使用空 XR 加载器列表，预览参数需在可见窗口下运行，隐藏或批处理模式无重绘时返回 3，不能作为视觉验收。最终交付程序在窗口模式运行，退出码 0。预览将同一个 DrawPanel 绘制到新 RenderTexture 后读出，并检查非空画面。仅在预览模式启用。未进行真人操作体验测试。

## 起点与回退

2026-12-21，开始前本地分支与远端相同。r2/rh5 与 r2/glove 起始工作树均干净。只修改 r2/rh5，未发布。

| 分支 | 核对 SHA |
| --- | --- |
| r2/rh5 | 29f4d3bc00b28e2917f3b5006d2b011c6aa9c3b3 |
| r2/glove | d75ab368856101cc1589ee74f6ab4e556090281a |
| r2/glove-vr | b2babbf684f37a65060b79984e223c1c28750783 |
| r2/pico-tasks | a9814bb930c7aa88d89f58fe5ff11315ec6c12a9 |
| r2/desktop-tasks | 12e0ee67cdaf673fb089fc4890c23a0554c49aeb |
| r2/eeg-intent | 113958c13cdf008b5745fe67cf3497477cf9975e |
| codex/neuralife-eye-lab-20261214 | da3d22f8905253a3d20503a3c7a47dee1061219b |

运行时直接切回 InspireG2Lab.unity 即可使用原实验入口。撤回代码时先保留本地工作，按 Version.json 记录的提交从后往前逐项 git revert。不要覆盖其他工作树。图片版母本始终保留，实物候选另存。新环境中 Unity 可能重写 XR 及 ProjectSettings 的序列化内容，复验后仅处理本次生成差异。
