# 测试报告 · R3 B 阶段同步

仅计编辑器仿真、历史数据和离线验证。未进行真人或实体设备测试。二进制和原始帧留在授权机。下文 sync-1339、fix-1159、continue-1058 的共同上级为 Neuralife_R3_B_20261221。

## 五项复核

1. 三手分支 d1b3fefc 起，stage_sdk_history.py 同时预检 R09/R10，在同卷临时目录生成四文件和清单，回读后整体改名发布。拒绝已存在目标。使用 python Tools/R2/test_stage_sdk_history.py 加授权回放根目录，3/3 通过。S02 的两轮各 18 条历史决策已对账，含 4 次拒判。另跑 test_s21_actions.py，正常、额外、缺失、重复、乱序 5/5。没有上传回放和原始脑电。
2. 在同一条模拟圆柱记录上单独改动手别、任务、来源，分别去除 Hold、Lift、Move、Release、Placed，并注入提前、滞后、未知试次腕点。旧 b1a650e4 仅拒绝来源变化。ea74b0b2 拒绝全部 11 个反例，正常记录可导出。原取杯、触碰与超时样例导出 28 事件、4796 模型腕点。python -m unittest discover -s Tools/Assessment06 通过 8 项。
3. 原 CylinderMatrix 记录使用 python Tools/Assessment06/series06.py 跟矩阵路径及 --matrix30 复算。每手每档计划五次。检查槽位、身份、无辅助和重复会话，分开统计有阶段证据和最终成功。练习使用另一份矩阵，不传该参数。下表来自 sync-1339 的 stages.csv。共 20 次原动作在接触前停止，40 和 60 mm 分别还差约 12.52 和 2.52 mm。80 mm 交出重叠峰值 0.2046 mm，20 ms。

|组别|直径 mm|计划|启动|取得物权|持稳|抬起|搬运|释放|放稳|最终成功|
|---|---|---|---|---|---|---|---|---|---|---|
|无辅助 All|All|30|30|10|10|10|10|10|10|10|
|无辅助 Left|40|5|5|0|0|0|0|0|0|0|
|无辅助 Left|60|5|5|0|0|0|0|0|0|0|
|无辅助 Left|80|5|5|5|5|5|5|5|5|5|
|无辅助 Right|40|5|5|0|0|0|0|0|0|0|
|无辅助 Right|60|5|5|0|0|0|0|0|0|0|
|无辅助 Right|80|5|5|5|5|5|5|5|5|5|
|练习 All|All|6|6|6|6|6|6|6|6|6|

