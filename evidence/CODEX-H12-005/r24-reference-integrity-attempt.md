# R24 Dexterous Input Lab 增量实现与验证

## 基线与范围

- 独立工作区：`C:\Users\Ait\Desktop\Neuralife-worktrees\codex-h12-005-r24-interactive-input-20261207`
- 分支：`codex/h12-005-r24-interactive-input`
- R24 基线：`ef52701dfbee79d3ed179e7ed00fe92a5d4acdc8`
- 授权 R20 基线祖先：`a0fb6473cadd44de2255b57c502783893540dea2`
- 既有本地提交：`72e6389`（试次参考文本快照和只读结果）及 `3336900`（早期验证记录）。
- 沿用 [R23 基线清单](r23-baseline-manifest.json) 中的场景 GUID 和专属文件归属；没有触碰 H12-020/H12-105 文件、共享 Host/Router/接触状态机或人体 Prefab。
- 正式周期仍为 `SAFE_STOP`；按用户请求仅更新既有 R24 功能分支，不启动周期、不合并，也不提交 `REVIEW_PENDING`。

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
- 钢琴不再只能固定生成 C4–B5 的 24 个半音键。Unity 菜单 `Neuralife > Experiments > Configure Dexterous Input Piano...` 可配置 12–88 键及首个 MIDI 音高；构建器按音域创建相应空间目标和视觉键，并在标题标注音域/键数。键盘消费者、对象 ID 序列及共享接触链保持单一。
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
| Shift 组合键与大小写恢复 | `SpatialShiftAndLetterUseTwoIndependentFingerEpisodes` | 左拇指 Shift + 右小指 A，释放 Shift 后仍由右小指空间触碰 B 得到小写 `b`；最终文本 `Ab`；1/1 通过，详细回执 `r24-shift-case-switch-playmode.md` |
| 功能键、长按重复 | `SpatialFunctionKeysAppendDeleteRepeatAndConfirm` | Space、Backspace 长按/自动重复、Enter 独立目标均通过；`r24-function-keys-repeat-playmode.xml` |
| 失追取消 | `TrackingLossCancelsHeldShiftAndRecoveryDoesNotCreateGhostModifier` | 失追清除 Shift，恢复后无幽灵修饰键；通过；`r24-shift-tracking-loss-playmode.xml` |
| 钢琴单音释放 | `UserControlledArbitraryFingerPlaysPianoNoteAndReleases` | 左手无名指 C4 NoteOn → Host Up/NoteOff，音长约 65.8 ms；通过；`r24-piano-single-note-playmode.xml` |
| 钢琴音域/键数配置 | `PianoLayoutSupportsConfigurableKeyCountAndMidiRange` | EditMode 单项通过（1/1）；校验 12 键 C4–B4、37 键 A3–A6、88 键 A0–C8、无效数量/越界 MIDI 拒绝及 C−1 音频频率解析；Unity 配置窗口显示 24 键 C4–B5 默认值；`r24-configurable-piano-layout-test.md` |
| 钢琴场景导出 JSON 容错 | `PianoSceneExportKeepsRejectedNonFiniteEventsValidJson` | EditMode 单项通过（1/1）；坏枚举、NaN/Infinity、控制字符和来源字段经场景层导出后仍可解析；事件被拒绝且没有 NoteOn；`r24-piano-export-json-safety-test.md` |
| 自动辅助参与汇总 | `IntegratedExportReportsAssistanceSeenInPianoRawEvents` | PlayMode 单项通过（1/1）；带辅助标记的钢琴原始事件使顶层参与字段变为 true，并保留逐事件标记；无辅助的键盘导出断言为 false；`r24-assistance-participation-export-test.md` |
| 钢琴失追取消与恢复 | `TrackingLossCancelsHeldPianoNoteAndStopsVoice` | 失追产生 Cancelled 并停止音源；新 epoch 恢复后可重新触键并正常 NoteOff；通过；`r24-piano-tracking-loss-playmode.xml` |
| 钢琴快速重复 | `RepeatedSpatialPianoContactsRecordInterstrikeTiming` | 快速重复触键记录正的音符间隔；通过；`r24-piano-repeat-interval-playmode.xml` |
| 双手钢琴和弦 | `TwoHandsPlayConcurrentPianoChordFromSpatialContacts` | 左手 E4、右手 C4 并发；两路软件音源同时播放，NoteOn/NoteOff 配对；最新回执 `r24-final-piano-chord-playmode.xml` |

