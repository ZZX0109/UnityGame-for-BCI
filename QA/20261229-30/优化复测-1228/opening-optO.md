# 切片与拧盖 · 松手接触回归

Opt · optimization/hands-unified-1228 · Unity 2022.3.62f3c1 · PhysicalGraspLab · Win64 PlayMode。均为桌面预设。真人待手测，真实设备 BLOCKED。

从确有物权到主动松手的第一个无物权步开始，连续核对 12 个物理步。每步先读取授权蒙皮与物体的有符号间隙，再对同一蒙皮按 PhysX 解算后的物体姿态复算。正值为分离，负值为穿入。物体 607 是瓶盖，603 是土豆，605 是刀柄。两个时点按同一步配对，不累计为独立样本。

## 松手后是否仍穿模

固定开手窗口为每次 12 步。表内数字为解算后进入物体的步数与最小间隙。每列按实际运行单列，专项与统一顺序的初态不同。末列复测时开发树的跟踪源码差异为空。

| 物体 | 修复前专项 Base | 修复后同序专项 D | 最新统一组 optO |
|---|---:|---:|---:|
| 瓶盖 | 147/588，−1.5061 mm | 0/588，+0.2492 mm | 0/588，+0.2492 mm |
| 土豆 | 4/12，−1.4026 mm | 0/12，+0.9536 mm | 0/12，+1.2251 mm |
| 刀柄 | 0/12，+2.0422 mm | 0/12，+2.0422 mm | 0/12，+2.0463 mm |

第 1841 帧是一个保留的反例。[第二版失败](openGuardC.xml) 时任务满足三圈，但解算前最小间隙为正、解算后有 2 步为负。零穿透断言捕获了 0.0212 mm 的残差。8e844b99 使用实际握持记录的关节偏移，复测保留同一断言。3e28b6f9 对远处的刀柄和切面蒙皮分块做提前排除，保留碰撞、重力与物权判定。

最新版拧盖上提 46.2 mm，切片 3 片。持有阶段瓶盖、瓶身、土豆、刀柄仍分别出现 0.9003、0.8087、0.5567、0.7866 mm 的瞬时穿入。原相机中盖缘部分遮挡，末端余指姿势和腕部接缝仍待人工复核。未更换原场景或输入。

## 性能与复测方法

- 同一台机器的 [刀柄扫描前](toolGapA.log) 和 [后](toolGapB.log) 512 次查询耗时 155.490→41.751 ms。土豆凸体 512 次查询从 [116.356](toolHullA.log) 降至 [10.034 ms](toolHullB.log)。各使用 8193 个固定测试点。旧日志的线程分配字节数在本机未经有效校准，不能用于判断 GC。各组按固定输入复核判定，另有正间隙、边界、空域、薄壁和末块对照。
- 切片专项 E、单改刀柄、两项合用的 p95 为 31.368、33.344、30.663 ms。[统一顺序](adlcost-MNO.csv) optN→optO 切片 p95 25.927→26.815 ms，最慢一步 71.492→55.051 ms。没有稳定达到 20 ms。分项查询提速不能直接换算成整段的帧率提升。
- 在工作区根目录以新运行编号串行调用 `powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\优化复测-1228\run.ps1 LocalRecheck1 'AdlPresetChecks.A1_Lid;AdlPresetChecks.C_Cut'`。需要截图时先在当前 PowerShell 设置 `$env:NL_ADL_CAPTURE='1'`。同一工程已有 Unity 进程时脚本会拒绝启动。切片重复及中断使用 `AdlPresetChecks.C_Cut;AdlPresetChecks.AbortCut;AdlPresetChecks.AbortLid;UpperLimbHandChainRoutePlayModeTests.PadProbesMatchFullRigOnBothHands`。几何组使用 `HoiGeometryTests` 和末尾参数 `EditMode`。

## GC.Alloc 校准复验

124675ac 只更新 EditMode 测试。每组在当前线程主动分配 65536 字节，两个记录器都各捕获 1 次，另查容量未满。下表中每类查询 512 次，线程事件仅覆盖计时循环，不代表整帧内存使用。每轮几何测试均为 10/10，刀柄累加值相同。

| 运行 | 刀柄耗时 ms | 凸体耗时 ms | 查询循环分配事件 |
|---|---:|---:|---:|
| [旧算法基线](toolAllocBase.log) · [差异](toolAllocBase.patch) | 150.168 | 123.064 | 0 / 0 |
| [优化 A](toolAllocA.log) · [差异](toolAllocA.patch) | 41.110 | 12.748 | 0 / 0 |
| [优化 B](toolAllocB.log) · [已提交版本 10/10](toolAllocB.xml) | 45.661 | 11.818 | 0 / 0 |

## 每组原始运行

