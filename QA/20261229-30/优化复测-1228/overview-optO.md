# Neuralife 软件回归导航 · optO

Opt · optimization/hands-unified-1228 · 3e28b6f9c3e0159a0221a684f0fd7edccbafa731

本页汇总各模块最近一批有代表性的实测。各行版本可能不同，基准提交旁的差异链接给出运行时跟踪源码补丁。各套测试有重叠，不累计通过总数。真人操作留待手测，实体设备验证均为 BLOCKED。

[松手窗口逐项对照及 Unity 截图](opening-optO.md) · [最终增量包](Neuralife-c2e3df27-124675ac.bundle) · [402 份运行记录](run-index-124675ac.csv) · [72 个本地提交](local-commits-124675ac.csv) · [文件清单](local-files-124675ac.csv)

产品回归提交为 3e28b6f9。其后本地 124675ac 仅修正 EditMode 分配统计，新增显式分配阳性对照，[几何组 10/10](toolAllocB.xml)。两个增量包都需要原始 c2e3df27 历史，均在 Unified-Next 上验证。最新包 SHA-256 为 `47BB5FEFA33708907CD86C7DB95DB6B872D1DB5952E8B411B522F1D602D8B42D`。

## 统一工程原清单

[原清单逐例对照](optO-paired.csv) 122/128 → 127/128，原通过转为未通过 0，同种子 0/128。按用例名配对，不能视为逐帧相同输入。

[optO-coreNext 121/122](optO-coreNext.xml) [3e28b6f9](optO-coreNext.base)、[optO-armproxy 8/8](optO-armproxy.xml) [3e28b6f9](optO-armproxy.base)、[optO-extraNext 12/12](optO-extraNext.xml) [3e28b6f9](optO-extraNext.base)

未通过项包括 Neuralife.G2.Play.HandSyncPlay.WrapEvidence

## 分模块证据

