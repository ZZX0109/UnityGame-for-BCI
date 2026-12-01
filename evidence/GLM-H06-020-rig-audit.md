# GLM-H06-020 — wrist/forearm/arm rig 审计（step 1）

## 审计对象（Game04 isolated branch，无包依赖）

| 组件 | 角色 | 与腕臂连续性的关系 |
|---|---|---|
| `AvatarBodyCalibration` | 纯 C# 校准数据（upperArm/forearm/shoulder width/torso/eye，含 finite/positive 验证与 presentation defaults 0.30/0.26 m） | 提供校准长度的**权威来源**与回退默认 |
| `SeatedArmPreview` | MonoBehaviour，双臂肩/肘/腕 body-space 锚点输出（IK+pole），手臂长度字段 upperArm=0.30/lowerArm=0.27 m | 锚点流的**生产者**，也是本守卫的输入 |
| `ContinuousArmSleeve` | 视觉袖管网格（肩根→腕 cuff 重叠），从不移动 tracked 层级 | 连续性破坏的**受害者**（渲染件） |
| `FirstPersonWrist` | 第一人称腕部姿态应用（tracked 与 mirrored 分离） | 第一人称侧的腕入口；mirror 推导在别处 |
| `ContralateralWristPoseMath` | 跨侧镜像推导（显式标注 mirror-derived，从不标 measured） | 左右关系的**唯一**合法通道 |
| `SeatedArmSolver` | 数值臂求解 | 肘位置计算 |

## 缺口（本任务填充）

锚点链（shoulder → elbow → wrist）没有统一的**连续性守卫**：
1. 骨长守卫——段长偏离校准值超容差（拉伸/塌缩）无类型化诊断；
2. ROM 守卫——肘内角越出人形可达带无诊断；
3. 左右独立性——两臂应独立守卫，绝不隐式互镜像（镜像只能经
   ContralateralWristPoseMath 显式发生）；
4. 第一人称与坐姿共用 body-space 米单位——同一守卫可服务两者。

## 实现决策

- `WristArmContinuity`（纯 C#，Runtime/Rig/）：Evaluate(shoulder, elbow,
  wrist) → 类型化 verdict（Continuous / BoneLengthBreak /
  ElbowAngleOutsideRom / DegenerateInput）+ 实测段长与肘内角。
- **Opt-in 校准**：TryCalibrateFrom(live anchors) 显式调用；退化样本
  （非有限/零长段）拒绝并保持 presentation defaults——校准永不从坏
  数据静默发生。
- 骨长容差默认 15%（相对校准值）；肘内角带 20°–180°。
- 左右独立评估（无隐式镜像）；body-space 米输入对第一人称同码路径。

## 测试

`WristArmContinuityTests`（8 用例）：连续链、拉伸/塌缩破坏、折叠
（同时塌缩）、退化输入类型化、opt-in 校准 + 坏样本保持默认、左右独立
（左断右好）、第一人称 90° 弯曲链。

## 测试证据（targeted）

- Unity 2022.3.62f3c1 batchmode EditMode，filter
  `Neuralife.VirtualHand.Tests.WristArmContinuityTests`
- **8/8 通过，EXIT=0**（`evidence/GLM-H06-020/targeted-editmode.xml`，
  2026-12-01）
- 覆盖：连续链 180°、拉伸破坏（+10cm >> 15% 容差）、塌缩破坏（5cm）、
  折叠肘 ROM 违规（段长保持校准值、纯角度越带）、退化输入类型化
  （NaN/零长段）、opt-in 校准（好样本采用 + 退化样本保持 presentation
  defaults）、左右独立（左断右好互不影响）、第一人称 90° 弯曲链
  （同 body-space 码路径 + 内角报告 90°）。

## 诚实范围说明

1. 一次中间失败：折叠肘用例首版同时塌缩了前臂段，先命中
   BoneLengthBreak——产品代码守卫顺序正确，测试场景设计错误；重写为
   段长保持校准值、纯角度越带的纯 ROM 场景。
2. 一次双实例 Unity 锁（后台首轮实例占锁，按 PID 精确终止本项目实例，
   其他 worktree 实例未动）。
3. 本实现是**审计+基线守卫**（spec steps 1–4）；场景/Prefab 级接线与
   广泛回归按 spec steps 5–6 属后续集成节点（守卫类为纯 C#，无场景
   依赖，接线由消费方显式选择）。

## rework 2 (v5 审查打回修复)

审查三点逐一修复（`WristArmContinuity.cs`）：

1. **公共可变阈值无验证**：三个阈值字段改为验证属性——NaN 容差会让
   所有比较为 false（NaN 语义）从而静默绕过守卫。现在：
   BoneLengthToleranceFraction ∈ [0.01, 1] 且有限；肘角上下界 ∈
   [0°, 180°] 且有限；另加交叉一致性（min ≤ max）。
2. **有限坐标可溢出派生量**：Vector3.Distance 在 ±1e19 m 级坐标下
   产生非有限结果；TryCalibrateFrom 此前会抛异常。新增 TryDistance
   （double 精度平方和 + 非有限/超界拒绝），Evaluate 溢出时返回
   DegenerateInput、TryCalibrateFrom 返回 false——有限输入不再抛。
3. **现有消费者/真实 rig 锚点 fixture**：新测试以 SeatedArmPreview 的
   presentation 几何（肩点 (0.18, −0.28, 0)，0.30/0.26 m，与
   AvatarBodyCalibration 默认一致）构造自然坐姿 20° 肘弯链，断言
   Continuous——已验收 rig 的默认几何按构造通过守卫。

### 测试证据（r2）

**11/11 通过，EXIT=0**（`evidence/GLM-H06-020/rework2-editmode.xml`）；
原 8 项回归全保留。一次测试断言错误如实保留（cross-consistency 场景
首版写错——180° 写入在 max=180 时本应合法）。
