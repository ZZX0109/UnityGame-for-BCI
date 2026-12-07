# R23 交付报告：双手键盘并发接触闭环

## 基线、归属与提交

- 独立工作区：`C:\Users\Ait\Desktop\Neuralife-worktrees\codex-h12-005-r23-20261207`
- 分支：`codex/h12-005-r23-20261207`
- R23 修改前候选 SHA：`a26d9c25560fcf24f28fe853aa7ed6b260e10d77`
- 授权 R20 基线：`a0fb6473cadd44de2255b57c502783893540dea2`
- 实现与运行证据提交：`6c549cdf9df6bffd9e953a1863b4f1909d327121`
- R23 基线清单及 Blackboard、资产 GUID 和文件归属记录：[r23-baseline-manifest.json](r23-baseline-manifest.json)

R23 只修改 CODEX-H12-005 归属的实验室构建器、实验室场景及其 PlayMode 验证。未修改 Elena 手部 Prefab、BindPose、蒙皮、`VirtualHandHost`、`HandInputRouter`、骨骼驱动器、公共接触状态机或 H12-020/H12-105 工作区。原始 Game04 主工作区与官方专项工作区均未被本轮写入。

## 功能修正

R21 场景把键盘接触盒扩为 12mm，并将中心置于逻辑板面下 6mm。Host 的接触进入深度和皮肤采样允许指尖继续向内约 0.2mm；这样产生的有效接触点落在 `n≈-6.2mm`。既有 `VirtualKeyboardGeometry` 正确拒绝了超出 `±6mm` 的点，导致双手 Host episode 已建立但 A/L 未进入文本消费者。

本轮把 26 个字母键及 Space、Backspace、Enter、Shift 四个功能键的接触体积中心上移 1mm。保持 12mm 接触盒高度并将可见子物体反向移回 1mm，保留原有键面世界位置；冻结的分类带、Host/FSM 阈值、接触点及公共事件均未改。构建器还与当前保存场景的 12mm 接触盒保持一致，并保留钢琴键现有视觉位置。

新增 `TwoHandsTypeDifferentLettersWithConcurrentSpatialContacts` PlayMode 回归：加载保存的人体实验场景，经既有 Elena 骨骼采样与唯一 Host 接触路由，同时按 A 和 L，验证手指身份、来源和事件上下文、文本、并发、释放及导出数据。它没有新增 Host、Router、骨骼驱动器、输入消费者或公共接触状态机。

## 算法原理与调用链

测试通过实验室的软件姿态控制器驱动左右 Elena 手部的不同指尖 → 现有 `XRHandsPoseProvider`、`HandInputRouter` 和手部 `HandRigDriver` 更新已授权骨骼 → `ElenaSkinContactSampler` 取得真实虚拟骨骼指尖位置 → 唯一 `VirtualHandHost` 的接触状态机形成 episode → 场景唯一 `HostContactBatchRouter` 排空公共接触事件 → 键盘进入既有 `FingertipFrameIngress` / `FingertipKeyboardIngress` 与 `DexterousInputLabBridge`。事件的手、指、来源、时间戳、epoch、revision 和 episode 身份由现有链路保留。

琴键仍由同一 Host 事件批次送入 `PianoLabSceneDriver`；本轮没有修改钢琴消费路径。键盘与钢琴没有分叉出第二套输入或接触底层。

## 定向验证

运行 Unity `2022.3.62f3c1` PlayMode 单项过滤：

```text
Neuralife.VirtualHand.PlayTests.CODEXH12005ScenePlayModeTests.TwoHandsTypeDifferentLettersWithConcurrentSpatialContacts
```

- 最终 NUnit 回执：[r23-concurrent-keyboard-final.xml](r23-concurrent-keyboard-final.xml)，1/1 Passed。
- Unity 运行日志：[r23-concurrent-keyboard-final-unity.log](r23-concurrent-keyboard-final-unity.log)。
- 运行数据：[r23-keyboard-concurrent-input.json](r23-keyboard-concurrent-input.json)。
- 外部观察视角截图：[r23-keyboard-bilateral-concurrent-contact.png](r23-keyboard-bilateral-concurrent-contact.png)。
- 失败诊断与过程记录：[r23-attempt-history.md](r23-attempt-history.md)。
- `git diff --check` 对三个代码/场景源文件通过。Unity 原始日志保留原样，包含 Unity 自己输出的行尾空格。

最终导出为 `final_text="al"`，有 2 个按下和 2 个释放事件、0 个拒绝，`max_concurrent_episodes=2`、`concurrent_input_frames=1`，导出时活动 episode 为 0。左食指触发 A，右中指触发 L。来源为软件回放，`measured_device_input=false`、`automatic_assistance_active=false`；这证明 Unity 软件运行链路，不代表真实硬件接入、真实人体动作、康复效果或临床标准。

既有阶段证据仍可查阅：R21 [Shift 组合键截图](r21-keyboard-shift-combo.png)、[键盘空间接触截图](r21-keyboard-spatial-contact.png)、[钢琴空间接触截图](r21-piano-spatial-contact.png)；R22 [追踪中断恢复 XML](r22-tracking-loss-recovery.xml)、[钢琴恢复 XML](r22-piano-tracking-loss-recovery-r2.xml) 与[钢琴长按截图](r22-piano-held-contact.png)。本轮没有重复运行这些已验收场景。

## Blackboard 对应、边界与结论

R23 基线清单记录的 Blackboard canonical/view 版本为 v3279：`CODEX-H12-005` 仍为 `BLOCKED`，正式调度器仍为 `SAFE_STOP`。H12-022、H12-103、H12-106 和 H12-151 是清单中的既有公共依赖；本轮只补强 H12-005 实验室中“左右不同手指同时触发不同字母”的集成证据，没有修改这些依赖的归属或状态。

R23 的双手并发键盘闭环已经通过软件 PlayMode 定向验证。它不能解除 Blackboard 阻塞，也不能单独证明所有自由输入、EditMode/全量回归、真实 HID/OpenXR/手部追踪/EEG/EMG 或人体使用已验收。因此当前结论是：**该并发输入增量可进入专项独立复核；完整实验室暂不能宣称统一生产就绪。** 本轮未启动正式周期、未向生产分支合并、未提交 `REVIEW_PENDING`。