上述 XML 和已屏蔽许可客户端凭据、去除尾随空格的 Unity 日志均保存在本目录。最新唯一消费者/模式显隐回归为 `r24-consumer-uniqueness-playmode.xml`；任意指尖释放回归、截图和导出分别为 `r24-arbitrary-release-diagnostic-playmode.xml`、`r24-arbitrary-release-contact.png`、`r24-arbitrary-release-input.json`；键盘拒绝边界回执为 `r24-keyboard-rejection-boundary-editmode.xml`；最新双手钢琴和弦回归刷新了 `r24-piano-bimanual-chord.png` 与 `r24-piano-bimanual-chord.json`。音域配置运行时消费者的回执为 `r24-configurable-piano-layout-test.md`；钢琴场景层 JSON 容错回执为 `r24-piano-export-json-safety-test.md`；自动辅助参与汇总 GUI 回执为 `r24-assistance-participation-export-test.md`（无 XML）。截图显示钢琴模式只呈现琴键标题，键盘模式保留独立功能键说明。最终双手键盘截图为 `r24-reference-frozen-concurrent-contact.png`，钢琴单音截图为 `r24-piano-spatial-contact.png`，失追前后截图为 `r24-piano-held-contact.png`、`r24-piano-tracking-loss.png`。输入导出示例为 `r24-reference-frozen-concurrent-input.json`、`r24-ten-finger-identities.json`、`r24-piano-single-note.json`、`r24-piano-tracking-loss.json`、`r24-piano-bimanual-chord.json`。

所有输入事件由既有 `software_replay_slider_control` 驱动 Elena 指尖和共享空间接触链产生。导出 `measured_device_input=false`；这是软件运行与回归证据，不是人工人体运动、硬件输入或康复效果数据。测试中的 WPM/CER 等仅是合成试次软件指标。

## 已知失败与能力边界

