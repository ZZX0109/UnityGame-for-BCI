# Neuralife 眼动追踪与交互

本目录提供运行、复验和移植说明。眼动实验室独立运行，物体交互另外接入既有 PhysicalGraspLab。两者共用采集、滤波、锁定和日志代码。安装包不上传实验文件。

## 2026-12-15 · GitHub 复审后的计分与质量修正

本轮从 `codex/neuralife-eye-lab-20261214` 的 `7688ae4c174e02226b0164ddc3138bb672f4a407` 继续。以下反例使用合成输入，检验采集和计分规则。系统眼动校准、真机误差及摘戴恢复仍需按 [PICO 验收单](PICO-12.md) 单独测量。

### E1　按首触前的候选评价抓握预测

同一只手第一次碰到某个物体时，首个 `Down` 锁定此前 100–150 ms 的候选和首触时间。后续手指加入或部分离开不改变预测。首触没有合格候选就保留弃权。最后一指离开、试次结束或记录中断会清除活动接触。再触碰分配新编号，两手触碰同一物体时分别计数。

CSV 保持 55 列。`result` 中的 `episode_id` 标识本段内的接触过程，接触边沿另记 `remaining`，表示还在接触的手指数。按手部来源、手侧、物体和接触编号配对 `intent_before_contact` 与首次 `intent_result`。`contact_to_hold_s` 为两次 Unity 观察的 `time_s` 之差，表示首触至持有的观察间隔。不能用设备更新时间减去物理时钟。

查看 `summary.json` 的 `coordination.predictions` 和 `coordination.prediction_summary`。后者的 `matches / scored` 为预测命中比例，分母只含确定的匹配和不匹配。另列 `total`、`abstain` 和 `uncertain`。旧记录缺少编号，或录制从已接触状态开始而缺首触证据时，不确定项仅供诊断。旧的 `counts` 可能包含旧记录的诊断结果，正式统计使用 `prediction_summary`。

合成反例中，左手在 1.00 s 触碰 404，首触前预测为 405。1.40 s 第二指加入时即使候选已变为 404，1.45 s 建立持有仍记为 `mismatch`，首触至持有为 0.45 s。无编号的旧版同例保留这两项诊断值，不计入正式分母。

### E2　区分片段完整性、任务完成和九区覆盖

- `complete_record` 仅表示片段有结束行。`has_begin` 检查首行，`metadata_ok` 检查元数据。九点必须能从起始行读出有效 `planned_ids` 和正有限的 `board_m`。缺失计划时报告仍显示参考九宫格，标记 `plan_inferred`。
- `valid_segment` 要求开始和结束配对、含样本、任务与来源一致、计划和距离校验通过。`segment_issues` 给出排除原因。拼接文件按段独立分析，切换来源时拆段，不能跨段拼出完整试次。
- `end_reason` 仅在值为 `complete` 时使 `task_completed` 为真。`evaluable` 另要求有效片段与计划内每区可评分样本。OpenXR 每区还需独立更新，时钟可计算连续更新频率。正常全九点且符合以上检查才记 `full_nine`。补测须有 `retry_of`，即使补测覆盖全部九区也单列。手眼抓握场景另看 `coordination`。
- 合成 OpenXR 九区各两次独立更新，删去开始行后仍可查看 18 行样本和正常结束原因，但正式九区覆盖为 0 段。保留完整计划、距离和起止行则为 1 段。单独补测 2/2 不会把原记录 7/9 改写成 9/9。

### E3　先检查全体样本，再拟合个体阈值

每区排除前 350 ms 后，`region` 行记录应测帧 `profile_frames`、追踪有效帧 `tracked`、独立输入 `independent`、可评分数 `scored`、误差超过 6° 的剔除数 `excluded` 和拟合候选数 `fit`。应测帧含失追帧。OpenXR 按输入更新时间去重，模拟与头向用各自的本机采样时间。报告的 `reported_profile` 保留采集端计数，缺失计数不从旧文件推断。

每区追踪有效帧占应测帧、可评分数占独立输入、拟合候选数占可评分数均须至少 80%。九区全部可评分独立输入的角误差中位数须不超过 3°，并且每区至少 8 个拟合候选，全段至少 72 个有效速度对。这些均是可调整的工程门槛。仅正常完成原始九点后尝试拟合。`profile_ready` 记录建议值，`profile_rejected` 记录拒绝原因，未通过时保留默认参数。

