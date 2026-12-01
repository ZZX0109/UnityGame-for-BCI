# GLM-H06-102 — 肩肘腕固定段长、肘极向量及可达范围（LONG-TERM-V112-102）

- 任务：`GLM-H06-102`（H06 / P0，owner: glm）；基线 `agent/glm-h06-102` @ `ab60ab5`（新增 worktree，PLANNED-FREEZE 模板按步骤 1 勘源码后自行冻结设计）
- 路由：`new-provider/glm-5.3-flash` max，零成本
- Worktree：`C:/Users/Ait/Desktop/Neuralife-worktrees/VH72-dev-20261130/glm-h06-102`（独立、干净）

## 实现

`Scripts/H06/ArmReachGeometry.cs` 两个纯类型：

1. **`ArmReachProfile`**：单手肩肘腕固定段长档案（上臂/下臂米制段长 + 手别）。`IsValid` 类型化门——有限、严格正、双侧枚举精确、上下臂比 0.25–4（解剖合理性软界，防换位/转置输入）。
2. **`ArmReachGeometry`**：
   - `ElbowPoleVectorBodySpace`：解析肘极向量——垂直于肩→目标方向的单位向量，在体空间 +Z 前向张成平面内，**整体取反**保证左臂 −X / 右臂 +X 外向弯（逐分量翻转破坏垂直性，测试钉死）；方向∥前向时回退体上轴；退化输入返回零向量。
   - `MinimumReachMeters` / `MaximumReachMeters`：可达集是**环带** [|u−l|, u+l]——不是肩腕直线距离标量。
   - `IsWithinReach`：肩→目标距离对环带分类（BelowMinimum / WithinReach / AboveMaximum），输出带分母的显式 min/max/实测距离。
   - `SampleReachablePoses`：肩周中带确定性采样（2..N 个方位角），供与生产求解器交叉验证。

## 结果

- 定向 EditMode `Neuralife.VirtualHand.Tests.ArmReachGeometryTests` **9/9 PASS**，退出码 0（`evidence/GLM-H06-102/targeted.xml`；命令见 `unity-targeted.log` 头部）。
- 多姿态对照：24 方位中带采样全部经生产 `SeatedArmSolver.TrySolve` 验证为 `Reachable`（不钳制）；环带外 0.60 m 样本解析分类 AboveMaximum 且求解器同帧 `ClampedTooFar`——两套实现零分歧。
- 环带语义：0.02 m（内洞）拒、0.20 m 与 0.30 m（带内）收、0.58 m（外）拒；等段长内洞收敛 0。
- 极向量：单位范数、⊥肩→目标（dot≤1e-4）、左/右外向符号、确定性（同输入同输出）、退化输入零向量。

## 迭代（诚实披露）

4 轮：CS0019（struct 与 null 比较，删除该检查——struct 参数不可能为 null）→ CS1503（`SampleReachablePoses` 返回 int 被 `Assert.IsTrue` 消费，改显式 int 断言）→ 6/9 失败：极向量逐分量翻转破坏垂直性（真缺陷，改整体取反）+ 2 处测试断言自身逻辑写反 → 终轮 9/9。另有 2 次运行因 Unity 实例挂起（日志 Shutdown 但进程残留）被清理后确认 XML 已产出。

## 局限

纯解析几何验证（固定段长假设、体空间、无人体测量数据）；profile 比值界 0.25–4 为软合理性界而非解剖学断言；visual 项不适用（无可见几何渲染，headless batchmode）；未改动 `SeatedArmSolver`/`SeatedArmPreview` 既有行为（preserve 契约）。

## Commit

单一本地提交（`git log` 首行，含实现 + 测试 + 证据）。回滚：revert 该孤立提交。
