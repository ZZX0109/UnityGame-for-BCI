# M05　隐藏手与位置再现

在 Unity 2022.3.62f3c1 选 `Neuralife/R5/M05`，进入 Play。也可在仓库根目录运行 `dotnet run --project Tools/R5Rehab12 -- M05`，每行输入一个命令。控制台依赖 .NET 8，默认使用合成输入。

## 三分钟演示

选同侧或双侧，依次参考、隐藏、匹配。点采样或右移 30 mm，再确认、揭示。显示扰动在参考前选择，还原可立即关闭。

| 操作 | 终端命令序列 | 预期 |
|---|---|---|
| 示例 | `mirror show hide match x confirm reveal` | `revealed` |
| 反例 | `show hide loss confirm` | `loss`，不完成 |

示例和反例各从新一轮开始。界面可点击停止、复位或退出，Esc 停止。终端用 `stop`、`reset`、`exit`。中断后必须显式复位。Unity 日志在 persistentDataPath，控制台逐步输出匿名 JSON。个人输入不纳入 Git。

## 模型与限制

偏移 30 mm、缓冲延迟 200 ms 和 1.2 倍幅度互斥。采样与显示位姿分开，匹配误差取原始位姿。隐藏期不绘制参考、轮廓或调试点。

[测试报告](TEST_REPORT.md) · [本地验收](../../../LOCAL_VALIDATION.md) · [接入边界](../HANDOFF.md)
