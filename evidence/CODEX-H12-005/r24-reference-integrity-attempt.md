# R24 Dexterous Input Lab 增量实现与验证

## 基线与范围

- 独立工作区：`C:\Users\Ait\Desktop\Neuralife-worktrees\codex-h12-005-r24-interactive-input-20261207`
- 分支：`codex/h12-005-r24-interactive-input`
- R24 基线：`ef52701dfbee79d3ed179e7ed00fe92a5d4acdc8`
- 授权 R20 基线祖先：`a0fb6473cadd44de2255b57c502783893540dea2`
- 既有本地提交：`72e6389`（试次参考文本快照和只读结果）及 `3336900`（早期验证记录）。
- 沿用 [R23 基线清单](r23-baseline-manifest.json) 中的场景 GUID 和专属文件归属；没有触碰 H12-020/H12-105 文件、共享 Host/Router/接触状态机或人体 Prefab。
- 正式周期仍为 `SAFE_STOP`；没有启动周期、推送、合并或提交 `REVIEW_PENDING`。

## Blackboard 任务映射与状态

- [R23 基线清单](r23-baseline-manifest.json) 记录的 Blackboard canonical/view 为 v3279；本专项会话的最新权限核对仍为 `CODEX-H12-005=BLOCKED`、调度器 `SAFE_STOP`、`GLM-H12-020=REVIEW_PENDING`、`GLM-H12-105=BLOCKED`。本地 R24 实现未改变这些板项。
- 本轮范围对应 `CODEX-H12-005` 的独立实验室增量；复用已接受的 H12-022 键盘接入、H12-103 功能键运行时及 H12-106 十指身份依赖。没有改动这些依赖的归属、公共输入代码或 H12-020/H12-105 文件。
- R24 测试和提交仅是独立工作区软件证据，不解除 `BLOCKED` 或启动正式周期；保留管理员指定的后续验收步骤。

## 既有键盘输入链职责审计

- `KeyboardLab`、`VirtualKeyboardGeometry` 和 `KeyboardBoardMeshBuilder` 提供冻结几何/网格；R24 构建器沿用键盘网格与目标描述，不另算一套键位布局。
- `KeyboardContactIngress` / `KeyboardContactBridge` 是旧 GLM-H12-101 场景路线；`KeyboardLabSceneDriver` 的源码注释将其标为测试用脚本探针。R24 场景不挂载这三个组件。
- R24 的键盘消费链是唯一 `HostContactBatchRouter` → 唯一 `DexterousInputLabBridge` → `FingertipFrameIngress` 的 Host 事件/时间/坐标验证 → `FingertipKeyboardIngress` 的十个 `FingertipIdentity` episode 通道与共享文本缓冲；H12-103 `GLMH12103Runtime` 在同一文本缓冲上处理功能键和 Shift。
- 钢琴事件由同一个 `HostContactBatchRouter` 批次送入 `PianoLabSceneDriver` / `VirtualPianoLabDriver` / `PianoContactPlayer`。接触判定只调用现有 `VirtualHandHost`；没有新增 Host、Router、接触状态机或抓握系统。
- `TenFingerInputArbiter` 在当前 R24 Unity 仓库（排除 `Library`、`Temp` 后的源码/文档搜索）中不存在；因此没有把它称为已复用组件或复制一套来补位。每个 actor 的接触 episode 仍由公共 Host 状态机和现有逐指 ingress 约束。

## 本轮实现

- 键盘试次请求时冻结参考文本，运行期间显示只读快照，导出使用冻结值；最终文本改为只读，避免跳过空间接触事件直接改结果。
- 键盘与钢琴模式分别显隐各自渲染器；自由练习同时显示两者。键盘功能说明文字也纳入键盘可视根，切换到钢琴模式时不再残留在琴键下方。只切换 `Renderer.enabled`，不关闭接触目标及其 Collider。
- 构建器为键盘网格/接触目标和钢琴目标序列化模式可视根。场景保留原对象 ID，仅增加 5 行引用，GUID 仍为 `5053926e37dd97a4fa50a582b95bf0e9`。

## 定向验证

使用 Unity `2022.3.62f3c1` 的 R24 PlayMode 与 EditMode 定向运行；所有下列项目均为 1/1 通过。

