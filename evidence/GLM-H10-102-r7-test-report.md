# GLM-H10-102 r7 — 实际初始姿态 + swing/twist 分解 + 正交轴对照

## 本轮范围（REWORK r7，hb-20261202-1613）

复审三项缺陷逐条修复（`Assets/VirtualHand/Scripts/H10/glm-h10-102.cs`）：

1. **初始化硬设单位旋转 → 实际初始姿态种子**：
   `BeginRotate` 新增可选参数
   `Quaternion? initialPalmRelativeRotation`。调用方提供被握物的实际
   掌相对初始姿态时，该姿态（经 Canonicalize）作为首个绝对样本种子；
   不提供时保持旧行为（identity）。静止的非中立物体不再从自身的初始
   姿态凭空记入首段虚假扭转。
2. **绕 X 纯摆动被记成完整 Y 扭转 → swing/twist 分解**：
   `RotateFromSample` 的 delta 现经标准 swing-twist 分解
   （旋转轴对 palm-Y 投影 → twist；残差 → swing）。twist 分量带符号
   进入 `CumulativeRotation`；swing 分量进入新的
   `SwingDisplacement` 账本，**永不**进入扭转账本。旧实现
   `delta.y` 仅作符号、幅值全记扭转的路径已删除。
3. **正交轴对照 → 类型化对照计数**：每接受样本比较 swing 与 twist
   幅值，swing 占优时 `OrthogonalAxisEvents` 计数 +1。新访问器
   `SwingDisplacementOf` / `OrthogonalAxisEventsOf` 供验收矩阵对账。
   球体模型保持 axis-free（全部位移=twist）不变。

## 测试（27/27 EditMode exit 0）

原 23 项全过，新增 4 项 R7 测试：

| 测试 | 验证 |
| --- | --- |
| R7_InitialPoseSeed_NoFalseFirstSegmentTravel | 实际姿态种子；首样本=初始姿态 ⇒ 0 扭转；后续真实 90° 仍正确 |
| R7_PureSwingAboutX_ContributesZeroTwist | 绕 X 纯摆动：扭转账本 0、swing 账本 90°、正交轴事件 1 |
| R7_SignedTwist_StillCorrect_AfterDecomposition | +90°→+30°：净 +30°、弧 150°、0 swing/正交事件 |
| R7_Sphere_RemainsAxisFree | 球体绕 X 90° 仍全部记扭转（axis-free 不变） |

```
Unity 2022.3.62f3c1 batchmode EditMode
  -testFilter Neuralife.VirtualHand.Tests.GLMH10102Tests
  -testResults evidence/targeted-r7.xml -logFile evidence/targeted-r7.log
```

- 退出码 0；27/27 passed / 0 failed
- targeted-r7.xml SHA-256：
  `9f62e8736ca61776bbabfcefc3649f31e0aebcb5c78117c7675aab0d882d37f2`
- 日志已脱敏（residual Ait: 0）

## 全套回归说明

全 EditMode 套件 443 项中 442 过、1 败：
`AvatarBlueOutlineRenderTests.BlueStyleRendersSceneOcclusionAndRestoresOriginalMaterial`
（PlayMode 渲染像素对照，magenta 基线不匹配）。**在 r6 基线
（无本轮改动）上单独复跑同样失败**——预先存在的环境性失败（批处理
渲染像素对照），与本轮无关；本轮任务定向套件不受影响。

## 边界

- 全部合成/回放软件仿真；无参与者、无临床结论、无真机输出
- 既有权威流转门（r3）、谱系门（r5/r6）、符号净额/行程弧双账本
  （r6）语义全部保留