| 模块 | Unity 报告和源码版本 | 量化结果与限制 |
|---|---|---|
| 握拳及单指 | [closeA 4/4](closeA.xml) [06e34d15](closeA.base) [差异](closeA.patch)、[handMeasureF 6/6](handMeasureF.xml) [692c6bdd](handMeasureF.base) | 末节至掌面最大间隙约 41.23 → 5.35 mm，82 个采样姿态未见跨组交叉。动态动作另查。 |
| 桌面与交接 | [exchangeTable 15/18](exchangeTable.xml) [c2e3df27](exchangeTable.base) [差异](exchangeTable.patch)、[exchangeOptI 18/18](exchangeOptI.xml) [01cc97dc](exchangeOptI.base) [差异](exchangeOptI.patch)、[exchangeOptJ 18/18](exchangeOptJ.xml) [6b7dfaf7](exchangeOptJ.base)、[rimEnergy 7/7](rimEnergy.xml) [01cc97dc](rimEnergy.base) [差异](rimEnergy.patch) | 球块柱双向各交接一次，双持 0。右递柱释放后位移约 901 → 87 mm，曾滚落。 |
| 掌内操作 | [handMeasureF 6/6](handMeasureF.xml) [692c6bdd](handMeasureF.base)、[rollU 10/10](rollU.xml) [3da7a61a](rollU.base) | 转柱 X 与换指各从零持有增至 139、155 条唯一持有记录。补偿预设单列。 |
| 自然重力翻骰与调笔 | [dieBQ 14/15](dieBQ.xml) [6b7dfaf7](dieBQ.base)、[dieBT 1/1](dieBT.xml) [6b7dfaf7](dieBT.base) [差异](dieBT.patch)、[dieBU 20/20](dieBU.xml) [6b7dfaf7](dieBU.base) [差异](dieBU.patch)、[dieBV 20/20](dieBV.xml) [2f28f596](dieBV.base)、[dieBW 20/20](dieBW.xml) [77d4e623](dieBW.base) | 翻骰 81.04° → 连续四次 90.56°，稳定 8 步。调笔 32.20 mm。右手按记录精度未见跨组穿透，翻骰 1269 帧、调笔 641 帧，腕部接缝仍可见。 |
| 托盘与帧率 | [trayTimingB 0/3](trayTimingB.xml) [4de021c2](trayTimingB.base) [差异](trayTimingB.patch)、[trayNegative 0/1](trayNegative.xml) [4de021c2](trayNegative.base) [差异](trayNegative.patch)、[trayTimingG 4/4](trayTimingG.xml) [4de021c2](trayTimingG.base) [差异](trayTimingG.patch) | 在未去重时捕获渲染改写，修正后 32780 次无改写。统一组托盘推进帧峰值约 102 → 31 ms。变化受帧率影响。 |
| 瓶身与拧盖 | [bottleProfileB 7/8](bottleProfileB.xml) [2f28f596](bottleProfileB.base) [差异](bottleProfileB.patch)、[bottleProfileD 8/8](bottleProfileD.xml) [2f28f596](bottleProfileD.base) [差异](bottleProfileD.patch)、[bottleLidA 2/2](bottleLidA.xml) [2f28f596](bottleLidA.base) [差异](bottleLidA.patch) | 原标量试验差异保留。4096 点精确一致，历史推进帧峰值 102.1 → 40.2 ms。下行单列松手阶段。 |
| 开手复测 | [openGuardBase 2/2](openGuardBase.xml) [08c3dcdd](openGuardBase.base) [差异](openGuardBase.patch)、[openGuardB 2/2](openGuardB.xml) [123f357a](openGuardB.base) [差异](openGuardB.patch)、[openGuardC 1/2](openGuardC.xml) [123f357a](openGuardC.base) [差异](openGuardC.patch)、[openGuardD 2/2](openGuardD.xml) [ea2d2d10](openGuardD.base) [差异](openGuardD.patch)、[openGuardE 4/4](openGuardE.xml) [8e844b99](openGuardE.base) | 同序 49 次松盖解算后 147→0/588 步穿入，松土豆 4→0/12 步，刀柄 0/12 步。持有期仍有局部穿入。 |
| 切片几何 | [toolGapA 9/9](toolGapA.xml) [8e844b99](toolGapA.base) [差异](toolGapA.patch)、[toolGapB 9/9](toolGapB.xml) [8e844b99](toolGapB.base) [差异](toolGapB.patch)、[toolGapC 4/4](toolGapC.xml) [8e844b99](toolGapC.base) [差异](toolGapC.patch)、[toolHullA 10/10](toolHullA.xml) [8e844b99](toolHullA.base) [差异](toolHullA.patch)、[toolHullB 10/10](toolHullB.xml) [8e844b99](toolHullB.base) [差异](toolHullB.patch)、[toolHullC 4/4](toolHullC.xml) [8e844b99](toolHullC.base) [差异](toolHullC.patch) | 512 次查询，刀柄 155.49→41.75 ms，土豆凸体 116.36→10.03 ms。切片同序 p95 31.37→33.34→30.66 ms，时间波动待查。 |
| 裸手失追 | [lossA 2/7](lossA.xml) [050a0c62](lossA.base) [差异](lossA.patch)、[lossC 81/81](lossC.xml) [050a0c62](lossC.base) [差异](lossC.patch) | 帧间失追与恢复分代。扩展组与原组数量不同，PICO 遮挡需真机。 |
| 键盘、九键、钢琴 | [keyPerfB 15/15](keyPerfB.xml) [fec34d0f](keyPerfB.base) [差异](keyPerfB.patch)、[keysB 4/4](keysB.xml) [fec34d0f](keysB.base) [差异](keysB.patch) | 98304 次键面查询 120.20 → 16.04 ms。手腕截断待复核。 |
| 手套与三手映射 | [syncD 18/18](syncD.xml) [cbab3b5d](syncD.base) [差异](syncD.patch)、[syncE 5/5](syncE.xml) [cbab3b5d](syncE.base) [差异](syncE.patch) | 仿真 53248 个映射量一致，代理手套无真实压力读回。 |
| 七轴臂 | [reachB 17/17](reachB.xml) [b55cfdf3](reachB.base) [差异](reachB.patch) | 固定基座搬运自由手 5/5，虚拟臂 1/5。不可达预检通过不代表搬运成功。 |
| 步态 | [stanceB2 2/2](stanceB2.xml) [0c810562](stanceB2.base) [差异](stanceB2.patch) | 两人体支撑滑移 11.699 → 最高 0.00029 mm，停步过渡待体验。 |
| 轮椅 | [chairC 14/20](chairC.xml) [1e441a18](chairC.base)、[chairF 50/50](chairF.xml) [1e441a18](chairF.base) | 四分之一圆终点误差 0.002744 → 0.000084 mm，操纵杆与拇指间隙待核。 |
| 眼动 | [eyeM 48/49](eyeM.xml) [5a57ef98](eyeM.base) [差异](eyeM.patch) | 眼动子集 31/31，组合中左递柱失败。无真实个体校准结论。 |
| 信号与历史预测 | [signalB 151/151](signalB.xml) [4dc77a74](signalB.base) [差异](signalB.patch)、[predA 7/8](predA.xml) [dda04eab](predA.base)、[r2B 2/2](r2B.xml) [8685672a](r2B.base) | 预测回放 72/72 应用，R2 需指定本地输入目录。MI 留出 19/36。 |
| 评估与共享控制 | [assessBadB 10/10](assessBadB.xml) [8685672a](assessBadB.base) [差异](assessBadB.patch)、[r56C 160/160](r56C.xml) [835599a4](r56C.base) [差异](r56C.patch) | 异常输入拒绝和撤回助力按软件夹具复核。 |
| R4–R6 | [rehabA 29/34](rehabA.xml) [75c9f83c](rehabA.base)、[rehabC 34/34](rehabC.xml) [2939a2c6](rehabC.base) [差异](rehabC.patch) | R4 杯壁仍有短时穿入，R5 使用软件夹具，R6 仅仿真。 |

