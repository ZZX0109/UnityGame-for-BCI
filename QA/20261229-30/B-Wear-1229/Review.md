# B 专项 · 三维穿戴与助力算法复核

**可用合成回放说明。** [运行 Windows](Windows-8e51be20/Neuralife.exe) → 外骨骼与遥操作 → EX02 机构适配 → 专项 → 打开三维穿戴预览。EX06 专项可直接用内置合成输入比较。未进行人工体验、头显验证、实体运动或临床试验。

[交互复核页](Wear.html) · [一页操作卡](Manual.md) · [节点和孔位](Mounts.csv) · [进度和反例](Progress.md) · [交接说明](Delivery/Integration.md) · [证据校验](evidence.csv)

## 版本和范围

本机工程 Dual，feature/exo-okr-offline，基线 deadee288a16e9e9239496283f6b6d20144ae70f，上次构建源码 0e32622a。独立验证副本 DualWin 使用 8e51be204fb1b07ee2440d6bf41fdcb76bd1cb62，Unity 2022.3.62f3c1。[版本快照](Build/trees.txt)和[差异清单](Delivery/source.csv)。原始提交、本机旧包、共享分支和人工记录均保留。未推送本轮提交。没有将上一轮共享抓取的五文件补丁带入本轮构建。

- 沿用 BHandRig、BView、BPractice、BCup、HandRigDriver、UpperLimbBareArmLabRig 和项目原生手型标定。EX03 与原始计时算法仍可用。新增 BWearPreview、BBrace、BWearPanel、独立着色器和 BWearRig 引用，以及 BProgressAid、BStudy 和合成 EX03 输入。新助力仅在 EX06 独立副本启用。
- 在工作站 Downloads、Desktop、Documents 和 D 盘 NeuralifeQA 范围内未发现指定的 Neuralife_B_Exo_Starter_20261229.zip。采用 P01–P10 的代理方案，没有导入或声称绑定 39 个静态零件。右手、右前臂和指节采用现成骨架，只有相关局部蒙皮。左手、肘部以上支具及其余指的机械件未覆盖。
- 参考工程 [REFERENCES](../Dual/Docs/Integration/ExoOKR/REFERENCES.md) 的 O04–07、O15–17 及 [OpenSim](https://github.com/opensim-org/opensim-core) 的肢段局部坐标与关节轴表达。助力沿用 O08、O11、O12、O14 和[机器人训练控制策略综述](https://pmc.ncbi.nlm.nih.gov/articles/PMC2710333/)所区分的主动与按需条件。此处的阈值、演示轨迹与计时均为项目仿真设定。Elena FF / [Rigged hand](https://sketchfab.com/3d-models/rigged-hand-eae97cc2a742413cb5338ab942b12c1e)，原资产、蒙皮改编和本地渲染图遵循 [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)，[项目署名](Windows-8e51be20/Elena-hand-attribution.txt)。

## 三维随动

1. 只复制右臂的 Transform、两层蒙皮与右手控制器。不复制 Avatar 上的 Animator、其他脚本或碰撞体，不在原人物上运行第二套 IK。穿戴层每次读取手部姿态完毕后的关节变换，单独渲染，F1、F5 和锁定后释放。三种模式与两个视角共 [30 张图](Wear.html)，合成回放合计 20 秒一轮。坐姿第一人称为桌面相机。
2. 以腕和中指根确定纵向，以食指根、小指根和纵向的叉积确定背向。PIP 轴孔沿两指节背法线的平分线定位，背侧标称偏置 23 mm，伸缩上限为该值的 1.25 倍。保留[18 mm 旧版测量](Panel2/joints.csv)，食指弯曲时皮肤顶点到杆轴距离扣除 3 mm 后曾为 −1.79 mm。旧版 Panel1 未正确应用蒙皮尺度，测量已作废。修正与项目 ElenaSkinContactSampler 相同，BakeMesh 使用 true 后再转世界坐标。
3. [五姿势](Landing/joints.csv)的指间角为 6.58° 至 57.05°，腕托相对腕节点的最大定位误差约 0.00015 mm。按开合动作另对 [551 步](Landing/frames.csv)逐帧采样。P09 浮动导杆、P10 近节杆和中节杆的有向外包盒与蒙皮顶点间最小采样间隙 **2.12 mm**，按四位小数记录，首次在第 190 帧出现。该段 PIP 角约 6.58° 至 60.94°。没有观察到反折。未测的三角面、指套、腕托和其他零件局部穿入仍未知。屏幕实时显示的轴线代理净空与蒙皮采样值采用不同几何，不能互换。
4. 专项 551 步先检查计算路径，五个姿势另独立渲染。为排除未绘制时漏测显示层的问题，又在隔离副本仅应用[额外测试差异](Delivery/FullRender.patch)，每一帧实际绘制裸手和支具，分别与渲染前的右臂变换矩阵比对，随后恢复测试文件。共 1102 次绘制，[逐帧结果](RenderAB/frames.csv)与专项统计字节一致。核对了重算的杯位、阶段和完成标志，原始两路轨迹序列化完全一致。这里的成绩是解析抓杯完成标志，未接管统一版计分。原 EX02 装配 [M 档与错装例](Landing/fit.txt)分别为 +4.00000 / −4.81365 mm，文件内列出最近点坐标。原装配检查与穿戴代理独立。

## 进展按需策略

[原始合成输入](Landing/synthetic.capture.json) · [三路指标](Landing/metrics.csv) · [原对照](Landing/original.pair.json) · [EX07 断流副本](Landing/timeout.pair.json)

右手 M、强度 0.55、初始手位（−70, 50, 30）mm、杯位原点，每 10 ms 取最近已到达输入。每条记录有输入、标定摘要和固定时钟。原始 EX03 轨迹和 EX07 副本在基线与候选间字节一致。原始无助力和原计时在 100 ms 首次不同。双路离桌后在 1730 ms 注入超时，仅副本停止。EX06 的另一组断流模拟在 2075 ms 收到最后一帧，超过 250 ms 后于 2330 ms 锁止。

- 仅在接近至搬运阶段、有效意图、未主动张开时允许。稳定持杯后要求前一拍拇指及另外至少三指支撑。上一拍位移扣除辅助后，估算相对误差改善速度，用权重 0.45 平滑。腕部按 1.8 / 0.7 mm、指令按 0.017 / 0.006 进入和退出。进展阈值为每步 0.078 / 0.09，持杯下降时为 0.09 / 0.097。持续落后默认 60 ms，增益上限 0.55，每步增加 0.055 或退出 0.09。
- 仅在持续滞后且已持杯的恢复阶段，针对滞后轴限制仿真腕部追赶速度，复用每轴 0.16 m/s 预算。原始输入、接触条件、杯体速度积分和完成要求不变。助力和限速分别计时，两者的并集为干预时间。释放时的正常脱离也会记在 lostFrames，另外给出排除主动张开的 lossOutsideOpen。
- 25 ms 采样的停滞场景在 2170 至 2480 ms 暂停自主响应，三组同条件。无助力于第 250 帧失撑。候选首次介入 228 帧、首次退出 248 帧，累计辅助 270 ms、恢复限速 350 ms，计入干预共 620 ms。原计时 1570 ms。两组都完成，峰值腕位偏差分别为 30.17 和 21.35 mm，候选较差。正常输入候选全程不干预。提前张手、断流、失追、错侧四种试验均停止且不计完成。
- 旧 [Panel2](Panel2/sensitivity.csv) 候选在 60 ms 配置下为 8/12。加入恢复限速后，[第一组独立验证](Skin/validation.csv)为 10/12，强度 0.48 正常和停滞均提前张手，原计时完成。这组数据用于定位下降阶段落后，之后仅作回归。下表单列新输入验证，所有完整指标保留。

|分组|无助力|原计时|进展按需|
|---|---:|---:|---:|
|[25 ms 调参组](Landing/sensitivity.csv)，60 ms 持续落后|5/12|10/12|12/12|
|[25 ms 定位后回归](Landing/validation.csv)|3/12|9/12|12/12|
|[20 ms 另组输入](Landing/heldout20.csv)，强度 0.18 至 0.98，17 档 × 正常与停滞|10/34|26/34|34/34|

20 ms 组原计时与候选累计干预 52070 / 38520 ms，平均每条 1531 / 1133 ms。各轨迹峰值腕位偏差的平均值从 22.59 增至 26.38 mm，提前结束的轨迹只计算到终止帧。以上均为同一合成动作族，没有据此推广到个体使用或更换默认策略。

## 回归与未验收项

|批次|通过|失败|跳过|范围|
|---|---:|---:|---:|---|
|[专项 EditMode](Landing/results.xml)|70|0|0|穿戴、策略、原始输入、回位和已有 DualTests 等|
|[全量 EditMode](FullEdit/results.xml)|1190|0|6|与专项有重叠。相对旧版新增 19 个编辑器测试|
|[独立输入补验](Supplement/results.xml)|1|0|0|MatchedVirtualBench。另 4 项缺双手配对 PICO 录制、1 项缺真实手轨迹|
|[入口 PlayMode](LandingPlay/results.xml)|2|0|0|开关、重开和 UI 资源释放|
|[定向 PlayMode](WearPlay/results.xml)|20|1|0|已含入口两项。杯 5/5，交接 8/9，固定腕对照、许可几何、三个倒液测试通过|
|[双路逐帧相机](RenderAB/results.xml)|1|0|0|独立测试增强，运行时代码与 8e51be20 一致|
|[Windows 启动](Smoke/smoke.log)|31|0|—|只验证场景启动|
|[倒液审核](pour-tests.txt)|3|0|0|Python 审核逻辑，单列|

**保留的共享场景失败**　DeskExchangeEarlierBoxOpening（406 左手，接收手闭合后 0.40 s 开给出手）。[原始 XML](WearPlay/results.xml) 记录第 625 步已稳定，第 651 步分离间隙 2.751 mm。在 PhysicalGraspLabScenePlayModeTests.cs 第 953 行核对的 32 步窗口内出现 0 个有效绑定，预期为 1。第 651 步是最后可见的分离观测，断言触发的精确物理步未记。[按版本比对](BoxComparison.csv)使用 DeskExchangeEarlierBoxOpening 过滤，每版共三个独立进程。基线 3/3，候选 2/3。顺序依次为基线、候选、候选、基线、基线、候选。候选首个单测在第 589 步有同类分离观测，随后也在第 953 行失败。两次失败的左手分离速度均为 −0.19620 m/s，已通过的五次单测为 −0.14022 至 −0.12888 m/s。观察到的关联不足以确定根因。专项代码不接入原生交接，未更改共享抓取、计分或场景。给 A 的最小复核为打开 PhysicalGraspLab，按[单测命令](BoxCandidate/command.txt)核对长方盒 406 左交右，接收手闭合 0.40 s 后打开左手，在随后的 32 个物理步同步记录绑定数、支撑和垂直速度。此项未通过稳定性验收。

- [固定腕 73 mm](Landing/fixed73.csv) 复用项目原条件。第五掌垫目标位间隙 −6.0001 mm。第 343 帧，即第一个回程指令，实测对无接触限速参考偏离 0.3704 mm。第 458 帧回位仍偏 13.9863 mm。首帧是参考差值超过 0.01 mm 的时刻，不能据此确定微观接触的最早发生时间。固定腕对照测试通过代表成功复现受阻。自由腕另列。未修改七轴约束。WrapEvidence 使用[本机许可几何摘要](WearPlay/geometry.json)，构建未捆绑该几何。
- [旧记录](legacy-pour.json)共 2079 帧，双手意图重叠为 0，旧日志记录过得分标志。按当前计分规则重放入杯 0 mL，仍拒绝得分。新双手合成回放 432 帧，入杯 286 mL、洒出 0 mL。见 [运行日志](WearPlay/unity.log)。
- [全部批次用例清单](checks.csv)。本次未跑全量 PlayMode。专项运行和独立复现分列，不与上一轮 425 项全量通过数合并。Windows 主程序 SHA256 为 059c313352892718258a120b87bdc6fc7c23ce67181084abe14f86f204f5dddb，Neuralife.R6.dll 为 b28ca5db6aa74feb6736b133f149314ba6b8acdcd98bf0bd7f3fe084c7fa47c9。程序版本需同时核对程序集。

人工体验、头显双眼与控制器、实体机构尺寸和力量、佩戴舒适性均未验证。交付范围内没有启动实体设备。先用 [操作卡](Manual.md) 复核，复现旧表现可直接启动[上一版](../DualEvidence-1229-1327/Windows-0e32622a/Neuralife.exe)。
