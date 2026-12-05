# CODEX-H08-112 接触区域公共契约

基线：`b7da37e`（已验收 GLM-H08-101 sidecar；由 R20 `a0fb647` 快进）。工作区 `agent/codex-h08-112-ready-20261205`。

新增 `FingerContactRegion`：`Unknown=0`，其余为 `Tip/Pad/Side/DistalPhalanx/MiddlePhalanx/ProximalPhalanx/Palm`。旧样本与旧事件没有该字段时为 `Unknown`；不修改旧字段值、事件类型或顺序。区域只代表皮肤几何推断，不升级 `FingerContactTruthSource`，不代表肌力。

状态机在 Contact、Down、Held、Up、Cancel 中传播区域。对象切换时旧 episode 的 Cancel 保留旧物体区域、接触点与真值来源，新 episode 使用新样本。失追时 Cancel 保留最后有效区域；离开接触区时 Up 保留最后接触区域。非法枚举样本在改变时间戳或事件之前拒绝。

Unity 2022.3.62f3c1 `-batchmode -runTests -testPlatform EditMode`：新契约定向 7/7、原 FingerContactStateMachine 20/20、ContactDifferentialContract 12/12，三次进程退出码均为 0。准确过滤器、XML SHA-256 见 `results.json`；日志保存在本机 `%TEMP%/codex-h08-112-logs`，不把大日志重复提交。`git diff --check` 通过。

Elena sidecar 的 `SkinRegion` 枚举顺序不同，因此必须按明确名称映射，不能强转数字；测试逐项验证同名标签。后续 GLM-H08-103/GLM-H09-110 消费区域时再将实际候选写入样本。本任务没有建立第二个接触采样器、状态机或真值来源。