- `UserControlledArbitraryFingerTypesSpatialTargetAndReleases` 曾在历史回执 `r24-reference-frozen-playmode-final.xml` 中出现一次 `Cancel`，未满足该次运行的正常抬指 `Up` 断言。当前 R24 重跑通过，并从共享 Host 输出捕获到同手指、同 Q 目标的 `Up`；导出为最终文本 `q`、0 活动 episode。本轮没有修改公共接触状态机，因此保留并标明该历史间歇失败，没有据此声称底层公共实现已修复，也没有运行全量套件。
- 早期附带 `-quit` 的 PlayMode 启动在测试运行器开始前退出，不计作测试。后续有效运行均有各自 XML 回执。
- 截图是在 Unity PlayMode 用软件控制姿势生成的运行相机画面；尚无真人自由练习录像或真实 HID/PICO/OpenXR/手追踪/EEG/EMG 输入数据。
- 另在 Unity Editor 打开该场景并进入 Play Mode，观察到左右手模型、键盘文本栏及左右独立逐指控制面板。后续由操作者在该运行界面手动调整左手腕/手指姿势滑块，把左食指移至空间 Q 并抬起、再次触键后抬起；试次结束时文本为 `qq`。原始导出与运行截图为 `r24-manual-spatial-q-trial.json` 和 `r24-manual-spatial-q-trial.png`。导出含 14,330 条原始记录、2 次 Down 和 2 次 Up、0 次键盘拒绝、0 个遗留 episode；最大并发为 1。第一触键持续 31.232 秒，第二次 0.819 秒；参考文本是 `q`，最终 `qq`，故该试次 CER 为 1，WPM 为 0.511。上述时长和指标来自软件重放试次，不能解释为真人表现数据。虽然滑块由操作者手动控制，姿势源仍是 `software_replay_slider_control`、接触权威为 `software_replay`，不是实际人体骨骼跟踪或设备输入。
- 2026-12-08 新增一次手动空间键盘试次：操作者移动左手软件回放姿势滑块，将 `Left.Middle` 指尖对准 D 并跨过 Host 进入/释放阈值；共享 Host 产生同 episode 的 Down 和 Up，文本为 `d`，结束时活动 episode 为 0。完整 JSON 和 Unity 运行截图分别为 `r24-user-driven-space-keyboard-export.json`、`r24-user-driven-space-keyboard.png`，解释见 `r24-user-driven-space-keyboard-runtime.md`。事件保留 source、truth source、时间戳、epoch、revision、手指身份与 episode；来源为软件回放，`measured_device_input=false`。本次参考文本 `ds`、最终文本 `d`、CER=0.5；WPM 不作为性能结果，因为 1413 秒试次时长包含先前的姿势校准和运行观察时间。
- 2026-12-08 新增 Shift 大小写空间输入回执：最新 PlayMode 程序集运行 `SpatialShiftAndLetterUseTwoIndependentFingerEpisodes`，Test Runner 显示 1 通过、0 失败、128 未运行。逐指事件为 Left.Thumb Shift Down/Up、Right.Pinky A Down/Up、Right.Pinky B Down 输出 `b` / Up；最终文本和参考文本均为 `Ab`，CER=0、3 次接受按下、0 拒绝、0 残留 episode。完整事件导出与场景截图为 `r24-shift-case-switch.json`、`r24-shift-case-switch.png`，回执为 `r24-shift-case-switch-playmode.md`。输入来源仍为 `software_replay_slider_control`，不是实际 HID 或人体测量。
- 随后的目标深度校准记录在 `r24-expanded-contact-preview.png`、`r24-expanded-target-trial.png` 与 `r24-expanded-target-trial.json`。校准截图显示左右手十指关节均有效、帧新鲜且 Host 接收了有效样本；所试右食指预览为 H@−0.001 m、右中指为 K@−0.001 m。公共 `FingerContactStateMachine` 的实际进入/退出阈值为 −0.005/+0.005 m，并需 2 个新鲜样本，因此该姿势只接近目标表面，没有跨过按下阈值。截图里的 Host 累计事件数发生在试次重置前；导出发生在试次重置后，确认为空文本、0 候选、0 Down，不是一次成功触键试次。此前临时面板记录的 504 次 typed refusal 与此重置后的空试次并非同一计数窗口，其逐事件拒绝原因没有导出，随后一次 live diagnostics 已显示最近拒绝原因为 `missing_routed_frame:Left`，同一屏当前 keyboard candidates=0、accepted downs=0；旧 504 次计数没有逐事件 trace，因此不能把该原因外推到全部历史拒绝。此负结果不推翻先前单指 Q 软件运行证据，但也不能扩展为多指自由输入证据。
- 为让下一次校准能定位拒绝分支，本轮将可选诊断区改为随 Game 视口滚动，并在源码中加入共享 Host 阈值提示、最近键盘拒绝原因和最近 Host 事件行。随后用当前 Unity Bee 响应文件及绑定的 Roslyn 编译器，在系统临时目录依次成功编译 Runtime、ContactGrasp、ContactGrasp.Editor 和 PlayTests 源码程序集，回执为 `r24-isolated-compile.md`；没有错误，Runtime 源码保留三个既有警告。之后通过 CUA 对 R24 窗口 `28448522` 的 `getAXStateAndScreenshot` 成功读取，确认新诊断面板已在 PlayMode 显示 Host 5 mm 进入/释放阈值、最近拒绝 `missing_routed_frame:Left`，以及当前键盘候选/按下均为 0。这确认编辑器运行时载入了更新后的诊断 UI，但没有产生新的成功触键或额外试次截图。隔离程序集编译仍不等同于本轮 PlayMode 自动回归通过。
- 20 mm contact-box expansion introduced a geometry regression: the Q box center selected a lateral face as its nearest surface, so the test's nominal top-down approach crossed E and W and exported `ewq`. Failure receipt: `r24-expanded-height-arbitrary-finger-failed.xml` and `.log`. Restored 12 mm analytic key boxes (just above the visible 10 mm caps) and the 6 mm target-switch penetration; the editor builder and all 54 keyboard/piano target entries in the saved scene now agree. The same arbitrary-finger Q test then passed 1/1 in `r24-safe-target-height-arbitrary-finger-playmode.xml`.
- The full CODEX-H12-005 scene PlayMode class was first run with `-nographics`; 8/12 tests reached and passed their interaction assertions, while four stopped at camera-capture assertions because the graphics device was Null. The graphical rerun used the NVIDIA GeForce RTX 4060 and passed 12/12 in `r24-current-graphics-playmode.xml` (Unity `2022.3.62f3c1`); this includes all-ten-finger identity, Shift+letter, concurrent keyboard input, single note, bimanual chord, repeat timing, and tracking-loss cancellation.
- Refreshed runtime evidence from that graphical run: `r24-ten-finger-identities.json` records `qqqqqqqqqq`, 10 accepted downs across the 10 distinct fingers, edit distance 0, 242 raw events, and 0 active episodes at export. Its software-derived WPM is 95.53 and is not human-performance data. `r24-piano-bimanual-chord.json` records 24 keys, C4 by Right.Middle and E4 by Left.Ring, two note-ons/two note-offs, and a 0.0001073 s onset offset; all events are `software_replay_slider_control`, `measured=false`. Current camera captures are `r24-ten-finger-identities.png`, `r24-piano-spatial-contact.png`, and `r24-piano-bimanual-chord.png`.
- Regression evidence outputs are now scoped to R24. The shared PlayMode fixture previously wrote Shift, tracking-loss, function-key and piano-repeat results to R21/R22 filenames, overwriting older task artifacts. Those paths now use `r24-shift-combination.*`, `r24-shift-tracking-loss.*`, `r24-function-keys-repeat.json` and `r24-piano-repeat-interval.json`. After restoring the earlier R21/R22 evidence to the committed baseline, the full scene class passed 12/12; receipt: `r24-evidence-ownership-playmode.xml` and sanitized Unity log `r24-evidence-ownership-playmode.log`. The four new JSON exports parse, both new screenshots exist, and the R21/R22 files remain clean in the R24 worktree.
- 较早一次 CUA 复核误选了 R73 场景，未操作该项目；随后已明确选择 R24 窗口并成功观察到 PlayMode 诊断面板。未在本次观察中额外操作手指或键盘目标。
- 为核对生产消费者映射，本次尝试只读访问现有 GitLab 页面；浏览器标签读取超时，随后直接读取的项目搜索页虽返回 HTTP 200，但只显示没有匹配 `CODEX-H12-005` 的项目，不能视作 Blackboard 任务记录或最新状态。没有编辑 BlackBoard，也没有获得更新版本；状态依据仍是本专项保存的 2026-12-07 v3470 权限快照及冻结映射。
- 本增量不替代管理员验收；不据此宣称当前冻结任务或其他阻塞任务已解锁。