| 版本与报告 | 物体 | 松手次数 | 物理步 | 解算前负间隙 | 解算后负间隙 | 解算前最小值 mm | 解算后最小值 mm | 持有意图下丢失 | 臂和手动步 p95 ms | GC0 |
|---|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| [openGuardA 2/2](openGuardA.xml) [08c3dcdd](openGuardA.base) [差异](openGuardA.patch) [日志](openGuardA.log) | 盖 | 49 | 588 | 147 | 未测 | -1.2381 | 未测 | 0 | 21.052 | 7 |
| [openGuardA 2/2](openGuardA.xml) [08c3dcdd](openGuardA.base) [差异](openGuardA.patch) [日志](openGuardA.log) | 土豆 | 1 | 12 | 4 | 未测 | -1.4026 | 未测 | 0 | 32.762 | 2 |
| [openGuardA 2/2](openGuardA.xml) [08c3dcdd](openGuardA.base) [差异](openGuardA.patch) [日志](openGuardA.log) | 刀柄 | 1 | 12 | 0 | 未测 | 1.5173 | 未测 | 0 | 32.762 | 2 |
| [openGuardBase 2/2](openGuardBase.xml) [08c3dcdd](openGuardBase.base) [差异](openGuardBase.patch) [日志](openGuardBase.log) | 盖 | 49 | 588 | 147 | 147 | -1.2381 | -1.5061 | 0 | 21.326 | 7 |
| [openGuardBase 2/2](openGuardBase.xml) [08c3dcdd](openGuardBase.base) [差异](openGuardBase.patch) [日志](openGuardBase.log) | 土豆 | 1 | 12 | 4 | 4 | -1.4026 | -1.4026 | 0 | 32.666 | 2 |
| [openGuardBase 2/2](openGuardBase.xml) [08c3dcdd](openGuardBase.base) [差异](openGuardBase.patch) [日志](openGuardBase.log) | 刀柄 | 1 | 12 | 0 | 0 | 1.5173 | 2.0422 | 0 | 32.666 | 2 |
| [openGuardB 2/2](openGuardB.xml) [123f357a](openGuardB.base) [差异](openGuardB.patch) [日志](openGuardB.log) | 盖 | 49 | 588 | 16 | 40 | -0.3181 | -0.4721 | 0 | 20.686 | 7 |
| [openGuardB 2/2](openGuardB.xml) [123f357a](openGuardB.base) [差异](openGuardB.patch) [日志](openGuardB.log) | 土豆 | 1 | 12 | 0 | 0 | 1.1702 | 0.9536 | 0 | 32.824 | 2 |
| [openGuardB 2/2](openGuardB.xml) [123f357a](openGuardB.base) [差异](openGuardB.patch) [日志](openGuardB.log) | 刀柄 | 1 | 12 | 0 | 0 | 1.5173 | 2.0422 | 0 | 32.824 | 2 |
| [openGuardC 1/2](openGuardC.xml) [123f357a](openGuardC.base) [差异](openGuardC.patch) [日志](openGuardC.log) | 盖 | 49 | 588 | 0 | 2 | 0.9205 | -0.0212 | 0 | 21.234 | 7 |
| [openGuardC 1/2](openGuardC.xml) [123f357a](openGuardC.base) [差异](openGuardC.patch) [日志](openGuardC.log) | 土豆 | 1 | 12 | 0 | 0 | 1.1702 | 0.9536 | 0 | 31.109 | 2 |
| [openGuardC 1/2](openGuardC.xml) [123f357a](openGuardC.base) [差异](openGuardC.patch) [日志](openGuardC.log) | 刀柄 | 1 | 12 | 0 | 0 | 1.5173 | 2.0422 | 0 | 31.109 | 2 |
| [openGuardD 2/2](openGuardD.xml) [ea2d2d10](openGuardD.base) [差异](openGuardD.patch) [日志](openGuardD.log) | 盖 | 49 | 588 | 0 | 0 | 1.1129 | 0.2492 | 0 | 21.360 | 7 |
| [openGuardD 2/2](openGuardD.xml) [ea2d2d10](openGuardD.base) [差异](openGuardD.patch) [日志](openGuardD.log) | 土豆 | 1 | 12 | 0 | 0 | 1.1702 | 0.9536 | 0 | 32.640 | 2 |
| [openGuardD 2/2](openGuardD.xml) [ea2d2d10](openGuardD.base) [差异](openGuardD.patch) [日志](openGuardD.log) | 刀柄 | 1 | 12 | 0 | 0 | 1.5173 | 2.0422 | 0 | 32.640 | 2 |
| [openGuardE 4/4](openGuardE.xml) [8e844b99](openGuardE.base) 无源码差异 [日志](openGuardE.log) | 土豆 | 1 | 12 | 0 | 0 | 1.1702 | 0.9536 | 0 | 31.368 | 2 |
| [openGuardE 4/4](openGuardE.xml) [8e844b99](openGuardE.base) 无源码差异 [日志](openGuardE.log) | 刀柄 | 1 | 12 | 0 | 0 | 1.5173 | 2.0422 | 0 | 31.368 | 2 |
| [optN-coreNext 121/122](optN-coreNext.xml) [8e844b99](optN-coreNext.base) 无源码差异 [日志](optN-coreNext.log) | 盖 | 49 | 588 | 0 | 0 | 1.1129 | 0.2492 | 0 | 21.388 | 7 |
| [optN-coreNext 121/122](optN-coreNext.xml) [8e844b99](optN-coreNext.base) 无源码差异 [日志](optN-coreNext.log) | 土豆 | 1 | 12 | 0 | 0 | 1.3237 | 1.2251 | 0 | 25.927 | 2 |
| [optN-coreNext 121/122](optN-coreNext.xml) [8e844b99](optN-coreNext.base) 无源码差异 [日志](optN-coreNext.log) | 刀柄 | 1 | 12 | 0 | 0 | 1.6038 | 2.0463 | 0 | 25.927 | 2 |
| [toolGapC 4/4](toolGapC.xml) [8e844b99](toolGapC.base) [差异](toolGapC.patch) [日志](toolGapC.log) | 土豆 | 1 | 12 | 0 | 0 | 1.1702 | 0.9536 | 0 | 33.344 | 2 |
| [toolGapC 4/4](toolGapC.xml) [8e844b99](toolGapC.base) [差异](toolGapC.patch) [日志](toolGapC.log) | 刀柄 | 1 | 12 | 0 | 0 | 1.5173 | 2.0422 | 0 | 33.344 | 2 |
| [toolHullC 4/4](toolHullC.xml) [8e844b99](toolHullC.base) [差异](toolHullC.patch) [日志](toolHullC.log) | 土豆 | 1 | 12 | 0 | 0 | 1.1702 | 0.9536 | 0 | 30.663 | 2 |
| [toolHullC 4/4](toolHullC.xml) [8e844b99](toolHullC.base) [差异](toolHullC.patch) [日志](toolHullC.log) | 刀柄 | 1 | 12 | 0 | 0 | 1.5173 | 2.0422 | 0 | 30.663 | 2 |
| [optO-coreNext 121/122](optO-coreNext.xml) [3e28b6f9](optO-coreNext.base) 无源码差异 [日志](optO-coreNext.log) | 盖 | 49 | 588 | 0 | 0 | 1.1129 | 0.2492 | 0 | 21.248 | 7 |
| [optO-coreNext 121/122](optO-coreNext.xml) [3e28b6f9](optO-coreNext.base) 无源码差异 [日志](optO-coreNext.log) | 土豆 | 1 | 12 | 0 | 0 | 1.3237 | 1.2251 | 0 | 26.815 | 2 |
| [optO-coreNext 121/122](optO-coreNext.xml) [3e28b6f9](optO-coreNext.base) 无源码差异 [日志](optO-coreNext.log) | 刀柄 | 1 | 12 | 0 | 0 | 1.6038 | 2.0463 | 0 | 26.815 | 2 |