4. 掌内诊断使用 c78156e6 的 MeshContinuitySurvey。设置进程环境 NL_R3_SURVEY 指向全新目录，Unity PlayMode 使用筛选器 MeshContinuitySurvey。退出后运行 python Tools/Assessment06/inhand_steps.py 加该目录。首次整批进入失追时固定时钟重复，原失败保存在 sync-1339/mesh1。独立加载后 mesh2.xml 14 项采集完成，共 12530 步，间隔均为 20 ms。仅表示采样完整。下表为 sync-1339/mesh2/*.steps.csv 的脱敏汇总。球测蒙皮三角面、边和顶点，方体与圆柱仅测蒙皮顶点对解析表面的有符号距离，未检查相邻步之间的连续扫掠。最大跳变量为相邻物理步的位置和角度差，不设新的合格阈值。

|预设|步数|穿入步|峰值 mm @步|最大位移 mm @步|最大转角 ° @步|支撑结束步|桌面以上解除绑定步、阶段与终态|指令换指/不连续|换指最大位移 mm|持有时掩码不符步|
|---|---|---|---|---|---|---|---|---|---|---|
|BoxRotation|955|683|134.9658 @542|2.49335 @667|2.20752 @492|938|—|0/0|—|0|
|CylinderRotationX|1108|817|120.9146 @330|2.58626 @708|2.17501 @594|1089|1089/cylinder-x_release/Released|0/0|—|91|
|CylinderRotationY|1019|717|130.9541 @356|2e-05 @374|0.0 @1|751|751/cylinder-y_settle/Released|0/0|—|258|
|CylinderTranslation|765|483|118.6301 @280|2.58622 @485|0.0 @1|749|—|0/0|—|48|
|FingerGaiting|726|450|102.022 @280|0.24623 @430|0.0 @1|710|710/gait_release/Released|7/0|0.000634|30|
|FingerTransferRegrasp|1451|850|133.9661 @1248|2.49525 @655|0.0 @1|892、1433|892/thumb_transfer_fresh_epoch_separation/Cancelled、1433/transfer_release/Released|6/0|0.017505|191|
|GraspModeSwitch|626|284|46.01957 @539|0.28507 @472|0.0 @1|610|610/mode_release/Released|4/0|0.285068|16|
|PresetTrajectoryNegativeControl|534|179|53.91829 @511|2.18554 @467|0.0 @1|517|517/preset_release/Released|0/0|—|0|
|SlipDropRecovery|1051|337|36.16871 @1030|0.2249 @1026|0.0 @1|468、1034|468/slip_limit_failure/SlipDropped、1034/slip_recovered_release/Released|0/0|—|0|
|SphereRotation|1047|633|8.921594 @1022|0.0 @455|2.41252 @605|1030|1030/sphere-rotation_release/Released|0/0|—|392|
|SphereTranslation|783|0|0|0.23023 @587|0.0 @1|767|767/sphere_release/Released|0/0|—|0|
|SphereTranslationOutward|809|0|0|0.23023 @571|0.0 @1|792|792/sphere-outward_release/Released|0/0|—|0|
|TrackingLossRecovery|1110|337|35.84447 @1087|0.22619 @1078|0.0 @1|505、1092|505/tracking_loss/Cancelled、1092/recovered_release/Released|0/0|—|0|
|WristDrivenNegativeControl|546|188|35.76937 @463|1.37362 @476|0.0 @1|530|530/negative_release/Released|0/0|—|50|

支撑结束包含正常释放。支撑使用执行器绑定、物权、活动约束和非空手指掩码。连续性依据同一物体、绑定代次、连续支撑及活动指集合有交集。换指只统计持有时相邻非空请求的变化。非空交集不保证每个请求指都接触。空中解除依据目标底边高于支撑面，不等价于非自愿掉落。CylinderRotationY 第 751 步处于 settle，实际掩码由 7 变 5，绑定终止，留作异常。第 468 步 SlipDropped 与第 505 步失追取消分别属于故障用例。

双向移球复验最小净距 0.071004 / 0.018582 mm。此前 fix-1159/padG 为 0.071004 / 0.018612 mm。向外总采样步数从 777 到 809。旧版本每方向平移时 20/20 骨端进入，修后均无穿入。其余 12 个预设含故障对照均测到穿入。上述结果只适用于 R19，不能套用到桌面自由捏取或五项日常任务。

5. A 依赖按 [安装方法](STATUS.md) 从固定版本以 git archive 只读提取，B1710-03 与 A1709-B03 匹配并生成 Trials.html。verify_viewer.py 对缺件、摘要变化、重复、协议错误和来源错误全部拒绝，开关查看器前后宿主输入摘要与三个结局一致。未启动控制或写入 A。

## 沿用的回归证据

上轮自动输入中蓝球、长方体、圆柱双向交接 6/6，仍有 8 个弱支撑步。五任务测得倒奶 290.4 mL、末角 42.34°，切土豆 3 片，拧盖约 3 圈，笔帽插入约 26.19 mm，端托盘双持 6.26 s。保留失败记录和接触残差。三手 38 mm 圆柱五种输入，Elena 和 RH5 各 5/5 抬起并释放，手套关闭预摆位 0/5，开启 5/5。历史预测只驱动 Elena 右手。桌面六入口启动与 415 文件摘要已核验。未将上轮测试重复计入本次新增执行。

## 本地只读交接

按 STATUS 安装 A 依赖。在 EEG 分支运行 `python Tools/EEGHand/export_r3_history.py ROOT TICKS OUT BATCH HANDS_SHA`。ROOT 指向获准的历史回放索引根，TICKS 提供 R09 和 R10 两份动作流，OUT 为已有的本地交接目录，BATCH 使用新的 B 批次名，HANDS_SHA 指向产生动作的三手提交。B1710-04 经 A 的 read 和 process 读取，36 试次、84 事件，12 条 CLOSE 的模型峰高超过 60 mm。固定手腕、辅助显示，仅模型事件，无真人腕轨迹。R10 删去首步的副本被拒绝，未发布残包。查看器仍使用配对的 B1710-03 / A1709-B03，117 项指标，5 项异常检查通过。

## 2026-12-22 桌面增量 ee90b2d7

Unity 2022.3.62f3c1 Windows Editor PlayMode。原始失败及本轮输入留在内部 repair1410，旧版 Windows 包未包含本次修改。以下均为脚本模拟，不能作为使用者自主运动结果。

- 原 CylinderMatrix，NL06_MATRIX=30，NL06_EVIDENCE 指向独立空目录。使用原接近策略和到达条件，新增手动相对屈指映射。第一次非零输入定姿，后续增加量按三倍响应，上限额外 0.10，接近极限时渐收，零值复位。不读取直径、距离或物权来生成屈指量。线性对照可在试次外选择。禁止把两者合并为同一输入档。
- 用 python Tools/Assessment06/series06.py <目录>/matrix.csv --matrix30 复核。左右手每档各 5/5 放稳，原 40 和 60 mm 各 0/10，80 mm 原 10/10。计划、启动、获取、保持、抬起、搬运、释放、放稳各 30。无滑移、掉落或 IK 拒绝。核心段单次 p95 最大 4.68 ms，未测整帧延时。求解前最深 0.885 mm，求解后 40/60 未检出，80 左交出 0.204 mm 持续一个物理步。距离缺测不计为零。
- NL06_MATRIX=nine 单跑 CylinderOriginalNineInputs。原失败输入的前四指每次追加 0.005，固定九次，提前接触也不停止。40/60 两手 4/4 放稳。被动支撑生效后，60 左、右释放后分别 0.094、0.073 mm 一个物理步。持有未检出穿入。原失败和中间滑落记录保留在 meshB、nineD、guardE。
- 掌内场景 NL_R3_SURVEY 指向空目录，MeshContinuitySurvey 选择以下五项。python Tools/Assessment06/inhand_steps.py <目录> --only SphereTranslation SphereTranslationOutward TrackingLossRecovery SlipDropRecovery WristDrivenNegativeControl。4347 步三角面间隙最小 0.056908 mm，未出现绑定和物权不一致。两方向持续有效记录各 6 条，首次有效记录起的最大相对位移分别 1.148、1.287 mm。保留旧 384.64 mm 大球、预设腕和重力补偿，不能外推至自由小球。
- 实验切向限位让圆柱平移只有 0.308 mm，球旋转无计分，换指场景存在未建立支撑。实验补丁单独保留，未替换正式路径。旧三角形边界外推已修正，历史有疑问的面距离不能直接充当同算法基线。

## 15:22 补测

- sphereI 五组 4267 步复核未见穿入。tripodK 三指球转 975 步，最小面间隙 0.079766 mm。计分区间相对旋转 7.69°，腕平移 0，60 条稳定记录全部保持三指。此前 tripodH、tripodJ 分别有 244、232 个持有采样接触集合不匹配。
- presetL 反例 491 步，预设投影到两指约束面，12 次接受、实际位移 5.32 mm，主动计分 0。
- cylO 原圆柱平移 831 步，最小顶点间隙 0.271216 mm。参考姿态至放稳相对位移 0.533 mm，连续有效区间内 0.398 mm。原 Translation_MultipleShapesAndDirectionsFollowElenaTipCentroid 通过。cylM 两轴方案未通过，未在旋转路径启用。
- operatorG 七项通过，含笔杆横穿、骰角、已有穿入撤离与空中动作反例。无完整人工翻骰或移笔结论。练习模式 6/6 另计，Python 分析回归 10 项通过。

## 18:09 同输入圆柱 Y 轴补测

原 mesh2 顶点穿入峰值 130.9541 mm。spinS 无穿入但只有 0.01156 rad。spinT 通过原断言，仍有 176 个持有采样接触集合不符，因此新增旋转与稳定期持续三指断言。沿原接触授权路径，使用三指骨端在指定轴法平面上的有符号最小二乘转角，按剩余关节输入分配法向与切向运动，受原限位和接触门槛约束。没有改变任务输入、物权、速度上限和评分阈值。

Unity PlayMode 使用 NL_R3_SURVEY 指向新目录，过滤 MeshContinuitySurvey.*CylinderRotationY、CylinderRotation_TwoAxesAreFingerDrivenInsideWristBound、Translation_MultipleShapesAndDirectionsFollowElenaTipCentroid。用 python Tools/Assessment06/inhand_steps.py <目录> --only CylinderRotationY 复核。内部 repair1410/spinV.xml 三项通过，spinV/targeted.csv 共 1146 步，最小顶点间隙 0.174329 mm，31 条计分记录，峰值 0.026936 rad，持续区间 1.543°。失去支撑仅在第 1128 步主动释放。保留 spinT、spinU 中间证据。限原大圆柱、重力补偿回放及顶点采样，不能据此认定真实自由抓握或整张网格无穿入。

## 圆柱双轴顶点归因

基线 03fc82b4 加只读观测。NL_R3_SURVEY 指向新目录，PlayMode 过滤 MeshContinuitySurvey.*(CylinderRotationX|CylinderRotationY)，随后 python Tools/Assessment06/inhand_steps.py <目录> --only CylinderRotationX CylinderRotationY。repair1410/axisX2.xml 两项采集成功，axisX2/targeted.csv 共 2132 步。Tools/Assessment06 下 python -m unittest discover 共 12 项通过，见 region20.log。

- X 轴 1055 步，首次穿入第 266 步顶点 10865，峰值第 294 步顶点 10402 深 117.775 mm。783 步最深顶点均为非指端标签，无法细分掌面或近节。持有期间 440 步接触集合不匹配，计分记录 0。与历史峰值不同，保留各次结果。axisX1/candidate.patch 中的实验性端面约束在相同输入下最小间隙 0.272 mm，未取得物权，未采用。
- Y 轴 1077 步，最小手物顶点间隙 0.174329 mm，持续旋转 1.543°。按 steps.csv 的 tableGapMm 统计，438 步低于支撑参考面，最深 4.538 mm。ApplyStage2Environment 忽略支撑碰撞，当前回放不能证明桌面支撑有效。负间隙按无限平面测量，尚需核对有限桌面边界。顶点归因不代替三角面检测。

## 2026-12-23 有限桌面验证

基线 ab643934，Unity PlayMode 过滤 MeshContinuitySurvey.*CylinderRotationY，NL_R3_SURVEY 为新目录。执行 python Tools/Assessment06/inhand_steps.py <目录> --only CylinderRotationY。仅做模拟回放。Tools/Assessment06 运行 python -m unittest discover 13 项通过，repair1410/table23.log。新增列独立测量有限桌面的最大碰撞体分离距离和碰撞对忽略状态，历史缺列留空。

| repair1410 目录 | 同一手指输入下的调整 | 连续旋转度数 | 手物顶点穿入峰值 mm | 最低平面间隙 mm |
|---|---|---:|---:|---:|
| finiteY | 原始回放加观测 | 1.543 | 0 | -4.538 |
| tableY1 | 恢复桌面碰撞 | 0.477 | 0.052 | 0.048 |
| tableY2 | 再偏移接近位置 0.64 倍半径 | 0.733 | 0.207 | -0.005 |
| tableY3 | 再按最低点限制目标高度 | 0.648 | 0.440 | 0.005 |

finiteY/targeted.csv 共 1015 步，全程忽略桌面碰撞对，ComputePenetration 独立检出 385 步重叠，最大 4.533434 mm。原 axisX2 为双轴连跑，独立运行步数不同，最低平面间隙一致。前三轮实验尚无有限碰撞体读数。tableY2 在旋转中取消后重新取得物权，tableY3 取消。候选均未通过，保留原始轨迹、XML 和 tableY2、tableY3 的 candidate.patch。场景保留原重力补偿，不能外推到真人。

## 2026-12-23 11:09 旋转计分与几何冲突

基线 359e3ff0。每条计分记录检查所覆盖的全部物理步，独立列出网格、桌面、忽略碰撞对及支撑冲突，缺失桌面数据单列。保留原分数。Tools/Assessment06 运行 python -m unittest discover 14 项通过，见 repair1410/credit23.log。原 finiteY 31 条计分记录全部包含桌面重叠，首次为步 631。详见 creditComparison23.csv。

依次在干净基线应用 repair1410/tableY4 或 tableY5 内的 candidate.patch，NL_R3_SURVEY 指向空目录，Unity PlayMode 过滤 MeshContinuitySurvey.*CylinderRotationY，执行 python Tools/Assessment06/inhand_steps.py <目录> --only CylinderRotationY。每个候选的 XML 表示采集完成。回放保留重力补偿，未测试人工抓握。

- tableY4 恢复碰撞，在端面偏心接近，沿当前至请求位姿搜索同时满足桌面与蒙皮间隙的候选。1019 步桌面最小间隙 0.078619 mm，手物顶点 0.157371 mm，忽略碰撞和重叠均 0 步。31 条计分无冲突，旋转及稳定期三指持续持有，步 1003 主动释放。计分时最大转角 0.012799 rad，低于要求。
- tableY5 增大偏心和指端预留间隙，1055 步无检出穿入，峰值仅 0.003319 rad，未采用。两组仅为模拟候选，原运行时穿入缺陷仍在。

## 2026-12-23 13:09 Y 轴回放同输入验证

仅 Y 轴在接近阶段将触点移向下行侧，按圆柱半径的 64% 偏心。恢复桌面碰撞，在指端运动给出的目标范围内搜索桌面和皮肤同时允许的位姿。滚动中的指腹受到压缩时，若切向投影违背原指令，仅允许沿实测梯度退让到原间隙下限，沿用关节预算和整手防穿检查。保留原手指序列、腕界限、授权及 0.02 rad 判据。输入为预设，接近路径由求解器调整。

- finiteY 旧版 385 步碰撞体重叠，峰值 4.533434 mm。tableY4 联合约束仅 0.012799 rad。tableY6 改为固定 0.5 mm 滚动间隙仅 0.005120 rad，弃用。tableY7 法向退让后 1019 步无检出穿入，峰值 0.028145 rad。
- 最终 tableY8.xml 三项通过。Unity 2022.3.62f3c1 PlayMode 过滤 MeshContinuitySurvey.*CylinderRotationY、CylinderRotation_TwoAxesAreFingerDrivenInsideWristBound、Translation_MultipleShapesAndDirectionsFollowElenaTipCentroid。NL_R3_SURVEY 设新目录，复算 python Tools/Assessment06/inhand_steps.py <目录> --only CylinderRotationY。新增 Y 轴逐步断言，记录首个顶点、平面、碰撞体或碰撞禁用异常。
- repair1410/tableY8/targeted.csv 共 1149 步，最小顶点间距 0.131846 mm，最低桌面间距 0.030771 mm，有限桌面重叠和忽略均 0 步。31 条计分无冲突，峰值 0.028327 rad。旋转和稳定期 120 条记录绑定代次 2、掩码 7、腕平移 0，第 1131 步主动释放。截图为大圆柱端面三指接触，非手持小圆柱。未测整张皮肤三角面，保留重力补偿。X 轴动作断言通过仍不能排除穿入。
- 另复算 sync-1339/mesh2 与 repair1410/matrixFinal 的 SlipDropRecovery.steps.csv，1051 步中 owned 与 bound 不符由 16 步降到 0。无辅助圆柱矩阵沿用上次模拟结果，本轮未重跑。