合成反例中，每区连续 10 个 0.5° 和 90 个 12° 样本。即使前 10 个样本足以产生速度对，全体中位误差仍是 12°，不能应用该阈值。

### 复现实验

从仓库根目录运行以下测试。后两条命令演示分析本地 CSV 和生成采集覆盖清单，路径需指向受控的试次目录。覆盖脚本对原始 OpenXR 九点还要求全段至少 10 次有效更新，独立补测按自身计划判断。

```powershell
python -B -m unittest discover -s Tools/EyeTracking -p test_coordination.py -k ContactEpisodeTests -v
python -B -m unittest discover -s Tools/EyeTracking -p test_analysis.py -k SegmentTests -v
python -B Tools/EyeTracking/analyze_gaze.py .\Trials\example.csv -o .\Analysis
python -B Tools/EyeTracking/pico_coverage.py .\Trials
```

Unity Test Runner 在 EditMode 下运行 `SignalTests`，在 PlayMode 下运行 `EyeLabPlayTests`，分别检查接触边沿和阈值门槛，以及实际实验场景的九点、补测与接触记录。

### 本轮复验

Unity 2022.3.62f3c1 在本机复现了两种阈值误判。修复后 EditMode 33/33、PlayMode 7/7、Python 30/30。[七段复算摘要](Evidence-1215/review-segments.json)对应 91,454 条合成场景样本。四段九点记录只有一段满足完整九点要求。手动桌 404 首触无合格候选，保留弃权。回放段的命中不作为人工或设备表现。人工和头显试次均为 0。

本机证据在 `BuildOutput/EW1215`，包含 `quality-before.xml`、`review-edit-clean.xml`、`review-play.xml`、`review-python.log`、`review-report/summary.json` 和 `review-report/report.html`。首次编辑器进程在输出结果后停在 XR 关闭阶段，改用独立 `-batchmode -nographics -runTests -testPlatform EditMode -assemblyNames Neuralife.EyeTracking.EditTests` 复跑，退出码 0。

## 上版记录 · 来源质量、补测与放回

基于本地 `56ee0394` 继续，Unity 实现提交 `045e7f77`。现有 `NeuralifeEyeTrackingLab` 与 `PhysicalGraspLab` 保留各自入口。只读的 OpenXR 取样、时效和世界射线转换位于 `Assets/NeuralifeGazeInput`，与轮椅工作树内容和 GUID 相同。同步此小目录时保留各宿主 XR 启动和包版本。

### 九点与报告

- 未取得可评分射线的点按编号列出。结束后选“补测缺失点”只走缺失区域，另存 CSV，`planned_ids` 和 `retry_of` 指回计划和原件。正常开始仍走全九点。补测 2/2 不会写回 7/9，不进入全九点统计。
- 上版首次区分文件收尾和任务完成。当前正式覆盖检查见上文 E2，覆盖达标不代表精度达标。
- 保留按有效帧加权的平均角误差与逐帧 RMS。另按来源、有效段、区域和排除期界限，保留首个严格递增的输入时刻。重复占比以有时钟的有效帧为分母。按可配对间隔数除以这些间隔的总秒数计算更新 Hz。相同方向仍算更新。跨失追、非正时间差和超过 150 ms 的间隙不计入配对与有效时长。时间不可靠时频率留空。输入时间缺失时不以渲染时间补齐。模拟与头向单列。
- 报告含九宫格、逐点秒数、设备能力记录和异常段首尾样本序号。合成轨迹由 50 帧重复为 100 帧，逐帧 RMS 从 1.000° 变为 0.704°，更新级均为 1.000°，均有 50 次更新。见 [场景摘要](Evidence-1215/scene-summary.json)。
- `collect_pico.ps1` 先写同目录临时文件，检查末行和列数，失败可重试。已有结束行的原件不会被覆盖。只在离线环境用假 ADB 测过恢复流程。

### 选择和实际桌面约束

