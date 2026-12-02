# GLM-H03-022 — Ultraleap 适配器：单一权威路由、显式毫米转换与生命周期语义

## 交付

`Assets/VirtualHand/Scripts/Runtime/Tracking/UltraleapJointSource.cs`：

1. **单一权威路由**：调用方绑定**恰好一个** provider delegate（所选
   Leap API 的帧回调）；活动期间二次绑定 → `duplicate-subsystem`
   typed 拒绝——Leap 与 XR Hands 双子系统永不并存供数。
2. **显式毫米转换**：Leap 报毫米、本适配器 ×0.001 后应用**声明的**
   Leap-frame 变换（`Matrix4x4`），输出米；Leap 25 布局
   （[0]=wrist、[1]=palm center、[2..4] 拇指、[5..8] 食指、[9..12]
   中指、[13..16] 无名指、[17..20] 小指、[21..24] elbow/extras）
   映射到规范关节 id；Leap 无测量的槽位（如拇指 CMC、spread 相邻槽）
   保持 IsValid=false——**绝不虚构**。
3. **provenance**：全路 `DEVICE_ESTIMATE`（Leap 服务即设备估计），
   层名/来源 id 透传，不做权限提升。
4. **生命周期语义**（spec edge cases 全覆盖）：
   - 服务缺失（provider 返回 null）→ `service-missing-or-hand-lost`
     typed note，流保持可用；
   - 单手：另一侧 false 且不影响被跟手；
   - 手臂缺失：Elbow 为 null 属声明性缺失，腕/掌照常有效；
   - 朝向非法/关节数非法 → `invalid-frame`，流不断；
   - Start 幂等 / Stop 后 TryGetJoints=false / Start 重连。

## 测试（10/10 EditMode exit 0）

| 测试 | 覆盖 |
| --- | --- |
| MapHand_ConvertsMillimetresToMetres | 40mm→0.04m 逐点 |
| MapHand_AppliesDeclaredLeapFrameTransform | 180° 旋转 + 平移逐分量 |
| UnprovidedJoints_StayInvalid_NothingInvented | 缺测量槽不虚构 |
| InvalidHandedness_IsRejected | 朝向契约 |
| WrongJointCount_IsRejected | 25 关节形状契约 |
| StartStop_LifecycleAndDuplicateSubsystemRefusal | 幂等 + 双权威拒绝 + 重连 |
| ServiceMissing_ReturnsFalse_TypedNote | 服务缺失 |
| OneHandOnly_OtherSideReturnsFalse | 单手/双手独立 |
| ArmAbsent_IsDeclaredAbsence_NoCrash | 手臂缺失声明性 |
| SeamContract_FieldsFlowThrough | originId/inputSource/timestamp 透传 |

复现：`-testFilter Neuralife.VirtualHand.Tests.UltraleapJointSourceTests`

- 退出码 0；10/10 passed / 0 failed
- targeted.xml SHA-256：`724bd3698a3e6ea8530c9023d9ffd24e4ee584217a80a33e62bc724584d88363`
- 日志已脱敏（residual Ait: 0）

## 边界

- 无 Ultraleap 包安装/服务依赖/Unity 升级；帧经 delegate 注入
  （软件回放与真实服务同路径）
- 插件代码与 tracking runtime 条款由实际集成方携带
- 全部软件合成/回放；无设备、患者或临床性能声明
- worktree 从 glm-h03-source-seam（H03-011 已验收接缝头）新建独立
  分支 agent/glm-h03-ultraleap
