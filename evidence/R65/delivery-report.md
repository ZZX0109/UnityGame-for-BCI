# R65 交付报告：保存人体 Prefab 的 ROM 最小伸展边界

## 基线与权限

- 基线 SHA：`18dee42bc855ccc0a679c8fdf913b0352cc7cad5`（R64 视觉证据提交）。
- 测试代码提交：`022313eac4e2dd34334e29f455844aec913d9281`。
- 分支：`codex/upper-limb-game03-r65-minimum-reach`。
- 独立工作树：`C:\Users\Ait\Desktop\Neuralife-worktrees\Game03-upper-limb-r65-minimum-reach-20261207`。
- 修改前资产 GUID、哈希、治理快照、只读输入与本轮文件归属见 `baseline-manifest.json`。
- 本轮只新增一个 PlayMode 测试及其 `.meta`；未修改运行时控制器、人体 Prefab、Elena 资产、Host、Router 或既有测试。
- 只读核对的 11 项受保护资产与治理快照均与基线一致。受保护 Game03 Integration 工作树仍为 HEAD `b8fbd433c06519ba95c3847d489f25c5e634d4ac`，保留 32 项原有未提交修改。
- 本地功能任务映射没有 R65 专项分配；R65 仅在独立工作树做测试和证据增量。调度器保持 `SAFE_STOP`，未启动正式周期、未提交 `REVIEW_PENDING`、未合并生产分支。

## 验证的问题与调用链

本轮验证 `LabDefault` 工程模拟 ROM 的 145°肘屈曲边界附近，目标继续向肩部内移时，控制器是否保持骨长并诚实报告不可达残差。145°来自当前代码配置，不是临床标准或患者建议。

PlayMode 直接实例化保存的人体 `FirstPersonFullBody.prefab` 和 Elena `FirstPersonHands.prefab`。测试先经 `BilateralUpperLimbController.TrySetJointAngles` 驱动左右肘至 ROM 上限，测量保存骨骼上的肩腕距离；再将空间目标放到肩腕观测半径内侧 60 mm，并调用 `TryReachSpatialTarget`。该接口进入 `TrySetWristTarget`、`UpperLimbKinematics.SolveInverse`，然后由控制器逐帧驱动 `FullBodyPoseController` 绑定的肩、肘和腕骨。所有残差和长度都从实例化人体的实际 Transform 读取。

## 实际人体运行结果

Unity `2022.3.62f3c1`、Direct3D11；逐帧遥测在 `minimum-reach-runtime.json`，保存 Prefab 的运行截图在 `visuals/`。

| 指标 | 左侧 | 右侧 |
|---|---:|---:|
| 上臂 / 前臂长度 | 246.0 / 242.4 mm | 246.0 / 242.4 mm |
| 肘屈曲配置上限 / 最终值 | 145° / 145° | 145° / 145° |
| ROM 上限姿态实测肩腕距离 | 148.208 mm | 148.208 mm |
| 请求目标半径（较该距离内移 60 mm） | 88.208 mm | 88.208 mm |
| IK 状态 | `BestEffort` | `BestEffort` |
| 最终腕目标位置残差 | 58.731 mm | 58.732 mm |
| 最终腕目标角度残差 | 1.182° | 1.210° |
| 最终肩腕距离 | 146.911 mm | 146.911 mm |
| 上臂 / 前臂最大长度漂移 | 0.000045 / 0.000075 mm | 0.000045 / 0.000015 mm |
| 非目标腕漂移 | 0 mm | 0 mm |
| 输出有限性 | 是 | 是 |

这次请求目标在该姿态配置下不可达。控制器保留 145°肘限位并返回 `BestEffort`，未把约 58.7 mm 的残差误报成已收敛；此测试记录并验证这一边界行为，不将其写成临床可达范围。逐帧最大肘骨位移约为左 3.93 mm、右 3.97 mm，只作观察数据，没有可引用的冻结抖动阈值。

截图：

- 左侧 ROM 边界：[left-minimum-reach.png](visuals/left-minimum-reach.png)
- 双侧 ROM 边界：[bilateral-minimum-reach.png](visuals/bilateral-minimum-reach.png)

## 定向验证与失败记录

- R65 保存人体 Prefab PlayMode：`r65-playmode-tests.xml`，1/1 通过。
- `SeatedArmSolverTests` EditMode：`r65-seated-arm-editmode.xml`，1/1 通过。
- `source.diff` 包含测试源码和 `.meta` 的完整零上下文差异；反向应用检查通过。
- 首次 Unity 运行发现本轮新增 `.meta` 使用了错误换行，过滤器因此匹配 0 项；修正 `.meta` 后重新编译，最终 XML 确认目标测试 1/1 执行并通过。零项的旧 XML 已被有效回执覆盖，不作为测试证据。

## 结论与未完成项

本轮证明保存的人体 Prefab 在当前坐姿和 `LabDefault` 145°肘屈曲配置下能保持上臂、前臂骨长；左右独立空间目标都保留关节限位，并将更近肩部的不可达目标标为 `BestEffort`。未验证不同体型、站姿、VR、真实追踪硬件或人体效果。本轮不更改生产运行时，因此不代表修复或扩大全局可达空间。

阶段验证仍不完整：还需把更全面的肩肘腕误差、双侧同时动作、坐站切换时的连接/误差、跟踪恢复来源切换、全局可达空间与手掌连接纳入统一矩阵；A4–A6 也仍未完成。软件仿真不等于真实运动或康复效果。

**进入统一生产版本：否。**
