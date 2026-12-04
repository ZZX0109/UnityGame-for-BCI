# GLM-H06-110 交付报告：R20 双腕分侧 DemoController

## 交付内容

### 1. 双腕分侧状态（spec 主体）
`NeuralifeDemoController.cs`：共享单腕状态改为 per-side 数组
（`_wristPositions[2]` / `_wristRotations[2]` / `_wristSetPerSide[2]`），
左右手腕姿态互不覆盖：

- `SubmitWrist` 按 `DemoHand` 写入对应槽位（Left=0, Right=1）。
- `ClearModeState` 同时清空两侧，防模式残留。
- `StreamHeldPose` 按侧取腕位（`hasWrist` 按侧判定）。
- HUD 逐侧显示腕部滑杆，新增 "Apply <hand> wrist pose" 按钮。
- `SavePose`/`RestorePose` 携带分侧腕位；恢复时只回放设置过腕位的一侧。

新增 2 条 PlayMode 测试（R20DemoIntegrationPlayModeTests）：
- `SideSpecificWrist_SubmitsIndependentlyAndStreams`
- `SaveRestore_KeepsSideSpecificWrist`

### 2. 顺带修复的三个既有阻断缺陷（P0 主套件 0/8 → 8/8）
主 PlayMode 套件在基线（a0fb647, git stash 验证）即 0/6~0/8 全红，
根因为三个叠加的既有缺陷：

1. **场景 RB 接线断裂**（PhysicalGraspLab.unity）：三个 collider 所在
   GO 无 Rigidbody，且 PhysicalGraspBody.body 指向 stripped prefab 的
   RB。修复：按场景原生 `Rigidbody:` 嵌套格式补 3 个 RB
   （900000000/900000005/900000010）并登记进 GO 的 m_Component，
   body 字段重指到新 RB。
2. **演示层误停用物理体容器**（NeuralifeDemoController.cs
   ApplyDemoPresentation）：`ReusableContactTargets` 被当成"调试标记"
   停用，但它实际是三个 PhysicalGraspBody 实例的父容器；层级停用后
   `Collider.attachedRigidbody` 解析为 null → MissingCollider。
   修复：改停用真正的占位标记容器 `PhysicalPlacementGoals`，
   并留注释防止回归。
3. **实例根孤儿 Rigidbody 拖坠物理体**：此前场景在三个 prefab 实例根
   上附加过动态（isKinematic=0, useGravity=1）Rigidbody，
   ApplyProfile 只管理子体，实例根下坠拖走物理体，回放永远够不到
   抓取点。修复：删除 3 个孤儿 RB 块及其 m_AddedComponents 登记。

### 3. 验证
- R20 主套件（PlayMode, R20DemoIntegrationPlayModeTests）：**8/8 通过**
  （基线 0/8 全红，含本次新增 2 条测试）
- R19 回归 PlayMode（PhysicalGraspPhysicsPlayModeTests）：**7/7 通过**
- R19 回归 EditMode（PhysicalGraspSceneTests/ExecutorTests）：
  见 evidence/r19edit.xml
- 基线证据：evidence/baseline.xml（修复前 0/8，证明缺陷既有）

### 4. 纪律与边界
- 未触碰用户数据/日志；evidence 日志已脱敏（Ait→<user>，
  AitSM*→<machine>），残留检查 0。
- 未新建 .Time/.Input 命名空间；未引入新依赖；未全局升级包。
- 复用唯一虚拟手控制/接触/物权/物理执行系统；无自动回放冒充用户
  自主操作（分侧腕位为用户显式提交的演示输入）。
- 排障插桩（TryValidate 诊断、Editor 诊断脚本）已全部还原。

## 附带运维备注
- Unity batchmode 忘加 `-quit` 且 `executeMethod` 不退出会占项目锁，
  后续 `-runTests` 报 EXIT=21；需先终止占用进程。
- `-quit` 与 `-runTests` 同用会让测试静默不执行（EXIT=0 无 XML）。