## 设备与模态接口边界

- 十指位姿入口复用既有 `IHandPoseProvider` / `XRHandsPoseProvider` 及既有逐关节 `ITrackedJointEpochSource` 桥接；软件滑块当前通过该共享链产生空间接触，不另建手部路由或骨骼驱动器。
- 代码中有 `ControllerGripPoseProvider`，它把外部提供的单一握持量映射为整手握拳并读取外部绑定的腕部 Transform；注释说明可由 PICO XR 填充，但本工作区没有验证真实 PICO/OpenXR 设备接入，也不能提供独立十指关节输入。
- `XRHandsPoseProvider` 的直接 XR Hands 子系统轮询受 `com.unity.xr.hands` 依赖限制，当前本地包清单未安装该包，提供器测试也确认无包时保持非活动。可注入的关节源契约仍可供获准设备适配器接入；本次没有实际光学手追踪数据。
- `HidTruthReplayAdapter` 是离线键盘 truth 回放契约，并刻意拒绝手指归因；它记录 HID 按键事实，不能替代空间手指输入或驱动虚拟指尖。EEG/EMG 侧有既有 `IIntentSource` 低维意图接口及离线回放实现，但没有本实验室的实时解码器或传感器接线。
- 因而本轮仅确认复用已有接入抽象并记录了具体适配边界；真实 HID、PICO/OpenXR、光学手追踪和 EEG/EMG 接入仍需各自的获准数据源适配与设备验证。没有真实硬件、人体运动或康复效果主张。

