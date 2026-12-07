# R22 交付：追踪中断的取消与恢复

## 基线与权限

- 独立工作区：`C:\Users\Ait\Desktop\Neuralife-worktrees\codex-h12-005-r22-20261207`
- 分支：`codex/h12-005-r22-20261207`
- 修改前基线：`86cd907d38468b70097f029ec299fa752ac1105b`（R21 本地集成候选，不是生产验收版本）
- 授权 R20 祖先：`a0fb6473cadd44de2255b57c502783893540dea2`
- R21 功能集成提交：`988e3eae3e135bf0c6558cd0ec9ced0833175e90`
- R22 代码及测试证据提交：`c24708c6a8b5d98f298d9d146f31fa7d487f0859`
- 修改前资产与归属清单：[r22-baseline-manifest.json](r22-baseline-manifest.json)，SHA-256 `66b2f3c1bd15947bd1599bbc681912863f9785dbf3841f864df6b50003af40a9`

Blackboard v3259 的 SHA-256 为 `4b3fa39cf7e0d4d35d66e515fdf7fa397255b2eb75ae75e12e8fe7c1110d5212`。`CODEX-H12-005` 仍是 `BLOCKED` v4；正式调度器仍为 `SAFE_STOP`。本轮未写管理工作区、未启动周期、未推送或合并，也未提交 `REVIEW_PENDING`。

## 改动与调用链

本轮只扩展已有场景 PlayMode 文件：[CODEXH12005ScenePlayModeTests.cs](../../Assets/VirtualHand/Tests/PlayMode/CODEXH12005ScenePlayModeTests.cs)。未修改运行时源码、场景、公共 Host/Router/FSM、手部 Prefab、BindPose 或蒙皮资产；没有新增输入消费者、接触状态机或骨骼驱动器。

测试复用当前唯一接触链：软件姿态控制器驱动 Elena 手部骨骼 → 现有输入路由与 `VirtualHandHost` → 唯一 `HostContactBatchRouter` 排空公共事件 → 键盘交给 `DexterousInputLabBridge`，钢琴交给现有 `PianoLabSceneDriver`。键盘和钢琴共用同一十指身份及接触事件。

新增两个实际保存场景的回归用例：

1. `TrackingLossCancelsHeldShiftAndRecoveryDoesNotCreateGhostModifier`：左拇指通过空间接触按住 Shift；停用来源后验证 Host Cancel 清除 Shift 和活动 episode；恢复后验证 epoch 增长，再由右小指触碰 A，最终文本为小写 `a`。
2. `TrackingLossCancelsHeldPianoNoteAndStopsVoice`：左无名指空间触碰 C4；追踪源丢失后验证账本记录 Cancelled、音符状态清除且合成音停止；手指移离琴键后恢复，验证 epoch 更新且没有幽灵音符；随后再次通过空间接触重触，产生新 NoteOn，再由离键产生 NoteOff。

## 验证与证据

Unity `2022.3.62f3c1` 定向 PlayMode 回执：

- 键盘追踪丢失与恢复：1/1 通过，[NUnit XML](r22-tracking-loss-recovery.xml)。
- 钢琴取消、恢复与重新触键：1/1 通过，[最终 NUnit XML](r22-piano-tracking-loss-recovery-r2.xml)。
- [键盘事件导出](r22-tracking-loss-recovery.json)：最终文本 `a`；包含 Shift Cancel 及恢复 epoch 后右小指 A 的输入。
- [钢琴事件导出](r22-piano-tracking-loss.json)：72 条原始接触记录；2 次 NoteOn、1 次 Cancelled、1 次 NoteOff；来源为 `software_replay`，`measured_device_input=false`，`automatic_assistance_active=false`。
- [钢琴按键中截图](r22-piano-held-contact.png) 展示实际 Elena 双手模型、左无名指与 C4 空间接触；[追踪源关闭后的截图](r22-piano-tracking-loss.png) 保留取消后的板面状态。
- [恢复后键盘场景截图](r22-tracking-loss-recovery.png)。

第一次扩展钢琴恢复用例时，断言把终止数量写成 3；场景实际产生一条追踪丢失 Cancel 和一条恢复后 NoteOff，共 2 条。失败回执保存在 [首次运行 XML](r22-piano-tracking-loss-recovery.xml)，计数修正后最终回执通过。这里记录的是断言计数错误，不是运行时音符释放故障。

## 失败边界与结论

本轮证明的是软件回放控制的 Unity 场景中，追踪源丢失能取消已按下的 Shift 与琴键，恢复后需重新接触才会产生输入。它没有证明真实 HID、PICO/OpenXR、手部追踪、EEG/EMG 或人体运动表现；也没有修改这轮未暴露缺陷的运行时实现。

因此此增量可作为 `CODEX-H12-005` 的追踪中断及恢复回归证据，但**不能单独据此将完整实验室标为生产就绪、移除 Blackboard 的 BLOCKED 状态或送审**。剩余统一验收及管理员网关状态需在当前正式任务阻塞解除后处理。
