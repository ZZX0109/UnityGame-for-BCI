# NL-OTH 云端开发记录

时间均为北京时间 UTC+8。2026-12-27 01:00 接续研发，01:01 完成任务登记。每小时读取最新检查点，未运行时不补造实验。独立工作树 /workspace/NL-OTH，分支 r4/interaction-tool-haptics。远端 r3/b-desktop-1710 与审查 SHA 6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5 相同，工作树初始干净。历史为浅获取。未发现适用的 AGENTS.md、NLObjectLab、NLToolLab、餐夹、镊子或匹配的公开可见 PR。无法读取其他电脑上未推送的开发。

初检确认场景 PhysicalGraspLab.unity 具有桌面和手臂绑定。新入口计划为 Neuralife / R4 / Open Interaction Lab，由原场景生成副本。Unity 2022.3.62f3c1，Test Framework 1.1.33，XR Hands 1.4.0、OpenXR 1.11.0、PICO 固定 Git 引用。云端缺 Unity Editor、可用授权和 PICO 实机，无 /dev/dri。初始功能缺口为候选等分时按编号决定、没有双夹头关系和分区反馈证据。

- O 复用 PhysicalGraspLabDriver.TickManualMode → StepManualGrasp → executor.PhysicsStep → ManualGraspDesk.ObserveGrasps → ManualStepCompleted。ContactGrasp 可选选择器只收窄既有合格接触。原托盘双持及交接仍归 BimanualGraspCoordinator。
- T 用同一组动态物体，夹头接触同物后受限约束。分离松夹与松柄。对照 KitchenCut 现有方向、刃高、向下轨迹、SkinVolumeGuard 和 AssessmentTransfer 的结算限制。
- H 只读分区接触，默认无输出，区分请求、模拟、驱动和实测。复核 Runtime/Feedback/FeedbackCommand.cs。保存 nl-lab/1 事件与独立反馈记录。

## 2026-12-27 01:03:29 · baseline · 检查点 6ffc1f0

python Tools/R4Interaction/baseline.py 通过 3 项结构检查，0 失败。O/T/H 均处于宿主核查阶段。接下来验证候选顺序与稳定结算。

## 2026-12-27 01:12:34 · objects · 检查点 b805b15

O 已增加场景副本菜单、同一步接触筛选、单刚体物体、三种布局、手动面板和按需导出。dotnet run --project Tools/R4Interaction/Check.csproj 通过 210 个断言，python Tools/R4Interaction/baseline.py 通过 3 项。首次 C# 9 编译 CS0188 已修复。临时 .NET 兼容编译在补齐缺失的外部 API 替身后 0 错误，3 项旧代码警告。无 Unity 物理运行。T 下一步接夹头实碰，H 待实现。

## 2026-12-27 01:15:19 · tools · 检查点 848f8f0

T 接入夹柄、可动双夹头、限力约束、餐盘和两种行程。dotnet run --project Tools/R4Interaction/Check.csproj 通过 278 个断言。python Tools/R4Interaction/kitchen.py 从两个 Git 版本抽取实际 KitchenCut 判定段，标量输入下刀刃均切 1 次，刀背、失去持柄、悬停均为 0。兼容编译 0 错误。尚未运行碰撞、装盘或实际切片。O 保持已有入口，H 下一步接入。

## 2026-12-27 01:18:27 · feedback · 检查点 2f679e2

H 复用 FeedbackDispatcher 和 RecordingFeedbackSink，分开视觉、模拟和能力受限的显式 XR 请求。掌面只读已烘焙快照，缺失不赋强度。dotnet run --project Tools/R4Interaction/Check.csproj 通过 299 个断言，含 4 条同输入合成条件记录。兼容编译 0 错误，3 项旧代码警告。无控制器测试、无实测力。O/T 待物理回归，接下来补报告校验与 Unity 测试源码。

## 2026-12-27 01:25:13 · regression · 检查点 7eabc74

O 已补同款杯换手、空挥推碰、失追与计分保护，T 增加连续越沿检查，H 失焦与暂停停止。python Tools/R4Interaction/check.py 通过 6 项结构检查、308 个 C# 断言、4 个合成条件、7 个损坏流反例及 4 组双版本切片判定。python -m pytest -q 通过 275 项，181 个子测试通过，1 个插件弃用警告。新增 EditMode 与 PlayMode 测试，跨程序集 .NET 兼容编译 0 错误，Unity 仍未运行。git diff --check 通过。下一步整理交接，复核启动、停止与事件日志。

## 2026-12-27 01:27:31 · guard rim crossing and discard stale jaw contacts · 检查点 f0e8a52

复查发现夹头批次跨步、已越沿物体出盘后重新计分及柄接触无效的风险。已增加碰撞步新鲜度、丢失支撑保护和独立装盘资格，显示最近提示。python Tools/R4Interaction/check.py 通过 310 个断言、6 项结构检查及所有事件与切片对照。python -m pytest -q 再次通过 275 项，含另列的 181 个子测试，1 警告。兼容编译 0 错误。下一步完成最终核查和验收说明。

## 2026-12-27 01:29:56 · document local acceptance and recovery · 检查点 3ebeca0

本轮终检，启动约 29 分钟。工作树 /workspace/NL-OTH，分支 r4/interaction-tool-haptics，代码检查点 3ebeca01f097072f60e654ab05cf622c163690f6。已执行 git status --short --branch、git rev-parse HEAD、git diff --stat、git diff --check 及全基线差异检查。仅余本次新增验收文档待提交。远端桌面基线仍为 6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5。python Tools/R4Interaction/check.py 复跑退出 0，6 项结构检查、310 个断言、4 条合成试次、7 条损坏反例、4 类双版本切片对照通过，0 失败、0 跳过。O/T/H 代码与测试源码已交付。Unity、实际手动试次、原五任务物理回归、交接、掌内、VR、控制器和 Win64 待本地验收。未满一小时，未补造巡检。已登记逐小时任务，计划 02:01 起复查。恢复先核验 HEAD、工作树和远端，按 HANDOFF.md 恢复工具链。下一次优先审查夹持清理、接触可视化和 12 件布局性能，检查新证据并复测。
