# 双手操作 R2 · 2026-12-18
基于 repair/rc-desktop 67ba4f3d，在 PhysicalGraspLab.unity 中运行 BilateralTaskMenu。保留侧柄、手动输入和掌内任务。按俯视逆时针计圈，瓶身或有效连接的侧柄由左手稳定，右手持盖。保留物权和接触支撑，8 mm 偏心、4 mm 轴向、3 圈及 40 mm 提起条件均未放宽。练习倒奶与正式倒奶分开。

## Unity 2022.3.62f3c1 软件证据
- 基线 dBaseEdit 36/36、dBasePlay 19/19。移植 bR2Edit 37/37、bR2Play 18/19。方向改变后原腕目标超限。bArcPlay 未能从侧面接近，bReachPlay 到 2.72482 圈。dLowEdit 38/38 含交换手别反例，dLowPlay 满三圈后腕部回转超限。改输入为高位转腕、分次换握及解锁后竖直上提。未修改骨骼限位或给道具设位。候选结果由上述未变路径与专项复测组成，未重新跑一遍全套。
- dLiftPlay 在并发构建时第 4807 步左手失去 612，三指 Stay，Host 决策年龄 252.91 ms。dIsolatedPlay 1/1，同一输入 3.00071 圈，第 14146 步完成，上提 48.7 mm，左手决策最大 27.28 ms。保留 250 ms 路由时效。并发时的可靠性仍待查。
- 其余四项来自 bR2Play 软件输入。倒奶 264 mL、洒出 0，第 2198 步完成。切片第 931、1186、1436 步。套笔第 1539 步。托盘第 625 步。接触与物理脚本 P95 分别为 25.33、20.43、18.21、22.16 ms，拧盖独立运行 22.53 ms。非整帧或真机性能。
- Open3D 离线核对 18 个截面，490 个逐指样本均可匹配。手间双向边检测未见交叉。手和物体表面存在交叉，倒奶左手与壶最深记录 1.73 mm。网格边命中次数不能当作穿透深度或独立事件，抽帧不能证明全程无穿模。
- 本地保留 desktop-decision.json、mesh-audit.json 和原始轨迹。可选 NEURALIFE_HOI_QA 指向已有 Open3D 0.19 离线目录，运行 Tools/hoi_reference.py 后再运行 Tools/hoi_metrics.py、Tools/hoi_task_events.py，参数为会话目录。Tools/test_hoi_recorder.py 三项通过。仅相同手动时钟计算决策年龄。
