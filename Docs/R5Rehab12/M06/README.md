# M06　虚拟轮椅路线记忆

在 Unity 2022.3.62f3c1 选 `Neuralife/R5/M06`，进入 Play。也可在仓库根目录运行 `dotnet run --project Tools/R5Rehab12 -- M06`，每行输入一个命令。控制台依赖 .NET 8，默认使用合成输入。

## 三分钟演示

先用示范，方向键上、右、右，回车取杯，左、左、下返回。复位后复行，最后试绕行。可在死路退回，重定位使本轮无效。

| 操作 | 终端命令序列 | 预期 |
|---|---|---|
| 示例 | `guide north east east pick west west south` | `returned_with_cup` |
| 反例 | `detour north east` | `blocked`，不完成 |

示例和反例各从新一轮开始。界面可点击停止、复位或退出，Esc 停止。终端用 `stop`、`reset`、`exit`。中断后必须显式复位。Unity 日志在 persistentDataPath，控制台逐步输出匿名 JSON。个人输入不纳入 Git。

## 模型与限制

按原点、门宽和地标构图。轮椅宽 0.68 m，两侧各留 0.05 m，节点预留 1.5 m 转向空间，Dijkstra 使用相同通行约束。无提示模式隐藏目标高亮和路线。

[测试报告](TEST_REPORT.md) · [本地验收](../../../LOCAL_VALIDATION.md) · [接入边界](../HANDOFF.md)
