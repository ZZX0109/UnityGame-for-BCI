# R72 A6 — 上肢目标到达实验室

## 基线与边界

- Unity worktree：`C:\Users\Ait\Desktop\Neuralife-worktrees\Game03-upper-limb-r72-task-lab-20261207`
- 分支：`codex/upper-limb-game03-r72-task-lab`
- 基线：R71 `30e059953749ca6a07c1c9aa106c55aeda85bf8a`
- Blackboard：v3290，SHA-256 `d977c7f1b45e0c9f483ffc303f00306ddac5d3aa6babf659b8b500f245ae3f23`
- 本轮只新增 `Assets/UpperLimbTaskLab/` 和 `evidence/R72/` 下文件；原始 StreetCrossing 场景、人体/手 Prefab、Host、Router 和共享运行时没有写入。受保护 integration/fullbody-game03 的 HEAD 仍为 `b8fbd433c06519ba95c3847d489f25c5e634d4ac`；状态清单从 R72 基线时 66 项变为当前只读核查的 32 项，差异记录在 [当前状态快照](protected-integration-status-current.txt)。R72 没有向该工作区写入，变化来源不在本轮控制范围。
- 管理调度器在正式周期 72 小时截止后已停止；本轮没有认领正式周期、推送、合并或提交审核。

## 实现与调用链

`UpperLimbTaskLabSceneBuilder` 将已保存的 Game03 `StreetCrossingScene` 复制成独立 `UpperLimbTaskLab` 场景，再添加一个实验室驱动器。场景构建器要求源场景中恰好有一个启用且配置完整的 `StreetCrossingFullBodyBinding`，不会保存源场景。

运行时调用链：

1. `StreetCrossingFullBodyBinding` 使用现有 Game03 全身 Prefab、Elena 手 Prefab 和既有上肢运行时接线。
2. `UpperLimbTaskLabDriver.Start` 等待该绑定就绪，取得唯一的 `BilateralUpperLimbController`，创建左右腕目标标记并把它们接入现有空间目标字段。
3. 位置/旋转控件分别更新身体局部米制目标和腕部目标姿态；`Reach selected` 调用既有 `TryReachSpatialTarget`，由原控制器完成目标跟随与 IK。目标距身体参考点超过 0.85 m 时在实验室边界处钳位。
4. 手部通道和释放分别走现有 `TrySetHandControl`、`CancelHandControls`；本轮只显示通道序号，没有推断通道的解剖含义。
5. 坐/站、第一人称/外部观察和实验重置调用现有身体控制器/绑定；记录通过原有 `UpperLimbTraceRecorder` 写入 JSONL。

未新增 Host、Router、骨骼驱动器或公共接触/抓握状态机。场景运行时测试确认 Host、Router、全身姿态控制器和双侧上肢控制器各一个。

## 验证

- Unity Editor 2022.3.62f1c1 可视导入日志记录了 `UpperLimbTaskLab.Runtime.dll` 与 `UpperLimbTaskLab.Editor.dll` 的编译步骤，没有记录 `error CS`。完整编辑器日志含大量复用 StreetCrossing 音频脚本空引用信息，已另行记入限制。
- 完整新增文件差异：[source.diff](source.diff)；当前程序集编译记录：[unity-compile-receipt.txt](unity-compile-receipt.txt)。
- PlayMode 最终回执：[r72-playmode-final3.xml](r72-playmode-final3.xml)，1/1 通过。测试加载新实验室场景并通过已保存人体 Prefab 的实际绑定控制左右腕目标，验证双侧命令、坐/站切换及恢复、一个手部通道输入和释放，并通过共享记录器写出 183 行轨迹。
- 量化结果：左侧单独移动 `0.01689 m`，右腕漂移 `0 m`；右侧单独移动 `0.01806 m`，左腕漂移 `0.00137 m`。这些是 Unity 软件仿真测量，阈值沿用既有 R71 软件独立性参考，不是临床标准。
- 轨迹：[最新 JSONL 记录](traces/upper-limb-v5-20261207T040743430Z-a2d0a38ea7a541aaae3cae5d61b33337.ndjson)。指标：[r72-playmode.json](r72-playmode.json)。
- 没有 R72 EditMode 测试 XML。本轮的 PlayMode XML 来自截图按钮/编辑器菜单增补之前；随后 Unity GUI 导入编译了当前 Runtime 与 Editor 程序集，但没有为这些 UI 增补重跑 PlayMode。

## 运行画面与失败案例

- 可视 Unity 编辑器确实加载并运行了独立场景；场景显示 Game03 街景和现有街景任务 UI。PlayMode 测试另外证明实验室驱动器接到了实际人体 Prefab。
- `ScreenCapture.CaptureScreenshot` 的批处理调用没有生成 PNG。实验室已增加 **Capture runtime screenshot** 按钮：编辑器下目标路径为 `evidence/R72/upper-limb-task-lab.png`，构建版写入持久化目录；但本轮中 Unity 界面被用户当前的文件管理器窗口遮挡，截图交互未完成，所以该 PNG **不存在**。JSON 中的 `capturePath` 是请求路径，不是文件存在证明。
- 首轮 PlayMode 在全身姿态切换断言处失败；最终测试先读取实际初始姿态，再验证切换、恢复，并以运行态结果作判断，最终回执通过。
- 可视运行时复用的 `StreetAudioController.Update` 在第 71 行抛出 `NullReferenceException`（`game.Traffic.Active` 遍历路径）。该共享 StreetCrossing 代码不属于 R72 所有权范围，本轮没有修改。

## 能力边界与结论

这是 A6 中可交互目标到达/双侧独立控制的增量，不是完整上肢底座的最终交付。没有新增手指解剖映射、物理抓握、任务序列数据集或硬件输入，也没有 EditMode XML、落盘运行截图或真人验证。它证明可在现有 Game03 人体 Prefab、Elena 手和已验收控制链上运行软件目标到达并记录运动轨迹；不能证明真实人体运动或康复效果。

**结论：可作为独立研发增量保存；尚不满足统一生产版本验收。** 受正式周期停止状态约束，本轮只允许本地提交，不能据此进行生产合并或 REVIEW_PENDING 提交。