同一试次的刀柄、土豆共用任务级计时和 GC0。p95 为同一步手臂控制与手动抓握时间之和，不覆盖整个渲染或引擎物理解算。GC0 为该预设区间进程的第 0 代回收次数。各轮 NUnit 随机种子见明细，输入来自同一预设，种子没有锁定。

## 复核范围

[opening-optO-window.csv](opening-optO-window.csv) · [opening-optO-cost.csv](opening-optO-cost.csv) · [opening-optO-peak.csv](opening-optO-peak.csv)

完整任务的持物期、接近及重新换握可能仍有负间隙。松手窗口通过只覆盖对应物体的离散蒙皮点与任务几何面，不代表连续时间、任意视角、全部附属网格或真手已通过。对照保留第一版单次求解和零穿透断言捕捉的失败。

## Unity 原相机截图

openGuardBase · [CutPotato-603-1541](openGuardBase-hands/CutPotato-603-1541.png) · [CutPotato-603-1546](openGuardBase-hands/CutPotato-603-1546.png) · [CutPotato-605-1531](openGuardBase-hands/CutPotato-605-1531.png) · [CutPotato-605-1536](openGuardBase-hands/CutPotato-605-1536.png) · [UnscrewLid-607-626](openGuardBase-hands/UnscrewLid-607-626.png) · [UnscrewLid-607-631](openGuardBase-hands/UnscrewLid-607-631.png)

openGuardD · [CutPotato-603-1541](openGuardD-hands/CutPotato-603-1541.png) · [CutPotato-603-1546](openGuardD-hands/CutPotato-603-1546.png) · [CutPotato-605-1531](openGuardD-hands/CutPotato-605-1531.png) · [CutPotato-605-1536](openGuardD-hands/CutPotato-605-1536.png) · [UnscrewLid-607-626](openGuardD-hands/UnscrewLid-607-626.png) · [UnscrewLid-607-631](openGuardD-hands/UnscrewLid-607-631.png)

