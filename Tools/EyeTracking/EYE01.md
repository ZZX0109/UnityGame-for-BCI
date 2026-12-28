# Eye 01 眼动消融与实机验收

本批只完成软件、合成反例和现场准备。真实参与者、现场精度、设备延时、眼手命中率及临床效果均无结论。原始 CSV 和录像留在团队批准的受控目录。项目仅保留源码、匿名汇总和操作规程。

## 实验入口

复用 NeuralifeEyeTrackingLab 场景和系统校准，Android 启动选择 OpenXREye。先按 [PICO-12](PICO-12.md) 验收原始链。眼动有效、头姿可用、已退出诊断和普通任务、校准流程结束后，由操作员明确开启 Eye 01。参与者不能通过注视或捏合写入新映射。正式实验隐藏条件名与光标。排错用 --show 对照白色原始视线与处理光标。原始眼动由 OpenXR 合并视线经已有 trackingOrigin 转换得到。没有独立左右眼图像或厂商底层采样时间。

|条件|请求掩码|唯一新增处理|对照目的|
|---|---|---|---|
|A|16|直接使用 frame.Ray|原始链|
|B|17|头坐标系内使用 VrEyeCheck 的已验收映射|B−A 个体校正|
|C|19|6 Hz 因果 EMA|C−B 静态稳定性与追随代价|
|D|31|命中 120 ms 锁定，短暂脱靶 ≤100 ms 暂停累计|D−C 锁定与容错的合计贡献|
|S|19|以 1.5 Hz 替代 C 的 6 Hz，仅后台同步记录|过强平滑反例|
|X|0–31|操作员指定，默认 31|拆分辅助开关的探索性条件|

X 的位值为校正 1、平滑 2、锁定 4、脱靶容错 8、确认判分 16。用 19、23、31 依次比较仅平滑、加锁、再加容错。容错依赖已建立的锁。关闭判分不会生成确认事件。所有条件均关闭空间吸附，辅助不挪动射线或扩大命中区。所有可判分条件共用 GazeSelection 的 0.8 秒停留。丢失有效性后清空状态。切换目标重新计时。没有有效映射则保留原射线并标记原因和实际掩码。已验证的恒等映射、训练级、手调、部分复测及失败回退都不能用作正式校正收益证据。

## 冻结协议 v1

以下为本次预设的工程试验判据，需在批准的真人流程内预登记样本量、顺序、保留集种子和构建哈希，执行中不改阈值。继续沿用 PICO-12 全部原门槛。先完成系统校准，再做 12 点拟合、5 点验证。调参只用训练记录。确认参数后使用未见过的随机种子重新采集 6 个中心和 6 个边缘位置，各 2 秒。另做水平、垂直、圆周、八字及变速各 15 秒。禁止用正式保留集调参。摘戴后重新校准，分新会话。

正式 AD 每人一对，预先平衡分配 AD 和 DA。每块按同一随机顺序交替进行 9 次选择及 9 次只观察。每次 4 秒，距离 1.8 m，目标直径 76 面板单位，相同九宫格、金色提示和确认反馈。仅观察时自然扫视，不要求停在金色目标，任何确认都记误触。配对共 53 个试次，单条件 35 个试次。主指标为每人 D−A 首次正确率的等权均值，预设至少 +5 个百分点。代价上限为误选率和漏选率分别增加 2 个百分点、每分钟误激活增加 0.5 次、正确确认时间增加 0.10 秒、每条路径 C−B 滞后增加 50 ms。分位置检查 B−A 误差和 C−B 抖动。任一缺测或代价超限均不判通过。单人、不平衡、非盲、缺少完整严格校正、缺块或有回退只供排错。完整性检查失败时保留原始文件并记录排除原因，不能只挑成功试次。

## 现场步骤与操作员工具

1. 仅在团队批准后由现场人员安装相应 APK。标准包 com.neuralife.eyetrackinglab.study01，双手专包追加 .hands。前者支持手柄与双手，后者用于检查 HandsOnly。先核对型号、固件、应用哈希和系统眼动能力。系统设置中的校准完成情况人工登记，应用不推定成功。
2. 先在标准包做 PICO-12 第 01–10 项。拒绝与授权眼动权限各验证一次，确认设备、扩展、头姿和 InputSystem.lastUpdateTime 持续更新。禁用手部输入参与这轮确认。单独的头向阴性对照只能留在旧任务。若权限不可用或系统不提供眼动，标为 BLOCKED。
3. 在普通界面使用 system 打开系统校准，calibrate 开始应用校准，失败后按提示选择 retry 定点补测或 calibrate 全量重测。raw 仅在失败后显式进入未验证的原始排错模式。diagnose 进入诊断，next 切换参考点，left/right/up/down 微调，zero 归零，done 退出。失败不得自动替换本次佩戴已接受的较优映射。停止调用 stop，失焦或暂停会终止当前记录。微调、摘戴、暂停后重新做完整标定并核对元数据。
4. 再执行 PICO-12 第 11–12 项。按原流程请求手部权限，核对左右手、XR_HANDS、近远捏合、错手、双侧、过远和遮挡。HandsOnly 从冷启动开始再走一次校准、故意失追、重试、诊断、微调和回退。登记无手柄时可达性。若系统阻止 ADB 写入专属目录，登记操作员入口受阻。手柄能力字段只表示能读取扳机特征，不能证明实际完成交互。
5. 采用下列预览。默认只打印，不连接设备。仅现场批准后对单条命令附加 --serial 设备序列号 --send --confirm，双手包加 --hands。先验证前台，再写入一次性 eye01.cmd，20 秒过期。排队后在头显或日志检查是否执行。命令送达不能充当校准通过证据。

