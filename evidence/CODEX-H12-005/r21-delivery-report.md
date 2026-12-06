# Neuralife Dexterous Input Lab · R21 本地交付记录

## 基线与提交

- 工作区：`C:\Users\Ait\Desktop\Neuralife-worktrees\codex-h12-005-r21-20261207`
- 分支：`codex/h12-005-r21-20261207`
- 冻结开发基线：`a6dca7cee0e91fe4f3ac79532394edae5ee8ebd0`
- 授权 R20 参考：`a0fb6473cadd44de2255b57c502783893540dea2`
- R21 实现提交：`988e3eae3e135bf0c6558cd0ec9ced0833175e90`
- 基线、SHA-256、Unity GUID、受保护文件归属记录：`r21-baseline-manifest.json`

本提交只在独立 R21 工作区中。主仓库和原 H12-005 候选工作区未修改。

## 本轮实现

- 在 `DexterousInputLabBridge` 中加入仅限 DexterousInputLab 场景的未测量软件 Replay 接触授权；场景停用时撤销授权。它继续使用既有 Host、Router 和 Host 所有的接触状态机。
- 修复实验室场景中 54 个键盘/功能键/钢琴目标的解析深度：解析盒从 10 mm 增至 12 mm，目标父物体下移 1 mm、可见子物体上移 1 mm。54 个可见子物体世界位置与触键顶面保持不变；另一个非键位几何目标未改。场景 GUID `5053926e37dd97a4fa50a582b95bf0e9` 和 `.meta` 均保持不变。
- 试次导出现在包含有效的开始/结束计时；键盘模式输出 CER/WPM，钢琴模式将键盘 CER/WPM 明确标成 `not_applicable_mode`。
- 扩展定向 PlayMode 验收，记录空间键盘/钢琴输入、原始事件、手指身份、音符起止与重复间隔，并生成运行相机截图。

## 调用链

`InteractiveHandPoseController` 软件姿态源 → 既有 `XRHandsPoseProvider` / `HandInputRouter` / 左右 Elena `HandRigDriver` → 实际 Elena 指尖骨骼 → `ElenaSkinContactSampler` → 唯一 `HostContactBatchRouter` drain → `VirtualHandHost` 与 Host 自有 `FingerContactStateMachine` → 公共 `FingerContactEvent` → 既有键盘消费者 `DexterousInputLabBridge` 或钢琴消费者 `PianoLabSceneDriver`。

本轮没有新增 `VirtualHandHost`、`HandInputRouter`、骨骼驱动器、公共接触状态机或物理抓握系统。测试确认场景内只有一个 Host、一个 Router、两个既有手部 rig 和每帧一次 Host drain。

## 验收结果

Unity `2022.3.62f3c1`，定向 PlayMode XML：`r21-integrated-playmode-r12.xml`。

| 用例 | 结果 |
| --- | --- |
| 单 Host 接触链、30 个键盘目标、24 个钢琴键、三种模式与两种视角 | 通过 |
| 右手中指空间触碰 Q 并释放 | 通过 |
| 左拇指按住 Shift、右小指触碰 A，独立 episode 输出大写 A | 通过 |
| 左右手十根手指逐个触碰同一个 Q 目标 | 通过 |
| Q、Space、A、Backspace 长按及自动重复、Enter 换行 | 通过 |
| 左手无名指空间触碰 C4、软件音源启动并释放 | 通过 |
| 同一 C4 快速重复触键并记录间隔 | 通过 |
| 双手同时演奏 C4/E4 和弦并分别释放 | 通过 |

最终回执：**8/8 passed，0 failed，0 skipped**。键盘函数键导出最终文本为 `q\n`，参考文本相同，CER 为 0，WPM 为 26.02。十指样例记录十个身份各一次、最终文本 `qqqqqqqqqq`。C4 快速重复间隔为约 36 ms；双手和弦两次起音相差约 0.108 ms。钢琴单音导出各有一次 NoteOn 和 NoteOff。

## 运行证据

- 键盘空间触键：`r21-keyboard-spatial-contact.png`
- Shift+A 双指组合：`r21-keyboard-shift-combo.png`
- 钢琴 C4 空间触键：`r21-piano-spatial-contact.png`
- 十指身份事件：`r21-ten-finger-identities.json`
- 键盘功能键及重复事件：`r21-keyboard-function-keys.json`
- 单音、重复音、双手和弦：`r21-piano-single-note.json`、`r21-piano-repeated-note.json`、`r21-piano-bimanual-chord.json`
- 键盘字母和 Shift+A：`r21-keyboard-spatial-input.json`、`r21-keyboard-shift-chord.json`

上述 JSON 都标记 `measured_device_input=false`、`automatic_assistance_active=false`，来源为 `software_replay_slider_control`。它们是软件运行记录，不代表真实硬件输入或真人运动。

## 未完成事项与能力边界

- 这是一轮可编译、可运行的 R21 集成增量，不是整个专项最终验收。十指都实测了同一个 Q 目标，也用不同手指验证 Q/A、功能键和钢琴目标；尚未穷举每根手指对全部 30 个键位的组合。
- 钢琴场景配置了 24 键，本轮实测 C4、E4、重复触键和双手和弦；没有逐键验收全部 24 个音，也没有在外接扬声器上进行听感验收。PlayMode 中验证了生成的 C4 `AudioSource` 正在播放。
- 失追/恢复、来源切换、显式取消、过期或非法事件、异常时钟、所有模式切换期间的接触竞态，以及真实 HID/PICO/OpenXR/EEG/EMG 输入仍需单独验收。
- 姿态由自动化驱动软件 Replay 控制器完成；这验证了真实 Elena 指尖骨骼经过公共接触链的空间输入，但不是人工现场操作测试。
- 短试次 CER/WPM 是实验室软件指标，不是人的熟练速度、临床阈值或康复效果。

## 任务映射与审查状态

本轮对应 H12-103 功能键/Shift/重复输入、H12-106 十指身份接线、通用空间键盘消费者、钢琴多指输入以及事件数据导出。完整资产、输入消费者去重和所有权核查见 `r21-baseline-manifest.json`。

明确结论：**当前不能进入统一生产版本**。本次基线读取到管理员映射 `CODEX-H12-005` 为 `BLOCKED v4`，正式周期为 `SAFE_STOP`。因此只完成隔离工作区本地提交，没有通过管理员网关提交 `REVIEW_PENDING`，也没有合并生产分支或启动暂停周期。