F8 开始后 F7 发起尝试。抬起后将物体降至桌面再松手，等反馈稳定。原有抬起事件保留，另按 attempt_id 记录目标、100 ms 原始持续命中、首次接触、有效物权与约束、抬起、释放和结局。释放间隙 ≥5 mm 归入掉落代理。近桌释放后既有 Placed 判定连续 250 ms 才算稳定放回。高处掉落后落稳不会改判成功。手部源、物理时刻和本机时间须分别解释。首选率以确认过的目标数为分母，同时列出未完成数。回放与运动学持有单独计数。

### 上版复验

Unity 2022.3.62f3c1 的 EditMode 29/29，PlayMode 7/7。人工和头显试次均为 0。实际场景的左手 404 球稳定放回 0.26 s，因抓前采样间断不可评分，不能推断真实眼动表现。用同一组偏移、交替抖动和失追输入比较 [五种滤波](Evidence-1215/filter-comparison.csv)。每种路径 600 帧，静态看相邻步 RMS，水平及圆周看追随滞后。相邻目标间距 2.4°，每种 5 次 300 ms 停留确认，未据此修改默认阈值。

```powershell
python -B -m unittest discover -s Tools/EyeTracking -v
& .\Tools\EyeTracking\test_collect_pico.ps1
```

Python 19/19，PowerShell 7 离线补拉 6/6。Unity 本机证据在 `BuildOutput/EW1215/eye-edit-final.xml`、`e3-play.xml` 和 `eye-report/report.html`。Windows 与 Android 均已构建，Android 包仅含眼动场景。下一步使用 [PICO 验收单](PICO-12.md) 在 1.8 m 对照 OpenXREye 与头向，再测 1.2 / 2.4 m 和摘戴恢复。未接入外部 BCI 或 EEG。参考来源与许可沿用 [仓库清单](参考与移植边界.md)，本轮未引入第三方工程。

## 已有操作

- **九点个体阈值**。正常完成全九点且通过 E3 的全体样本和逐区检查后，点“应用个体阈值”，只在同来源使用。用角速度第 90 百分位的 1.2 倍限制在 20–60°/s，用稳健噪声估计的 5 倍限制在 1–3°。可恢复默认值。此处调整检测灵敏度，不改变原始测量。
- **近场双手交替**。在注视选择中切换确认方式。按提示先锁定再捏合，青色标记为双指中点。桌面用鼠标左右键模拟手侧，无法检验空间对准精度。远场捏合不要求伸手靠近。
- **随机抬物**。Windows 进入手眼抓握的手动桌，空手且视线有效时按 F8 录制，再按 F7 抽取目标。通过原抓握控制操作小球、大球、方块或圆柱。取得物理持有且同一手持续离桌至少 5 mm 达 250 ms 才记成功。抓错、提前松手、45 秒超时和取消分别记录。再按 F7 继续，F8 保存。
- **抓前意图**。结合候选持续时间、直接命中和腕部接近方向打分，仅使用接触前 100–150 ms 的历史估计。证据不足时放弃预测，不驱动物体。分析器分手侧及手部来源统计腕路径、峰速、完整伸手段直线距离与路程比值。超过 150 ms 的断点不拼接。持有时间相对本段该物首次注视，首次伸手指标以该侧本段首次动作计，多次独立比较应分段录制。
- **真机复核**。见 [PICO 12 组验收单](PICO-12.md)。仓库中的脚本位于 `Tools/EyeTracking`。

## 快速使用

