# GLM-H09-151 — 抓握实验室几何与接触目标（P2-ISOLATED-CAPABILITY）

- 任务：`GLM-H09-151`（H09 / P1，owner: glm）；基线 `agent/glm-h09-151` @ `ab60ab5`
- 路由：`new-provider/glm-5.3-flash` max，零成本
- Worktree：`C:/Users/Ait/Desktop/Neuralife-worktrees/VH72-dev-20261130/glm-h09-151`（独立、干净）

## 实现

`GraspLabGeometry`（Runtime/Diagnostics，纯静态）：三种规格化道具（球 r=0.03 m、圆柱 r=0.02 m×h=0.08 m、块 0.04×0.02×0.06 m）的 34 个**物体局部**接触目标，覆盖 4 种抓握可供性（pinch/tripod/lateral/power）。每条记录 `shape_id/affordance_id/role_id/point_m[3]/normal_unit[3]`。`TryGetTarget` �确键查找；`Validate` 类型化拒绝（DUPLICATE_ID/ABSENT_ROLE/NON_FINITE/NORMAL_NOT_UNIT/OFF_SURFACE/NORMAL_NOT_OUTWARD/UNKNOWN_SHAPE）；`ExportTargets` 写确定性版本化 JSON（`grasp-lab-targets/v1`，米/单位向量，不静默换算）。`GraspLabFixture` 记录并还原道具姿态（Reset）。`GraspLabSceneBuilder`（Editor）程序化建场景：未缩放根帧 + 缩放网格子体（目标点保持米制语义）、可见目标球与法线箭头标记、桌面，保存 `GraspLab.unity` 并导出 `targets.json`。

## 结果

- 定向 EditMode `Neuralife.VirtualHand.Tests.GraspLabGeometryTests` **17/17 PASS**，退出码 0（`evidence/GLM-H09-151/targeted.xml`；命令与日志见 `unity-targeted.log` 头部 COMMAND LINE ARGUMENTS）。
- 场景经 `-executeMethod GraspLabSceneBuilder.BuildScene` 生成，退出码 0（`unity-scenebuild.log`）；`targets.json` schema/target_count=34/实际 34 一致，JSON 可解析。
- 独立解析几何验证（测试内重算，不调用实现侧 Validate）：球面残差≤0.5 mm、柱面/帽面、盒面残差与外向法线全部通过；法线 ‖n‖−1≤1e-4。
- 变换不变性：根位移+旋转（Euler 37/111/−63）后局部点/法线往返恢复 ≤1e-6/1e-5，导出字节级一致；重复导出字节级一致。
- 边界：重复键、缺 role、离面点、零/内翻法线、NaN、未知形状均被类型化拒绝。

## 局限

目标点为**人工授权的夹具数据**，非抓握分类、非实测手接触或力证据；场景仅_stock collider_的诊断用途；验证全部离线合成（Unity EditMode + 场景构建），无真机/人体声明。分组回归按规格推迟至集成检查点。

## Commit

单一本地提交（`git log` 首行，含实现、测试、场景、.meta 与证据）。回滚：revert 该孤立提交，不影响其他 worktree。
