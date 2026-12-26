# NL-OTH 云端开发记录

时间均为北京时间 UTC+8。2026-12-27 01:00 接续研发，01:01 完成任务登记。每小时读取最新检查点，未运行时不补造实验。独立工作树 /workspace/NL-OTH，分支 r4/interaction-tool-haptics。远端 r3/b-desktop-1710 与审查 SHA 6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5 相同，工作树初始干净。历史为浅获取。未发现适用的 AGENTS.md、NLObjectLab、NLToolLab、餐夹、镊子或匹配的公开可见 PR。无法读取其他电脑上未推送的开发。

初检确认场景 PhysicalGraspLab.unity 具有桌面和手臂绑定。新入口计划为 Neuralife / R4 / Open Interaction Lab，由原场景生成副本。Unity 2022.3.62f3c1，Test Framework 1.1.33，XR Hands 1.4.0、OpenXR 1.11.0、PICO 固定 Git 引用。云端缺 Unity Editor、可用授权和 PICO 实机，无 /dev/dri。初始功能缺口为候选等分时按编号决定、没有双夹头关系和分区反馈证据。

- O 复用 PhysicalGraspLabDriver.TickManualMode → StepManualGrasp → executor.PhysicsStep → ManualGraspDesk.ObserveGrasps → ManualStepCompleted。ContactGrasp 可选选择器只收窄既有合格接触。原托盘双持及交接仍归 BimanualGraspCoordinator。
- T 用同一组动态物体，夹头接触同物后受限约束。分离松夹与松柄。对照 KitchenCut 现有方向、刃高、向下轨迹、SkinVolumeGuard 和 AssessmentTransfer 的结算限制。
- H 只读分区接触，默认无输出，区分请求、模拟、驱动和实测。复核 Runtime/Feedback/FeedbackCommand.cs。保存 nl-lab/1 事件与独立反馈记录。

## 2026-12-27 01:03:29 · baseline · 检查点 6ffc1f0

python Tools/R4Interaction/baseline.py 通过 3 项结构检查，0 失败。O/T/H 均处于宿主核查阶段。接下来验证候选顺序与稳定结算。