1. 在 Windows 中保留整个 Windows 文件夹，启动 `NeuralifeEyeTrackingLab.exe`。默认用鼠标模拟视线。鼠标点击操作菜单，空格切换记录，R 将面板放到正前方。面板左侧切换任务和数据源，顶部切换滤波，右侧设置参数。
2. 在 PICO 中打开 **Neuralife Eye Lab**。戴好头显允许眼动权限，确认系统眼动开关打开。用黄色头向指针对准菜单并按扳机，或先张开再捏合。若未授权，选择“申请设备权限”，也可在系统应用权限页操作。使用“系统眼动校准”，完成校准后返回。若系统没有对应跳转入口，请从系统设置进入眼动校准。白圈表示交互视线，黄点只操作菜单。
3. 选择“真实眼动”，确认 OpenXR 开启、追踪有效。九点任务每点默认 2 秒，前 350 ms 留给眼睛转移。尽量保持头部静止，只用眼睛跟随亮点。结束后记录九区域的角误差、头部转角及眼相对头部的转角。分别测试 1.2、1.8、2.4 米虚拟面板。面板按比例缩放以保持角尺寸，桌面另有视窗适配，以 CSV 的 board_m 为准。
4. 平滑追踪可选水平、垂直、圆周、八字和变速路径。视觉搜索按提示寻找特定颜色和形状。注视选择依次确认高亮数字，可选停留、捏合、外部 BCI。Windows 鼠标在捏合模式下以单击模拟并标为 SimulatedClick。BCI 模式只有接入外部事件才会确认。
5. Windows 顶栏点“手眼抓握”进入原抓握实验场。F8 开始或保存眼手记录，F9 停止并切换数据源。先看目标，再用原本的操作方式抓握。右下角可返回实验室。回放标记 REPLAY，双手日常活动的运动学持有单独标记 ADL_KINEMATIC。当前 PICO 独立 APK 仅含眼动实验室，未打包桌面抓握界面。

### 真机验收

- 在真实眼动通道做九点，查看每点有效样本、头部四元数变化、眼相对头部角度变化、目标切换和角误差。比较相同视区的头向通道，避免把头向当眼动。出现有效数据才具备继续评估的条件。头显声明支持扩展、应用启动或视线光标可见均不能单独证明眼动精度。
- 主动遮挡或临时摘下头显后，检查 invalid、Lost/Recovered 或暂停结束记录。追踪无效期间不能触发新的选择。重新佩戴后重复九点，检查校准漂移。退出系统授权页后确认再次获得应用焦点。
- 单独验证 XR Hands 的左右拇指、食指跟踪。先分开到 34 mm 以上，再捏至 20 mm 以内，失追后先重新张开。如果系统未提供有效双指关节，不能由扳机代替捏合通过验收。
- 保留真实 CSV 在本机，按任务单独归档。没有该记录时，真机眼动、校准效果、独立眼动与真实捏合均保持待验证。

## 分析实验数据

- Windows 默认数据目录为 `%USERPROFILE%\AppData\LocalLow\DefaultCompany\Neuralife Eye Lab\EyeLab`。Unity 编辑器采用工程产品名 Game04-VirtualHand。设备目录为 `/sdcard/Android/data/com.neuralife.eyetrackinglab/files/EyeLab`。
- 在本目录运行下面命令。第一条自动分析 Windows 最新记录，第二条处理指定文件，第三条从已连接的 PICO 复制并分析最新实验室记录。采集脚本只读设备，输出默认在“文档”下的 NeuralifeEyeLab。也可用 -Adb、-FileName 和 -Output 指定路径。需要 Python 3.9 以上，分析程序只用标准库。

```powershell
python -I .\analyze_gaze.py
python -I .\analyze_gaze.py .\example.csv -o .\Analysis
.\collect_pico.ps1
```

打开输出中的 `report.html` 查看有效率、任务统计、分区结果和热图的 XY、XZ、YZ 投影。悬停可读出世界坐标与停留时间。程序同时保存 `summary.json`，按文件、任务段和来源分组。多次执行到同一输出目录会更新分析结果，输入 CSV 不被改写。

## 处理规则

