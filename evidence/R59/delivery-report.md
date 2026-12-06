# Neuralife 上肢运动学 A — R59 交付记录

## 本轮范围

R59 在现有 Game03 上肢求解器和既有手部 Host/Router 上增加按侧隔离的版本化关节输入帧、失追冻结与恢复、v5 轨迹和运行证据。这是长期任务 A 的增量，不代表完整上肢底座或统一生产版本已经验收。

## 基线和保护边界

- R59 工作区：`C:\Users\Ait\Desktop\Neuralife-worktrees\Game03-upper-limb-r59-input-frame-20261207`
- 分支：`codex/upper-limb-game03-r59-input-frame`
- 实施提交：`67869702ce553a0006c043de2cd84825a0d914b3`
- 直接父基线：`a0bd69fd40bf8a6930a974717d0377c1678ff527`
- Game03 干净资产基线：`50a69610f9e31c1f588e11db49360a1c883a38ef`
- R20 参考：`a0fb6473cadd44de2255b57c502783893540dea2`
- R57 参考：`10feb1a62dea89160c8570dbb1bcfacdf23d96d3`
- 当前 Blackboard 快照仍为 `SAFE_STOP`；没有启动正式周期，没有写 Blackboard，也没有提交 `REVIEW_PENDING`。

开发只发生在上述隔离工作树。`integration/fullbody-game03` 的 HEAD 仍为 `b8fbd433c06519ba95c3847d489f25c5e634d4ac`，原有脏文件未被改写。11 个受保护资产的 SHA-256 与启动清单一致；Unity `.meta` GUID 为 734 个，唯一数 734。没有修改场景、人体/手部 Prefab、蒙皮、BindPose、Host、Router、公共接口或 Elena 资产。

## 修改文件

- `Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/BilateralUpperLimbController.cs`：左右输入帧接收、校验、水位和失追运行状态。
- `Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/UpperLimbKinematics.cs`：弧度向量、版本化输入帧、receipt、状态和 v5 动作帧字段。
- `Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/UpperLimbHandPoseProvider.cs`：沿用现有 Provider，只扩展来源枚举映射，保留原软件来源类别 `manual`。
- `Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/UpperLimbTraceRecorder.cs`：同一 JSONL 记录动作帧、控制事件和输入 receipt。
- `Assets/VirtualHand/Scripts/Runtime/UpperLimbCore/UpperLimbReplayPlayer.cs`：接受 v5 帧并跳过混合流中的 receipt/事件。
- `Assets/VirtualHand/Tests/Editor/UpperLimbR59InputFrameSchemaTests.cs` 及 `.meta`：弧度和模式 EditMode 规格测试。
- `Assets/VirtualHand/Tests/PlayMode/UpperLimbR59InputFrameIntegrationTests.cs` 及 `.meta`：加载实际人体/手部 Prefab 的输入接线 PlayMode 测试。
- `evidence/R59/**`：基线清单、测试 XML、运行测量和 trace 示例。

完整代码差异见同目录 `source.diff`。

## 输入契约和算法

`UpperLimbJointInputFrame` v1 表示单侧 10 个肩、肘、前臂、腕和锁骨关节量，角度单位为弧度。身体坐标固定为 `pelvis_bodySpace(+Y-up,+X-wearer-right,+Z-forward)`，关节顺序和肘屈曲约定均要求精确匹配模式常量。输入携带 side、provenance、source ID、clock ID、epoch、revision、来源时间戳、可选置信度和可选 Replay 原始来源元数据。

接收器只接受已知来源类型；拒绝无效 side/模式、NaN/Infinity、未知来源、非单调 revision 或同一 epoch 内非严格递增的来源时间戳。来源/clock/provenance 变化、手动关节或腕 IK 覆盖、取消和恢复快照都会结束该侧输入流；继续输入需要更高 epoch。来源时间戳只在声明的 clock 内比较，不推断跨时钟时延。失追阈值由调用端传入，每个 epoch 内固定；当前尚无冻结的设备超时规格，所以它是工程配置，不是临床阈值。

