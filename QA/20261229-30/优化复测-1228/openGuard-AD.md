# 切片与拧盖 · 松手接触回归

Opt · optimization/hands-unified-1228 · Unity 2022.3.62f3c1 · PhysicalGraspLab · Win64 PlayMode。均为桌面预设。真人待手测，真实设备 BLOCKED。

从确有物权到主动松手的第一个无物权步开始，连续核对 12 个物理步。每步先读取授权蒙皮与物体的有符号间隙，再对同一蒙皮按 PhysX 解算后的物体姿态复算。正值为分离，负值为穿入。物体 607 是瓶盖，603 是土豆，605 是刀柄。两个时点按同一步配对，不累计为独立样本。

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

同一试次的刀柄、土豆共用任务级计时和 GC0。p95 为同一步手臂控制与手动抓握时间之和，不覆盖整个渲染或引擎物理解算。GC0 为该预设区间进程的第 0 代回收次数。各轮 NUnit 随机种子见明细，输入来自同一预设，种子没有锁定。

## 复核范围

[openGuard-AD-window.csv](openGuard-AD-window.csv) · [openGuard-AD-cost.csv](openGuard-AD-cost.csv) · [openGuard-AD-peak.csv](openGuard-AD-peak.csv)

完整任务的持物期、接近及重新换握可能仍有负间隙。松手窗口通过只覆盖对应物体的离散蒙皮点与任务几何面，不代表连续时间、任意视角、全部附属网格或真手已通过。对照保留第一版单次求解和零穿透断言捕捉的失败。

## Unity 原相机截图

openGuardBase · [CutPotato-603-1541](openGuardBase-hands/CutPotato-603-1541.png) · [CutPotato-603-1546](openGuardBase-hands/CutPotato-603-1546.png) · [CutPotato-605-1531](openGuardBase-hands/CutPotato-605-1531.png) · [CutPotato-605-1536](openGuardBase-hands/CutPotato-605-1536.png) · [UnscrewLid-607-626](openGuardBase-hands/UnscrewLid-607-626.png) · [UnscrewLid-607-631](openGuardBase-hands/UnscrewLid-607-631.png)

openGuardD · [CutPotato-603-1541](openGuardD-hands/CutPotato-603-1541.png) · [CutPotato-603-1546](openGuardD-hands/CutPotato-603-1546.png) · [CutPotato-605-1531](openGuardD-hands/CutPotato-605-1531.png) · [CutPotato-605-1536](openGuardD-hands/CutPotato-605-1536.png) · [UnscrewLid-607-626](openGuardD-hands/UnscrewLid-607-626.png) · [UnscrewLid-607-631](openGuardD-hands/UnscrewLid-607-631.png)

