# R23 并发键盘输入尝试记录

## 基线

- 独立工作区：`C:\Users\Ait\Desktop\Neuralife-worktrees\codex-h12-005-r23-20261207`
- 分支：`codex/h12-005-r23-20261207`
- R23 起始候选：`a26d9c25560fcf24f28fe853aa7ed6b260e10d77`
- 授权 R20 基线：`a0fb6473cadd44de2255b57c502783893540dea2`
- 资产、GUID、归属及 Blackboard 快照：[r23-baseline-manifest.json](r23-baseline-manifest.json)

## 失败与修正

1. 初次空间控制回归未形成两次按下：[playmode-retry XML](r23-concurrent-keyboard-playmode-retry.xml)。运行时指尖受姿态平滑影响，没有同时到达两个目标；后续改为双手同帧移动到目标点，避免把控制滞后误判成键盘消费者失败。
2. 双手 Host 接触已建立，但字母仍未写入：[playmode-final XML](r23-concurrent-keyboard-playmode-final.xml)。诊断记录显示接触事件进入公共 Host，却被既有字母接入层拒绝。
3. 几何诊断确认真实根因：[geometry-diagnostic XML](r23-concurrent-keyboard-geometry-diagnostic.xml)。键盘板面法向坐标约为 `n=-0.0062m`，略超出冻结的 `±0.006m` 分类带；键盘目标中心位于 `-0.006m`，使 Host 可确认的皮肤接触点落在分类带之外。拒绝是正确的边界行为，不能通过放宽分类阈值或改写事件点绕过。
4. 将 30 个键盘目标（A–Z 和四个功能键）的接触体积中心沿板面法向上移 `0.001m`，同时反向调整可见子物体局部位置，使键面世界位置不变。目标碰撞盒继续使用已验收的 `0.012m` 高度，公共状态机、分类器及 ±6mm 阈值未改。校准后首次回执通过：[calibrated XML](r23-concurrent-keyboard-calibrated.xml)。
5. 清除测试中的临时诊断输出后再次运行，最终定向回执仍为 Passed：[最终 XML](r23-concurrent-keyboard-final.xml)。同一场景中左手食指触发 A，右手中指触发 L；两者并发保持、释放，导出结果为 `al`，最大并发 episode 数为 2。

## 运行器记录

Unity PlayMode 测试运行器写出了最终 Passed XML 和 `RunFinished` 关闭回调。用于等待 Unity 进程的 PowerShell 包装器在编辑器关闭阶段未返回；确认日志已保存且 Unity 进程已结束后，我中断了等待包装器。因此包装器退出码为 1，但它不是 Unity 测试结果；本记录不声称取得 Unity 原生进程退出码。以 NUnit XML 中的 Passed 结果作为本轮测试回执。