每侧独立看门狗超过阈值后，把该侧关节目标冻结在当前姿态、清零该侧速度状态并取消该侧 held hand control；另一侧继续工作。新的严格递增输入恢复该侧流。运动输出 v5 将 `angleUnit`/`canonicalAngleUnit` 标为 `rad`，旧字段仍是 `deg` 并明确标为 `legacyAngleUnit=deg`。Replay parser 对两套角度和速度字段做有限值与换算一致性检查。

原始非有限输入保留在事件内存 receipt 中。写入标准 JSONL 时，结构化 frame 的非有限数值副本置零，并在 `rawNonFiniteValues` 数组中以字段名和字符串值（例如 `NaN`）保留原值，避免输出非标准 JSON 数字。

## 调用链

`UpperLimbJointInputFrame` → `BilateralUpperLimbController.TrySetJointInputFrame`（schema/来源/epoch/revision/时间戳校验）→ 现有 ROM/速度/碰撞控制入口 → `Update`/`ApplySide` → `FullBodyPoseController.TryApplyUpperLimbJointAngles` 写入既有骨骼 → 既有 `UpperLimbHandPoseProvider` → `HandInputRouter` → `VirtualHandHost`。

轨迹由同一个 `UpperLimbTraceRecorder` 写出；没有创建第二套 Host、Router、骨骼驱动器或公共接触系统。

## 验证

- EditMode：3/3 通过，见 `editmode-tests.xml`。覆盖十关节弧度往返、坐标/关节顺序常量和非有限值拒绝。
- R59 PlayMode：5/5 通过，见 `playmode-tests.xml`。运行时实例化保存的 `FirstPersonFullBody.prefab` 和 `FirstPersonHands.prefab`，覆盖双侧独立输入、来源切换只取消目标侧手控、重复/倒退/错误单位/NaN 拒绝、失追冻结与恢复、原始拒绝 receipt、trace 导出和 v5 回放。
- R58 上肢回归：1/1 通过，见 `r58-regression-playmode-tests.xml`。验证此前被来源映射意外改名的 `manual` 类别已保留。
- Unity 版本：`2022.3.62f3c1`；最终各批次 Unity 进程退出码为 0。
- 导出 trace：8/8 行通过严格 JSON 解析；含 2 条 motion frame、2 条 input receipt、4 条 control event。拒绝帧的 `NaN` 通过字符串字段保留。示例：`traces/upper-limb-v5-20261206T182759611Z-40d3cc6828514642bad935fe5953ed83.ndjson`。

实际 Prefab PlayMode 测量见 `runtime-evidence.json`：左腕移动 `0.09962084 m`，对侧腕漂移 `0 m`，上臂长度误差 `0 m`，前臂长度误差约 `1.49e-8 m`，弧度/旧角度转换残差约 `1.12e-8`。这批输入由软件测试合成，尽管测试 provenance 字段用于验证 `SensorMeasured` 路径，证据明确标为 `simulatedSoftwareOnly=true`，不表示接入了真实传感器或真实人体。

测试中的 1 mm 位置容差是该 Unity 软件回归夹具的断言阈值，不是冻结的研究级规范或临床标准。没有采集独立截图/视频；本轮人体 Prefab 运行证据是 PlayMode XML、运行 JSON 和可读 trace。

## 结论和未完成事项

R59 可以作为隔离分支上的工程候选进入代码审阅；当前**不能**进入统一生产版本。仍需确定冻结的坐标/时间/失追规格，接入真实传感器来源，扩展姿态连续性与任务场景验证，并完成用户列出的 A1–A6 其余工作。尚无真实硬件、EEG/EMG、VR 或人体实验结果；不对临床效果作任何结论。由于 Blackboard 当前处于 `SAFE_STOP`，本轮没有启动正式周期、合并或推送。