## 手动空间自由输入补充证据

- 2026-12-08 在 R24 PlayMode 界面直接调节左右独立姿势控制：先用 Left.Middle 触发 D 并抬起，再改变手位并用 Left.Index 触发 C 并抬起。导出记录同一稳定身份/episode 的 Down→Up、不同目标、双指事件，无脚本事件序列。
- 原始导出 r24-manual-two-finger-two-target.json：2 次接受 Down、0 拒绝、0 遗留 episode；原始序列 10,040 项，含 5,019 个接触候选。截图 r24-manual-two-finger-two-target.png，逐事件回执 r24-manual-two-finger-two-target-runtime.md。
- 本次参考为 da、最终文本为 dc、CER=0.5。WPM 0.018 不作性能结果：试次持续 1,308.9 秒，其中包含较长的手位校准与界面观察。
- 输入来源为 software_replay_slider_control，measured_device_input=false，automatic_assistance_participated=false。该记录证明操作者可在运行界面自由改变手指和目标，经公共接触链产生文本；不代表真实人体/设备输入或康复效果。
- 2026-12-08 03:34–03:35 在新构建的独立 Windows 玩家中完成另一条空间键入链：`Left.Middle` 接触 `D`，同一 episode 持续保持后抬起。Down 已接受并应用、Up 已接受；导出最终文本 `d`、参考 `d`、CER 0、导出时活动 episode 0。完整原始导出含 13,749 条 ContactCandidate/Held/Down/Up 记录，保留来源、时间、epoch、revision、身份和目标；Down→Up 持续 132.269 秒。
- 独立玩家证据为 `r24-standalone-keyboard-held.png`（Down 已应用且 episode 保持）和 `r24-standalone-keyboard-released.png`（trial 结束、Host Up 已接受且 episode 清零），完整未改写导出为 `r24-standalone-keyboard-down-held-up.json`，说明见 `r24-standalone-keyboard-runtime.md`。WPM 虽由导出器标记为 available（0.0302），但本次包含手位校准与长按，不作为性能结果。
- 来源仍为 `software_replay_slider_control` / `software_replay`，`measured_device_input=false`，`automatic_assistance_participated=false`。这证明独立程序实际经过共享 Host 到键盘文本消费者的空间接触链，不证明真实硬件或人体输入。
- 同一独立玩家随后在 Piano / FirstPerson 模式由 `Left.Middle` 空间触碰 D5（object 2014）。未改写导出记录 2 个 NoteOn、2 个终止事件（1 次 Cancelled、1 次 NoteOff）、0 拒绝、0 遗留/活动音符；完整 NoteOff 音长 16.349 秒。两次 onset 间的 127.097 秒包含调试停留，不作重复速度结果。
- 钢琴原始导出 `r24-standalone-piano-D5-contact.json` 共 3,606 条记录；`r24-standalone-piano-D5-held.png` 显示 D5 正保持且活动音符为 1，`r24-standalone-piano-D5-released.png` 显示 NoteOff 后 open/active 均为 0；来源为 software Replay，`measured=false`。

## Windows x64 独立玩家构建

