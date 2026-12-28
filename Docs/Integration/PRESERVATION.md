# 统一工程增量与原版对照

仅本地分支 integration/neuralife-preserve-1228。原工程 Unified-1228 的 dd37fb1dfa4c0840642c12521e3835feb44036b8 与 Win5 保持原位。Windows 运行源码 7b7992803e2a3aa1ba30dfd0671fe0a0156644b7，Unity 2022.3.62f3c1。详细记录置于 D:/NeuralifeQA/NextEvidence，含本地回放，不随源码分发。

## 从哪里开始

- 打开同级 Unified-Next 工程，使用 Neuralife → 00. Project Dashboard。或执行 NextEvidence/Release/Launch-Neuralife.cmd，F1 返回，切换前先保存。不要单拷 exe。本机脚本只给本次进程设置 STUDIO_PYTHON 与 STUDIO_SIGNAL。异机使用参见 Tools/EEGStudio/README.md。
- 七轴仿真在 RH5 灵巧手 → 机械臂联动。独立脑电工作站在 EEG Studio · 离线，默认等待开始。启动器使用通用代理外形，详细几何仅在获准的本机副本验证。未打包外部解释器、个人记录与厂商网格。
- 双腕在 Neuralife → VR → 双腕截面标定与检查。左右独立，只有实测宽度与厚度且确认 40 mm 截面才应用。旧存档不自动套用。双手掌面和对侧前臂的显示修正排在日常任务接触与物权判定之后，避免反馈改写观测。
- Windows 可在隔离干净的工程副本设置 NEURALIFE_UNIFIED_EXE 为新的绝对输出路径，批处理执行 UnifiedBuild.Windows。Unity 的 PICO 包解析首次网络中断，使用已锁定 3aa3e62bff 的本地副本验证，另从 Library/PackageCache 验证正常清单解析。没有修改版本锁。
- ADL-Next.apk 为 4feab4fe 的 PICO 五任务，com.neuralife.dailyhands.adl5 1.0.3，arm64-v8a。后续改动为桌面目录及编辑器检查。包与签名校验见 apk-check.txt，未装机。Windows 清单见 Release.sha256。

## 恢复边界

|来源编号|集成情况|
|---|---|
|W74、W76|补齐男女可编辑模型、骨骼表、构建脚本和轮椅腕带工具。沿用统一版五份 FBX 与公共贴图。|
|W20、W58、W85|补圆柱边缘仅三角面相交反例、H10 旋转审查与桌面菜单检查。未更改抓握物理门槛。|
|W22、W91|双腕个性化，掌面与前臂穿插显示限制。保留现有追踪时钟与任务判定。|
|W14、W17|显式预测接收与诊断、历史双批次校验和原子暂存、手套标定及报告。|
|W21、W77|RH5 七轴仿真和 EEG Studio，接入编辑器和 Windows 目录。|
|其余|未把早期肩部截断、DIP 推断草案、旧版 IK、冻结刚体、禁刀具碰撞、改托盘力及旧版启动器覆盖到现有模块。原树或备份保留，未宣称等价。|

## 同输入验证

|项目|实测结果及本机证据|
|---|---|
|Unity 资产与导航|menuAudit.log 核查 41 个场景及预制件，13 个入口名称、提示和文件一一对应。后台窗口不重绘，初版 Menu.png 为黑图，desktopSmoke.log 两次均报 31 个零矩形。将同一套 IMGUI 检查移至编辑器真实 Layout / Repaint，31 个按钮均有面积、互不重叠。未做真人点击验收。|
|EditMode|base.xml、finaledit.xml 分别通过 1137 和 1224，各有同一项 Explicit 未执行。给 NEURALIFE_R2_INPUTS 提供归档 4 源 × 5 任务，单独点名 MatchedVirtualBench，两版通过，20 份输出逐字节一致。按名称去重 1138 → 1225，全通过。edit-compare.csv。|
|PlayMode 定向|suite.txt 筛选，首次 114 → 116 项，同为 11 失败、2 跳过。恢复 Evidence/Wheelchair 与通过 stage_sdk_history.py 校验的 R09、R10，设置 NL_REQUIRE_EEG=1，补测 extraBase、extraNext 各 12 项全通过。其中 5 项轮椅、2 项历史包补齐，其余增加覆盖。armproxy 另测 8 项。按完整名称去重，代理网格基线 119 项中 113 通过，候选 128 项中 122 通过。共同用例无缺项、无通过转失败。见 proxy-compare.csv 和 core-compare.csv。未重跑历史全部 PlayMode。|
|保留失败|代理网格 HandSyncPlay.WrapEvidence，RealElenaBonesUsePerLaneAuthorityAndOneWriterPerFrame，CylinderRotation_TwoAxesAreFingerDrivenInsideWristBound，FingerTransfer_RebasesOnceAndKeepsOneBinding，DeskExchangeBallFromLeft 和 DeskExchangeBallFromRight。单跑手指控制仍超限，数值波动，不能据此宣称改善。详细网格两版交集 5 项通过，含 WrapEvidence，mesh-compare.csv 单列。|
|桌面与生活任务|FinePinch 和固定腕移球预设通过。倒奶 253 mL、洒出 0 mL，切土豆 3/3，瓶盖 3 圈、46.2 mm，套笔帽和托盘各两次达标。五项提前中断测试通过。碰撞记录仍有非零深度，见 coreNext.log。预设成绩不能代替自由手动能力。|
|VR 与信号|同一 596 行合成关节重放前后 contact.csv 一致。公开历史 EEG 预测通过 SDK 驱动虚拟模型，R09 / R10 各 10681 / 11369 行记录与原版逐字节相同。另用 EEG Studio 的 80 个合成块观察闭合、反向以及异常停动。无设备控制。|
|脚本|Assessment06 15，R2 34，Glove 3，EEGHand 与 EyeTracking 282 加 189 子测通过。合成输入、历史信号和实机数据严格区分。|
|Windows|releaseSmoke.log 32 个场景加载并返回主页，11 项切换和倒奶结算，0 项运行错误。复现用 -neuralifeSmoke 及未存在的绝对目录。ReleaseShots 为相机画面，不含 IMGUI。|

## 保留及恢复

本机 worktrees-reviewed.csv 按最初 91 棵逐项登记。原 68 棵有 Git 可见变更，14262 个变动路径按原始字节进入 Restore/编号.zip，旁存 JSON 记录来源与 SHA-256。保留未通过核查、仍在开发或需设备验证的工作树。只移除 W52、W53、W56、W79–W84。每棵从原始索引、变更及忽略文件重建后全量比较，共 35262 个文件。分支未移动，额外引用存放于 refs/neuralife-archive/20261228。详见 retired.csv。

在 NextEvidence 下可执行 python -B Restore/recover.py W81 D:/NeuralifeQA/Recovered-W81，将该编号在新目录恢复至游离 HEAD 并核对摘要。目标路径必须不存在。其他编号保留原树，不能用旧版文件覆盖当前开发目录。回退产品直接使用 Unified-1228 和 Win5。