| 能力 | 定向用例 | 结果 |
|---|---|---|
| 单一 Host 链、唯一键盘/钢琴消费者、模式显隐、视角切换 | `IntegratedSceneHasOneSharedHostChainAndSupportsLabModesAndViews` | 单一 Host/Router、左右两个骨骼驱动；恰好一个 R24 键盘消费者和一个钢琴消费者，旧 H12-101 组件及脚本探针均为 0；模式可视及两种相机通过；最新回执 `r24-consumer-uniqueness-playmode.xml` |
| 任意空间指尖按压与释放 | `UserControlledArbitraryFingerTypesSpatialTargetAndReleases` | 右中指空间触碰 Q；直接捕获并断言公共 Host 发出对应 `Up`，事件序列 `Down → Held… → Up`，最终文本 `q`、活动 episode 0；`r24-arbitrary-release-diagnostic-playmode.xml` |
| 双手空间键盘及试次文本快照 | `TwoHandsTypeDifferentLettersWithConcurrentSpatialContacts` | 左食指 A + 右中指 L；中途修改可编辑字段不改变导出参考 `al`；最终文本 `al`、CER 0、最大并发 episode 2；`r24-final-keyboard-playmode.xml` |
| 十指身份 | `AllTenFingerIdentitiesCanTypeTheSameSpatialKey` | 十种手指身份分别触及 Q，共 10 次接受按下；导出 `qqqqqqqqqq`；`r24-final-ten-finger-playmode.xml` |
| 键盘拒绝边界 | `KeyboardRejectsMalformedAndRepeatedHostEventsWithoutPoisoningRecovery` | 非法事件类型/手及指/键位枚举、非法字符、重复序列及非单调时间均留下拒绝记录；文本和 episode 状态不受污染，后续 A/B 空间输入正常恢复；`r24-keyboard-rejection-boundary-editmode.xml` |
| Shift 组合键 | `SpatialShiftAndLetterUseTwoIndependentFingerEpisodes` | Shift 与字母由不同指尖 episode 组合；通过；`r24-shift-combination-playmode.xml` |
| 功能键、长按重复 | `SpatialFunctionKeysAppendDeleteRepeatAndConfirm` | Space、Backspace 长按/自动重复、Enter 独立目标均通过；`r24-function-keys-repeat-playmode.xml` |
| 失追取消 | `TrackingLossCancelsHeldShiftAndRecoveryDoesNotCreateGhostModifier` | 失追清除 Shift，恢复后无幽灵修饰键；通过；`r24-shift-tracking-loss-playmode.xml` |
| 钢琴单音释放 | `UserControlledArbitraryFingerPlaysPianoNoteAndReleases` | 左手无名指 C4 NoteOn → Host Up/NoteOff，音长约 65.8 ms；通过；`r24-piano-single-note-playmode.xml` |
| 钢琴失追取消与恢复 | `TrackingLossCancelsHeldPianoNoteAndStopsVoice` | 失追产生 Cancelled 并停止音源；新 epoch 恢复后可重新触键并正常 NoteOff；通过；`r24-piano-tracking-loss-playmode.xml` |
| 钢琴快速重复 | `RepeatedSpatialPianoContactsRecordInterstrikeTiming` | 快速重复触键记录正的音符间隔；通过；`r24-piano-repeat-interval-playmode.xml` |
| 双手钢琴和弦 | `TwoHandsPlayConcurrentPianoChordFromSpatialContacts` | 左手 E4、右手 C4 并发；两路软件音源同时播放，NoteOn/NoteOff 配对；最新回执 `r24-final-piano-chord-playmode.xml` |

上述 XML 和已屏蔽许可客户端凭据、去除尾随空格的 Unity 日志均保存在本目录。最新唯一消费者/模式显隐回归为 `r24-consumer-uniqueness-playmode.xml`；任意指尖释放回归、截图和导出分别为 `r24-arbitrary-release-diagnostic-playmode.xml`、`r24-arbitrary-release-contact.png`、`r24-arbitrary-release-input.json`；键盘拒绝边界回执为 `r24-keyboard-rejection-boundary-editmode.xml`；最新双手钢琴和弦回归刷新了 `r24-piano-bimanual-chord.png` 与 `r24-piano-bimanual-chord.json`。截图显示钢琴模式只呈现琴键标题，键盘模式保留独立功能键说明。最终双手键盘截图为 `r24-reference-frozen-concurrent-contact.png`，钢琴单音截图为 `r24-piano-spatial-contact.png`，失追前后截图为 `r24-piano-held-contact.png`、`r24-piano-tracking-loss.png`。输入导出示例为 `r24-reference-frozen-concurrent-input.json`、`r24-ten-finger-identities.json`、`r24-piano-single-note.json`、`r24-piano-tracking-loss.json`、`r24-piano-bimanual-chord.json`。

所有输入事件由既有 `software_replay_slider_control` 驱动 Elena 指尖和共享空间接触链产生。导出 `measured_device_input=false`；这是软件运行与回归证据，不是人工人体运动、硬件输入或康复效果数据。测试中的 WPM/CER 等仅是合成试次软件指标。

## 已知失败与能力边界

- `UserControlledArbitraryFingerTypesSpatialTargetAndReleases` 曾在历史回执 `r24-reference-frozen-playmode-final.xml` 中出现一次 `Cancel`，未满足该次运行的正常抬指 `Up` 断言。当前 R24 重跑通过，并从共享 Host 输出捕获到同手指、同 Q 目标的 `Up`；导出为最终文本 `q`、0 活动 episode。本轮没有修改公共接触状态机，因此保留并标明该历史间歇失败，没有据此声称底层公共实现已修复，也没有运行全量套件。
- 早期附带 `-quit` 的 PlayMode 启动在测试运行器开始前退出，不计作测试。后续有效运行均有各自 XML 回执。
- 截图是在 Unity PlayMode 用软件控制姿势生成的运行相机画面；尚无真人自由练习录像或真实 HID/PICO/OpenXR/手追踪/EEG/EMG 输入数据。
- 另在 Unity Editor 打开该场景并进入 Play Mode，实际观察到左右手模型、键盘文本栏及左右独立逐指控制面板；切换 Game View 为 16:9 后面板完整可见。该全界面截图仅显示在本次运行会话中，未复制为仓库图片；仓库所列 PNG 仍是 PlayMode 相机截图。没有完成人工拖动指尖控制的记录。
- 本次复核的桌面 Unity 窗口属于 R73 场景，未切换或操作；Unity Hub 可见但两次窗口状态读取均返回 `Accessibility state unavailable for window 1901954`，因此没有新增 GUI 手动操作证据。
- 为核对生产消费者映射，本次尝试只读获取现有 GitLab 任务页；重试后仍分别返回 `js execution timed out; kernel reset` 与 `Debugger unattached`。没有编辑 BlackBoard；状态依据仍为本地 v3279 基线快照及本专项此前保存的权限核对。
- 本增量不替代管理员验收；不据此宣称当前冻结任务或其他阻塞任务已解锁。