- 只读核对 `ProjectSettings/EditorBuildSettings.asset` 后确认，默认构建列表仍只有 `NeuralifeDemoHub` 与 `PhysicalGraspLab`，没有 DexterousInputLab。该项目级共享文件不在本专项的授权修改路径内，因此保持原样。
- 在专项自有路径 `Assets/VirtualHand/Experiments/DexterousInputLab/Editor/DexterousInputLabStandaloneBuildMenu.cs` 加入 `Neuralife > Experiments > Build Dexterous Input Lab Player...`。入口调用 `BuildPipeline.BuildPlayer` 并显式传入唯一实验室场景，未写共享 Build Settings。
- Unity `2022.3.62f3c1` 导入并编译该 Editor 入口后，构建 `StandaloneWindows64` 成功。初始构建总大小为 `98,689,841` 字节；包含细步进姿势控件的最新构建总大小为 `98,690,353` 字节。Unity Windows 启动器 `.exe` 为 `666,624` 字节（SHA-256 `059C313352892718258A120B87BDC6FC7C23CE67181084ABE14F86F204F5DDDB`）；实际变更的 `Neuralife.VirtualHand.ContactGrasp.dll` 为 `99,840` 字节（SHA-256 `71EF612075CD23D9ED5F0F115D055AAFDD4E20EF8E7DC31F8092B93B65C47D69`）。
- 构建输出位于工作树外：`C:/Users/Ait/Desktop/Neuralife-R24-build-20261208/DexterousInputLab_20261208_023635.exe`。该程序已启动为 `Game04-VirtualHand` 窗口；画面显示双侧 Elena 手、键盘/钢琴/自由练习/视角入口及输入 UI。玩家内置 Screenshot 操作成功写出 PNG，已复制为 `r24-windows-player-launch.png`（SHA-256 `9FCE18611C86DA21C3536FC8FFDE9CF9F3EAF6BDA67B457883EA1D7FA391DDB9`）。
- `r24-windows-player-launch.png` 记录独立程序启动与交互界面就绪；独立程序内的空间键盘 Down/Held/Up 及钢琴 NoteOn/NoteOff 另见上述 standalone 运行证据。不同手指/不同目标的双指文本操作仍由 Editor PlayMode 的 `r24-manual-two-finger-two-target.json` 记录。独立构建只证明本机 Windows x64 软件运行，不证明 HID、XR 手追踪或真实人体动作。
- 构建与运行回执见 `r24-windows-player-build.md`。输出目录保留在工作树外，不纳入 Git。

## GitHub 与 Blackboard 只读复核（2026-12-08）

- GitHub REST 对 `ZZX0109/UnityGame-for-BCI` 的 `codex/h12-005-r24-interactive-input` 分支回报仍在基线 `0265755f4068030ab5a5a85d8bce3363318703aa`（2026-12-07 16:16 UTC）。本次读取时 R24 工作树 HEAD 为 `a544851c261f1193154a398edb0e93067f0447a9`，本地分支比 `origin` 超前 6 个提交；这轮键盘/钢琴运行证据仍只在本地。
- 上一次已核对的 canonical Blackboard/task map 仍是本报告记录的 v3470 与冻结任务 spec SHA-256 `ff5bc9e0089c05b277f86e072434a268d3b21ed1d7250cfc3648778e70b4a082`。本机其他 worktree 可见的 Blackboard 镜像最高为 v1638，控制器报告 `formal_cycle=NOT_STARTED`、`scheduler=NOT_INITIALIZED`、`strict_auth=BLOCKED_NOT_PROVISIONED`；这些旧镜像不是本专项最新 canonical 状态，不据此改变任务映射或当前 SAFE_STOP。
- 通过 GitHub 连接器查询 `ZZX0109/BCI-Game` 的该冻结 spec 和 `ops/virtual-hand-dev/blackboard.md` 返回 404，代码搜索亦无匹配；因此没有从该仓库取得更新的 canonical task map。当前 SAFE_STOP 限制仍然适用：不推送、不合并、不提交 REVIEW_PENDING，Blackboard 状态保持未改。