| 环节 | 实现与解释 |
| --- | --- |
| 数据源 | GazeSensor 从 OpenXR 的 EyeGazeDevice 读联合位姿。要求扩展、授权、有效头姿、设备启用、位置和旋转跟踪标志、时间及数值有效。仅用 trackingOrigin 转世界坐标一次。丢失信号不会改用头向。HeadDirection 和 SimulatedMouse 单独标记。 |
| 时钟 | time_s 是 Unity 单调时钟的本地回调时间。OpenXR 样本的 source_time_s 是 Input System 最近更新时间，手部行保留发布者原始时间。二者不等价于眼部摄像头曝光时间。重复设备更新时间的多个渲染帧不能算作多次独立硬件采样。 |
| 方向处理 | 原始方向用于统计。交互方向可选原始、5 帧均值、6 Hz EMA、One Euro 和常速度 Kalman。One Euro 最小 1.5 Hz、导数截止 1 Hz、β 为 3。失追、跨来源、超过 150 ms 间隙后重新初始化。 |
| 注视 | I-VT 计算世界方向相邻帧角速度，低于 30°/s 连续 100 ms。I-DT 在 100 ms 滑窗按首方向构建局部角坐标，水平和垂直极差之和不超过 1.5°。另存眼相对头部角速度。高速段达到 60°/s、持续 12 至 120 ms、首尾位移至少 1°才作为扫视候选，头动也可能造成候选。 |
| 选择 | 目标连续命中 500 ms 标记锁定，默认停留 800 ms 确认一次。短时丢失暂停计时，超过 250 ms 清空，恢复帧不得触发。两者与注视事件分列。BCI 使用 SubmitBciConfirmation(targetId, monotonicSeconds)，要求同一目标、当前停留内、150 ms 内且不可重复。 |
| 测量 | 九点角误差取原始方向与眼到刺激方向夹角均值。偏移取射线与目标平面交点至目标距离。散布是角残差距均值的均方根，精密度另列相邻帧角位移 RMS。离线静态 RMS 排除跨区域和无效对。追踪滞后在 0 至 500 ms 按 10 ms 搜索最小方向平方差，静止或资料不足留空。 |
| 三维目标 | 先直接光线检测。未直接命中有效物体时使用半径 24 mm、角范围 2° 的球扫，复查到表面的遮挡，按角距、既有停留和最近手腕接近方向评分。该得分只影响候选高亮。隐藏物体不参与目标评分。热图按原始交点累计 20 mm 世界体素的秒数，跨无效帧及长间隙不积分。 |
| 眼手指标 | first_fixation 按同一原始物体持续命中 100 ms 回溯起点。首个 5 mm 腕位移作为伸手开始。下一次物理约束取得前 800 ms 内有持续注视才进入一致率分母。记录同物体 150 ms 内的最近原始命中与指尖 Down 距离。非目标占比包含未命中时间。每 10 mm 以上位移段转角达到 60° 记一次腕轨迹方向改变代理。没有任务尝试分母时仅计实际约束次数。 |

阈值均为可调整的工程初值。眼动分类、辅助命中、方向改变代理和演示结果未做临床验证。原始方向指 OpenXR 提供的估计位姿，不含眼球图像、瞳孔直径或独立左右眼数据。

### CSV 主要字段

- 每段以 begin、end 包围。sample 行的 origin、dir 和 raw_hit 为原始世界射线及交点，filtered_d、target_id 和 point 为交互结果，raw_target 与 locked_target 分别记录直接命中和锁定。单位为米、度和秒。头部四元数顺序为 x、y、z、w。未取得真实头部跟踪时 head_tracked 为 0，记录的是相机姿态。
- region 行保存每点统计，select 记录确认方法与对错，heat_voxel 的 point 是体素中心，dwell_s 为累计秒数。contact_Down 的 point 为接触点，offset_m 是配对成功的眼手空间距离。constraint_acquired 来自已有所有权和物理约束共同生效。task_hold 仅表示日常活动道具持有。空值代表缺测。
- 位置和本机时间保留到小数点后六位。源时钟采用双精度往返格式。独立 Python 复算给出 I-VT 分歧帧数、角速度及角误差差值，阈值边界可能受舍入影响。

## 工程入口

Unity 菜单 Neuralife → Eye Tracking → Open lab。独立场景位于 `Assets/NeuralifeEyeTracking/NeuralifeEyeTrackingLab.unity`。运行时代码位于同级 Runtime。接入点为 `Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspGaze.cs`，只读取已有事件，不调用抓握、关节或执行器写接口。

运行 Build Windows demo 构建桌面版。切换 Android 后运行 Build PICO APK，配置方法会保留控制器并检查 EyeGazeInteraction、HandTracking、PICOFeature 和 PICO4ControllerProfile。输出位于 BuildOutput/EyeLab。Windows 默认未启用自动 XR，若本机没有 PC OpenXR 运行时，桌面使用鼠标或相机方向。测试程序集为 Neuralife.EyeTracking.EditTests 和 Neuralife.EyeTracking.PlayTests。Python 测试执行 `python -m unittest discover -s Tools/EyeTracking`。

更多来源、软件版本和跨工程迁移边界见 [参考与移植边界](参考与移植边界.md)。