[双手递球轨迹](optO-trials.csv) · [六向交接](exchangeOptJ-trials.csv) · [翻骰终态](die-BQBW.csv) · [42 次软件评估](assess42.csv) · [圆柱释放](roll-HJ.csv) · [日常任务物理步耗时](adlcost-MNO.csv) · [分时进度和风险](../Neuralife_算法优化_STATUS.md)

[测试及补丁索引](run-index-3e28b6f9.csv) · [本地提交](local-commits-3e28b6f9.csv) · [变更文件](local-files-3e28b6f9.csv) · [双向递球物理步和渲染](perf-ABCDEFGHIJKLMNO.csv) · [人工测试入口](../Neuralife_ManualQA/人工测试索引.md)

## 复核与恢复

最新工作树为 Opt，基准 Unified-Next 保持 c2e3df27。实际交互验收仍由用户进行。一次未通过的详细手模型测试见 [核心报告](optO-coreNext.xml)，[详细模型隔离测试](modelA.xml) 单独统计。

[逐次释放对照、截图与性能](opening-optO.md) · [整段峰值及手别](opening-optO-peak.csv) · [解算前后窗口](opening-optO-window.csv)。测试使用同一任务输入和场景，日志记录实际随机种子。确认差异从 08c3dcdd 至 123f357a、ea2d2d10 至 8e844b99、8e844b99 至 3e28b6f9 分别与 openGuardBase、openGuardD、toolHullC 的跟踪源码补丁逐字节一致。

GitHub 开发分支核对时为 08c3dcdd，本轮五次本地提交均未推送。保持原统一工程、独立工作树、Windows 成品与主分支。

[本地 Git 增量包](Neuralife-c2e3df27-3e28b6f9.bundle) 包含从 c2e3df27 到 3e28b6f9 的 71 个分支提交。需要基准历史，未收录本机工作区未提交设置、模型缓存和产生的运行证据。已在 Unified-Next 上执行 git bundle verify。

在包含基准历史的本地副本中，若需要恢复到独立新分支，可从工作区根目录使用以下命令。已有 Opt 可直接使用，无需恢复。

~~~powershell
$bundle = (Resolve-Path '优化复测-1228/Neuralife-c2e3df27-3e28b6f9.bundle').Path
git -C Opt bundle verify $bundle
git -C Opt fetch --no-tags $bundle refs/heads/optimization/hands-unified-1228:refs/heads/restore/neuralife-3e28b6f9
git -C Opt rev-parse restore/neuralife-3e28b6f9
~~~
