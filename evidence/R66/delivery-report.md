# R66 交付报告：保存人体 Prefab 的双侧前臂旋前/旋后验证

## 基线与文件归属

- R66 开发基线：`9f3d592100217c29dd5c5c7b3fe358e24576381b`。
- R66 代码提交：`f2633e75708eba1c5afed21de76d7c0824930a13`，分支 `codex/upper-limb-game03-r66-pronation-20261207`。
- 独立工作树：`C:\Users\Ait\Desktop\Neuralife-worktrees\Game03-upper-limb-r66-pronation-20261207`。
- 本轮只新增一个 PlayMode 测试及其 Unity `.meta`。运行时控制器、解剖求解器、FullBody、Elena Prefab、Host、Router 和既有测试均未改动。
- 修改前记录、文件归属、基线 GUID 和受保护文件哈希见 `baseline-manifest.json`；测试源码与 `.meta` 的完整差异见 `source.diff`。
- R20 参考 SHA 为 `a0fb6473cadd44de2255b57c502783893540dea2`，获准 Game03 干净基线为 `50a69610f9e31c1f588e11db49360a1c883a38ef`。
- Blackboard 快照仍为 v3259；调度器为 `SAFE_STOP`。未启动正式周期，未更改治理或其他工作树。
- 受保护的 `Game03-Integration` 工作树复核仍为 HEAD `b8fbd433c06519ba95c3847d489f25c5e634d4ac`、32 项既有脏路径；R66 没有写入该工作树。

## 验证范围与调用链

PlayMode 测试从 AssetDatabase 实例化已保存的 `FirstPersonFullBody.prefab` 与 Elena `FirstPersonHands.prefab`，应用现有 `PoseNaturalSeated`，并连接既有 `BilateralUpperLimbController`、Host、Router、手部 Provider 和 `ControllerHandPair`。测试通过既有 `TrySetJointAngles` 分别给左右前臂发送 `0° → +30° → -30° → 0°`，最后同时给左侧 `+30°`、右侧 `-30°`。

求解路径是：`TrySetJointAngles` → ROM 校验和逐帧目标收敛 → `UpperLimbKinematics.TryForward` → `FullBodyPoseController.TryApplyUpperLimbJointAngles` 写入已有肘/前臂骨骼旋转。旋前增量按 `Quaternion.AngleAxis(pronation × sideSign, forearmLongAxisLocal)` 绕前臂纵轴组合。腕部接缝沿用控制器发布的 `UpperLimbHandPoseProvider` 帧，经现有 Router 更新 Elena 腕部 Transform；本轮没有创建第二套骨骼驱动、Host、Router 或输入链。

## 保存 Prefab 的运行测量

Unity `2022.3.62f3c1`、Direct3D11。具体逐侧样本和双侧同时样本在 `forearm-pronation-runtime.json`。

| 测量项 | 左侧 | 右侧 |
|---|---:|---:|
| 保存 Prefab 前臂长度 | 242.422 mm | 242.422 mm |
| 请求 +30° 时实测轴向转角 | -30.000° | +30.000° |
| 请求 -30° 时实测轴向转角 | +30.000° | -30.000° |
| FK 预测与实际前臂骨旋转残差 | 0° | 0° |
| 最大腕端位置漂移 | 0.000127 mm | 0.000127 mm |
| 最大前臂长度漂移 | 0.000030 mm | 0.000030 mm |
| 运动时对侧骨骼位置/旋转漂移 | 0 mm / 0° | 0 mm / 0° |
| Elena 腕根到身体腕 Transform 残差 | 0 mm / 0° | 0 mm / 0° |

左右符号是当前代码规定的镜像约定（左 `-1`，右 `+1`）；本轮只确认其与实际保存骨骼驱动一致，不把符号描述为临床坐标标准。手腕/手部接缝数据是 Transform 根节点残差。近景图仍能看到袖口与手部模型之间的视觉分界，所以 Transform 重合不等于表面蒙皮连续已经验收；这是后续网格/蒙皮检查项。

## 定向测试与图像

- PlayMode：`r66-playmode-tests.xml`，1/1 通过；实例化实际保存人体与 Elena Prefab。
- EditMode：`r66-editmode-tests.xml`，SeatedArmSolver `GeometryReachAndContinuity`，1/1 通过。
- `initial-fixture-failure.xml` 保存首轮夹具失败回执：测试没有激活既有手部姿态 Provider，导致手腕 Transform 尚未进入 Router 更新链。测试夹具随后按既有 R58 路径向左右手各提交开放手控制，再定向重跑通过；没有因此修改运行时。
- 首次 AssetDatabase 导入期间 Unity 退出且未写 XML 的尝试没有被计作测试结果。

双侧同时旋前/旋后的保存人体运行截图：

![R66 双侧前臂旋转运行视图](visuals/bilateral-pronation.png)

左右单侧截图：

- [左侧 +30°](visuals/left-forearm-pronation.png)
- [右侧 +30°](visuals/right-forearm-pronation.png)

## 结论与边界

R66 在一组坐姿保存 Prefab 上确认：既有前臂旋前通道确实驱动双侧前臂轴向旋转，镜像符号与 FK 结果一致；旋转基本不改变腕端位置和骨长，不会移动非目标侧，并维持已连接 Provider 下的腕根 Transform 接缝。本轮没有发现需要修复的运行时缺陷，因此没有改动既有控制器或人体资产。

这只是工程软件验证，不代表人体测量或康复效果，也不建立临床 ROM 阈值。还未验证站姿、不同体型、肩/肘/腕耦合、蒙皮表面连续性、碰撞、VR 或真实传感器；截图中的袖口/手部模型边界还需独立的网格级检查。

**进入统一生产版本：否。**
