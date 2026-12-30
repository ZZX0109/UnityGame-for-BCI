# A 接入说明 · B 穿戴与助力

启动 Windows-8e51be20/Neuralife.exe，在「外骨骼与遥操作」里选 EX02 专项 → 打开三维穿戴预览，或 EX06 专项 → 助力策略实验 → 动作停滞 → 重算所选合成场景。目录为本机 B-Wear-1229。未推送或合入其他工作树。

## 边界与最小依赖

- 补丁以 deadee288a16e9e9239496283f6b6d20144ae70f 为基线，含 9 个本地提交至 8e51be204fb1b07ee2440d6bf41fdcb76bd1cb62。见 [提交历史](history.txt) 与 [逐文件清单](source.csv)。[增量](BWear.patch) SHA256 为 fc5896fc918ffd3f338cd28c59af8cf3a02e73125fbc22fbbef6f566d86b6bb2。A 对照为 Opt 的 5e68521ac3fb7b958b3538f706191bc7d68f5cdf。本次 28 个新增路径，3 个已有路径基线相同，检查时均无工作区差异。只读 git apply --check 在该快照上通过，未执行应用。A 若已前移请再核对，不覆盖其现有更改。
- 变动限定在 Assets/VirtualHand/Experiments/R6 内。运行时沿用 Neuralife.R6，测试添加既有 Neuralife.InspireG2 依赖。无新软件包。保留 BWearRig.asset 与 .meta，UpperLimbBareArmLabRig.prefab 引用 GUID 为 9fca00ec05ef4dfd847be36f2f30edbc。保留项目 Elena 右手、前臂、原生标定和许可。保留 Resources/BWearStudio.shader。无须导入新网格。截图按 Elena FF CC BY-SA 4.0 署名。
- BPractice 负责可关闭入口。BWearPreview.Pose 将 20 通道和腕姿应用到独立副本，BBrace.Follow 只读取姿态。EX06 的 BStudy.FromVerified 只接受能从原始字节复算的记录。BStudy.Example 为合成场景，View 的 1 / 2 分别给出原计时或进展按需与无助力的对照。本轮不修改 A 菜单、持有权、输入路由、统一计分或实际执行器。不叠加前版同步补丁。

## 复现与回退

先在空闲、干净的验证副本运行 `git apply --check "补丁路径"`，确认 31 项后再应用，在 Unity 2022.3.62f3c1 进行复核。现有 EX 原始手测包继续独立保留。若要从已应用的独立副本撤回，先核对无其他编辑，再使用 `git apply --reverse --check "补丁路径"` 和对应的 reverse 操作。禁止在 A 工作树批量还原。

- 在仓库根运行 `python -B -m unittest Tools.DualTrack.test_b_pour`。给每个 Unity 批次选择新的本机空目录。命令模板见 [定向编辑器](../Landing/command.txt)、[全量编辑器](../FullEdit/command.txt)、[运行回归](../WearPlay/command.txt)和[Windows](../Build/command.txt)。模板中的工程、日志和输出路径须换为验证副本与新目录。不要复用原证据目录。
- EditMode 时将 B_WEAR_OUT 环境变量设为当前批次的新本机空目录，BWearBaselineTests、BWearPreviewTests、BWearReturnTests、BStudyTests 会输出记录、图、逐帧 CSV 和指标。PlayMode 的 BWearDeskTests 覆盖页面重开。WrapEvidence 仅在单独的本机授权条件下使用 NEURALIFE_G2_GEOMETRY，缺少合法文件留作未测。NL21_ADL 指向新建的 ADL 输出目录。Windows 构建前清除上述几何变量，NEURALIFE_UNIFIED_EXE 指向新建目录中的 Neuralife.exe，执行既有 UnifiedBuild.Windows。启动检查见 [Smoke](../Smoke/command.txt)。
- 交接包包含 B 增量、图与紧凑统计，原始日志、XML、逐拍原始记录、构建包和本机许可网格均在原授权工作站。离线打开 Wear.html 需保留相对目录。原始证据链接仅在本机完整目录有效。按需核对 [任务和反例](../Review.md)。
