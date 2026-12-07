# R73 — 实际人体与手部运行时指标

## 基线与边界

- Unity worktree：`C:\Users\Ait\Desktop\Neuralife-worktrees\Game03-upper-limb-r73-runtime-metrics-20261207`
- 分支：`codex/upper-limb-game03-r73-runtime-metrics`
- 基线 SHA：`cad0f9cd250cfe100d21d4b0f95f52bbe89889c6`（R72）
- BlackBoard：源版本 v3300，SHA-256 `06a725a1929e5fac069353143c4cfbad95284d64f480955e23e64c5a5d929e47`。
- 调度器为 `SAFE_STOP`（72 小时正式周期截止）；没有领取正式任务、推送、合并或进入 `REVIEW_PENDING`。
- 冻结了源街景、Game03 全身 Prefab、Elena `FirstPersonHands` Prefab 及 R72 实验场景的 GUID/SHA-256，见 [基线清单](baseline-manifest.json)。R73 只复制 R72 实验场景到新的 R73 路径。
- `integration/fullbody-game03` HEAD 为 `b8fbd433c06519ba95c3847d489f25c5e634d4ac`。R73 没有写入该受保护工作区、人体/手部原始资产、Host、Router 或共享骨骼控制器。

## 实现与调用链

`UpperLimbMetricsSceneBuilder` 读取已保存的 R72 实验室场景，在新的 `Assets/UpperLimbMetricsLab/Scenes/UpperLimbMetricsLab.unity` 副本中加入只读指标记录器；不会保存 R72 场景或 StreetCrossing 源场景。R73 场景保留 R72 的可操作左右腕目标和既有 20 通道手部控制面板，并增加开始、停止及导出 JSON 的指标面板。

记录器订阅现有 `BilateralUpperLimbController.MotionFrameProduced`。控制器帧进入待处理队列后，记录器在靠后的 `LateUpdate` 读取实际 Transform，关联原帧的 side、epoch、revision、时间、来源及 provenance。肩（现有 upper-arm Transform）、肘、人体腕骨取自唯一 `FullBodyPoseController`；可见手部 wrist anchor 与 `HandRigDriver` 取自现有 `ControllerHandPair`。没有新增 Host、Router、骨骼写入器、接触状态机或输入仲裁。

每帧记录 FK 预测对实际肩/肘/腕位置和旋转的残差、标定段长与实际段长漂移、人体腕骨与 overlay wrist 的位置/旋转差、overlay wrist-hand 相对位姿相对本次 bind 参考的漂移、腕速度/加速度、输入来源与帧水位。非有限数据、非法 side、缺少有效姿态、回退时间戳会被拒绝并计数；导出的会话标明 Unity 软件仿真且不套用临床阈值。

## 定向验证

- [EditMode XML](editmode-tests.xml)：3/3 通过，检查段长漂移计算以及 NaN/Infinity 和非法标定长度拒绝。
- [PlayMode XML](playmode-tests.xml)：1/1 通过。加载新保存的 R73 场景，实例化真实 Game03 人体与现有 Elena 手 Prefab，验证 Host、Router、身体姿态控制器、双侧上肢控制器各为一个；通过现有软件输入路由分别激活左右 hand provider、独立移动左右腕目标，采集实际骨架及可见手 Transform 并导出数据。
- [运行时 JSON](runtime-metrics.json)：102 条有效帧（左 51、右 51），非法 0，丢弃 0。运行环境明确是 Unity 软件仿真，不是真人运动或临床证据。
- [Unity 编译与场景构建回执](unity-compile-receipt.txt)：Runtime、Editor、EditMode 和 PlayMode 程序集均成功导入/编译，独立 R73 场景创建成功。
- 完整候选代码差异：[source.diff](source.diff)；独立 R73 场景差异：[scene.diff](scene.diff)。

### 观测值

| 指标 | 左侧最大值 | 右侧最大值 |
| --- | ---: | ---: |
| 肩位置 FK 残差 | 0.000000030 m | 0.000000030 m |
| 肘位置 FK 残差 | 0.000000984 m | 0.000000989 m |
| 人体腕位置 FK 残差 | 0.000001112 m | 0.000001194 m |
| overlay wrist 对 FK 腕位姿的位置残差 | 0.000001112 m | 0.000001194 m |
| overlay wrist 旋转残差 | 0° | 0° |
| 上臂长度漂移绝对值 | 0.000000254 m | 0.000000373 m |
| 前臂长度漂移绝对值 | 0.000000656 m | 0.000000939 m |
| overlay wrist-hand 相对位置漂移（相对本次 bind） | 0.000000559 m | 0.000000596 m |
| overlay wrist-hand 相对旋转漂移 | 0° | 0° |
| 腕速度观测最大值 | 1.893 m/s | 1.792 m/s |
| 腕加速度观测最大值 | 13.662 m/s² | 13.916 m/s² |

这些是特定 Unity 运行片段里的软件测量；本轮没有应用最大误差或临床通过阈值。腕速度/加速度包含目标阶跃响应，只是观测量，不作为自然人体动作结论。掌腕位置项测量的是 overlay wrist 与 HandRigDriver 的相对位姿相对记录时 bind 的漂移；它不是独立测得的解剖标志点真值。Elena wrist startup landmark 校准由现有绑定提供，R73 没有重建该资产或重新判定临床接缝标准。

## 失败案例与未完成事项

- 第一次 PlayMode 测量前，左右 `UpperLimbHandPoseProvider` 都未收到有效手部帧，`ControllerHandPair` 按现有设计保留 overlay wrist 的 Prefab 初始位置；因此初次观测到约 1.24 m、159° 的 overlay wrist 差异。诊断后，测试通过现有 R72 手部通道分别发布软件输入，再重跑得到上表结果。该失败记录证明 overlay 对齐测量依赖 provider 激活，不是静态 Transform 可代表的量。
- 本轮未留存可视运行截图/视频；真实 Prefab 运行证据来自 PlayMode XML 与运动指标 JSON。
- 尚未覆盖失追/恢复时延、肘翻转计数、整套工作空间极限、坐姿/站姿下所有轴的连续性、人体驱动阈值基准和真人传感器数据。连续性指标只记录本次采样，不作通过/失败判定。
- 本轮是 A3/A6 的研究测量增量，不等于完整上肢控制底座，也不把目标到达或软件仿真解释为康复效果。

## 生产准入结论

**不进入统一生产版本。** 代码和测试可作为独立候选提交保存；正式周期仍为 SAFE_STOP，且尚无对本组实际骨架/overlay/动态阈值的独立冻结基准或视觉回执。未向管理员网关提交审核。