```powershell
python -B operator_eye01.py calibrate --hands
python -B operator_eye01.py start --participant P001 --seed 9031 --arm AD --order AD
python -B operator_eye01.py start --participant P002 --seed 9073 --arm AD --order DA
python -B operator_eye01.py start --participant P000 --seed 31 --arm X --mask 23 --show
python -B operator_eye01.py stop
```

示例种子仅供预览。采集后按授权单独导出应用 files/EyeLab/Eye01_*.csv。原始记录和录像都不得提交。video_index.csv 中补录受控视频代号、起始同步偏移秒及人工复核状态。同步用实验首个目标出现帧与 trial 0 的 time_s 对齐。未录像留空。

## 日志与离线复算

以 Python 3.10+ 在 Tools/EyeTracking 下运行。每次使用新的结果目录。保留原始文件名，分开处理现场、历史与合成记录。GraspGaze 只接受含新接触字段的记录。

```powershell
python -B -m unittest discover
python -B eye01.py $first $second -o $newReport
python -B eye01.py $graspFile -o $newHandReport
```

- begin 记录匿名参与者、会话、条件顺序、构建、设备、输入时钟、权限、校正与种子。sample 的 time_s 为应用单调秒，source_time_s 为输入系统更新时间，seq 按观察递增。原点与目标为米，方向为单位向量，误差为度。result 内 A/B/C/D/S/X 依次为方向 xyz、角误差、直击目标、锁定目标、确认事件、实际掩码、回退原因、累计停留秒。质量字段区分有效、重复、倒序、间断和无效。
- 每个有效源时间只用一次。无效观察保留在分母。有效率为唯一有效更新数除以唯一有效更新数加无效观察数，不能解释为硬件采样频率。超过 150 ms 的间断或失效切断滤波与相邻差分。恢复时间从首个失效观察到下一次有效更新，未恢复或仅有源时钟空洞留空。静态前 350 ms 只用于稳定，不计误差，仍计质量。
- by_position、by_zone、contrasts 给出参与者、位置、中心与边缘的均值、最近秩 P95、静态相邻角差 RMS、损失和成对差值。复核 A 的原始方向，以头姿四元数及仿射系数独立复算正式 B，再按输入时差递推 C 和 S。核对 C 与 D 同向。角度按实际射线和眼至目标方向计算。动态用有效连续区间，在共同支持集上对 0–500 ms 每 10 ms 插值搜索去常偏差后的最小均方残差。静止、运动不足、窗口不足、命中上边界等情况留空。滞后包含人的追随和显示环节。
- selection 和 behavior_contrasts 区分同步反事实 shadow、非正式 pilot 和正式 active。首次正确率、发生过误选的试次比例、漏选率均以全部已结束选择试次为分母。漏选指全程无正确确认，失败数同步报告。达到正确的时间只对有正确事件的试次求均值。仅观察误激活按真实观察时长折算。paired 与 group 按参与者等权，单人或失衡标为 debug_only。合成报表只作软件排错。
- 桌面 PhysicalGraspLab 以 F8 启停，按手侧及首次 Down 接触回合比较手腕速度外推 180 ms、连续直视至少 100 ms、眼手一致融合。冲突为 ?，信息不足为 -。冻结应用收到首个 Down 前 100–150 ms 的最近预测。precontact 与 by_hand 报告命中、未命中、弃权、不确定和提前秒数。提前量使用 Unity 接收时间，物理传感器时间需另行同步。仅记录预测，不写物权。头向和鼠标下眼动及融合弃权。检查先看 A 后抓 B、遮挡、摘戴重校和切目标后旧 BCI 边沿。PICO 眼动包不含桌面物理抓握场景。

## 复现及回退

基线为 codex/neuralife-eye-lab-20261214 的 da3d22f8。其余参考 PICO a9814bb9、桌面 12e0ee67、EEG 113958c1、灵巧手 29f4d3bc、手套 d75ab368、VR 手套 b2babbf6 均在开始时核过远端。无全量合并。使用独立副本、Unity 2022.3.62f3c1、Android SDK 34、NDK、JDK 和可写 TEMP。构建前确保项目不被别的编辑器占用。以下在工程根目录运行，$unity 指向编辑器，$out 指向已创建的受控测试目录。逐条等待退出。

```powershell
& $unity -batchmode -nographics -projectPath $PWD -buildTarget Win64 -runTests -testPlatform EditMode -assemblyNames Neuralife.EyeTracking.EditTests -testResults "$out/edit.xml"
& $unity -batchmode -nographics -projectPath $PWD -buildTarget Win64 -runTests -testPlatform PlayMode -assemblyNames Neuralife.EyeTracking.PlayTests -testResults "$out/play.xml"
$fixture = Get-ChildItem BuildOutput/EyeLab/Eye01Synthetic*.csv | Sort-Object LastWriteTime -Descending | Select-Object -First 1
python -B Tools/EyeTracking/eye01.py $fixture.FullName -o "$out/Synthetic"
& $unity -batchmode -nographics -projectPath $PWD -buildTarget Android -quit -executeMethod Neuralife.EyeTracking.Editor.EyeLabBuild.BuildStudy
& $unity -batchmode -nographics -projectPath $PWD -buildTarget Android -quit -executeMethod Neuralife.EyeTracking.Editor.EyeLabBuild.BuildStudyHands
```

产出在 BuildOutput/EyeLab。菜单入口位于 Neuralife → Eye Tracking → Build Eye 01 和 Build Eye 01 HandsOnly。现场回退可退出独立包，使用原 Eye Lab。源码在干净分支上用 git revert 加本批提交号，不清理其他改动或历史数据。
