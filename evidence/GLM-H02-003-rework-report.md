# GLM-H02-003 — 关节 ID 契约修复（P1-JOINT-ID-CONTRACT）返工提交

- 返工依据：CODEX-H02-001 与 DS-H02-002 均已 ACCEPTED，外部阻塞解除；黑板指示"resume as REWORK, do not re-plan"
- 分支：`agent/glm-h02-joint-contract` @ `441de46`（原实现保留），本轮在其上修复 checker 拒绝项
- 路由：`new-provider/glm-5.3-flash` max，零成本

## 冻结 checker 审计结果

`tools/virtual_hand/check_joint_ids.py audit-csharp`（CODEX-H02-001 交付的冻结检查器）对本分支原实现的裁定为 **REWORK**，5 项 issues：

1. `ID_VALUE`: BeginMarker 必须等于 1（官方枚举在 Wrist=1 上声明 BeginMarker 别名，原实现缺失）；
2. `ENUM_SEQUENCE`: TrackedJoint 成员必须完全镜像官方名称/值/声明顺序；
3. `ENUM_ALIAS`: 值 27 不得同时挂 EndMarker 与 JointCount 两个别名；
4. `COUNT_IN_ENUM`: JointCount 必须是外部存储常量，不是枚举成员；
5. `COUNT_CONST_MISSING`: 未找到外部 `const int JointCount = 27`。

## 修复内容

- `TrackedJoint` 枚举：在 Wrist=1 之前按官方声明顺序增加 `BeginMarker = 1`；移除 `JointCount = 27` 枚举成员；EndMarker=27 保留为唯一哨兵；
- 新增 `TrackedJointLayout.JointCount` 外部常量（=27，26 真实关节 + Invalid 哨兵槽）；
- 全仓 `TrackedJoint.JointCount` 引用（8 处，含测试与 PlayMode）迁移到 `TrackedJointLayout.JointCount`；
- checker 复审：**decision = ACCEPT，issues = []**。

## 测试

| 检查 | 结果 | 退出码 |
|---|---|---|
| 冻结 checker `audit-csharp` | ACCEPT，issues=[] | 0 |
| 全量 EditMode（本分支基线 153 项） | `Passed` 153/153，零回归 | 0 |

## Commit

单一本地提交（git log 首行）。回滚：revert 该孤立提交。
