# R75 — 坐姿/站姿分组与切换过程的上肢运行量测

## 基线、归属与治理

- 隔离 worktree；分支 `codex/upper-limb-game03-r75-posture-matrix`。
- 精确开发基线：R74 `7e5dbfd35a53f3d6d1bf0df049683b2277a73c00`；实际人体/手部与指标场景资产基线沿用 R72 场景副本 `cad0f9cd250cfe100d21d4b0f95f52bbe89889c6`。运行 JSON 分别记录这两个 SHA。
- 当前 Blackboard v3308，SHA-256 `1bc7baf31aff4ac76f6cddaab6bd0cb3f2088dca855225ad347151568e8b8cf1`；正式调度仍为 `SAFE_STOP`。A04–A06 没有可领取正式任务，本轮没有认领任务或启动正式周期。
- [基线清单](baseline-manifest.json)记录冻结资产 GUID/SHA、当前源码 GUID/SHA、所有权哈希和受保护工作区状态。`integration/fullbody-game03` 仍为 HEAD `b8fbd433c06519ba95c3847d489f25c5e634d4ac`，32 项用户修改未触碰。
- 改动只在隔离的 `UpperLimbMetricsLab` 记录器和 PlayMode 测试及 `evidence/R75`；没有修改人体/手部资产、Host、Router、身体控制器、共享上肢运行时或源场景。

- 提交中的 Unity XML 测试结果将本机 worktree 绝对路径归一化为 `WORKTREE`，不改变测试计数或结论；原始 Unity `.log` 留在本机，未纳入 GitHub。

## 实现与调用链

记录器继续订阅现有 `BilateralUpperLimbController.MotionFrameProduced`，在靠后的 `LateUpdate` 回读 `FullBodyPoseController` 实际肩、肘、腕骨与既有 `ControllerHandPair`。R75 为每条有效运动帧增加坐姿标记、`CurrentPoseName`、姿态段序号和姿态边界帧标记；会话汇总按左右侧及 seated/standing 分组，并记录观察到的姿态段、切换数和边界帧数。

PlayMode 场景通过现有 `UpperLimbTaskLabDriver` 分别移动左右空间目标。在每次单侧驱动前后，测试读取另一侧真实肩、肘、腕 Transform 的世界位置与旋转，记录位置位移和四元数角度变化到 [non-target-motion.json](non-target-motion.json)。随后在同一记录会话中执行“站→坐→站”切换。切换边界与下一控制器样本单独导出到 [posture-transition-summary.json](posture-transition-summary.json)，完整时间序列在 [runtime-metrics.json](runtime-metrics.json)。

记录器只观察实际运行帧，不写入姿势控制；控制链仍为现有 Game03 body binding、唯一身体控制器/双侧上肢控制器、Elena hand prefab 与既有 Host/Router。

## 定向验证

- [EditMode XML](editmode-tests.xml)：R75 记录器代码最终版本的独立程序集 6/6 通过。
- [PlayMode XML](playmode-tests.xml)：1/1 通过。加载保存的 Game03 人体与 Elena hand prefab，验证双侧现有 Host/Router 数量、左右目标输入、姿态切换与恢复、每侧坐/站数据、两个姿态转场、四个双侧边界样本、连续性分段和 JSON 导出。
- 实际采样共 342 帧（左右各 171）；每侧 seated 60 帧、standing 111 帧；记录 3 个姿态段、2 次姿态转场、4 个双侧首帧边界标记。非法帧 0、丢帧 0；姿态段内肘极点离散反向数左右均为 0。骨段长度漂移最大值：上臂左 `2.68e-7 m`、右 `3.43e-7 m`；前臂左 `7.15e-7 m`、右 `6.85e-7 m`。
- 单侧空间目标驱动期间，对侧记录：左侧驱动时右肩/肘/腕位移均 `0 m`；右侧驱动时左肩 `0 m`、肘 `0.0326 mm`、腕 `1.887 mm`。对应旋转变化为肩 `0°`、肘 `0.441°`、腕 `0.437°`。R75 只记录数值、不增加通过阈值；腕位移与 R72 既有 `2 mm` 软件工程测试界限接近，不能解释为临床结果。

### 姿态边界的残差观测

每次姿态切换后，左右首个边界帧的运动帧参考与实际骨骼回读有明显短时差异；紧接的下一样本约 `16.6 ms` 后残差降至微米级。肩残差仍接近数值精度；首帧肘/腕残差如下：

| 转场 | 左首帧肘/腕残差 | 左下一帧肘/腕残差 | 右首帧肘/腕残差 | 右下一帧肘/腕残差 |
| --- | ---: | ---: | ---: | ---: |
| Standing → NaturalSeated | 0.1714 / 0.2657 m | 0.00000027 / 0.00000122 m | 0.2045 / 0.2557 m | 0.00000041 / 0.00000088 m |
| NaturalSeated → Standing | 0.1139 / 0.2654 m | 0.00000004 / 0.00000067 m | 0.1328 / 0.2876 m | 0.00000010 / 0.00000021 m |

这是一次 Unity 软件运行中的边界样本观测，不是已解决的姿态连续性验收。它与“姿态状态变化和骨骼/运动帧在一个更新间隔内不同步”相符；具体原因尚未通过控制器调用顺序分析或第二种姿态切换路径定位。PlayMode 的通过只证明姿态状态确实切换、恢复且数据成功记录，不代表这组首帧 FK 残差达到通过阈值。

## 失败案例与边界

- 首轮 PlayMode 把跨姿态段的肘极点方向差累计成连续性反向，导致测试断言失败；记录器现按姿态段重置方向历史，转场仍保留在逐帧 JSON 并标记边界帧。原始失败 XML 为 [playmode-first-run-posture-boundary.xml](playmode-first-run-posture-boundary.xml)，修正后最终 PlayMode XML 通过。
- 一次 PlayMode 启动被仍存活的 R75 EditMode 批处理实例阻止；确认该进程已写出 6/6 XML 后，只停止了该任务自己的 Unity 进程，最终 PlayMode 随后完成。Unity 原始日志保留在本机，未纳入 GitHub 提交。
- 没有保存截图/视频；本轮证据为真实 Game03/Elena Prefab 的 Unity PlayMode XML 与逐帧软件数据。没有接入真实追踪硬件或真人。
- 坐姿/站姿来自当前 Game03 保存人体的内置软件 idle pose；未覆盖不同体型、坐站人体测量、躯干移动、VR、工作空间边界或临床阈值。对侧旋转/位置观测不构成人体运动标准。

## 生产结论

**不进入统一生产版本。** R75 为 A3/A6 研究矩阵补上实际保存 Prefab 的姿态分组、转场首帧和非目标侧测量；转场出现的首帧 FK 残差仍是待解释风险。正式周期维持 `SAFE_STOP`；本轮只随隔离研究分支归档到 GitHub，不代表生产合并或提交管理员网关。
