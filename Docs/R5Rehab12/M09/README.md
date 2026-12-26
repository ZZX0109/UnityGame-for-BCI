# M09　模拟卧室控制

在 Unity 2022.3.62f3c1 选 `Neuralife/R5/M09`，进入 Play。也可在仓库根目录运行 `dotnet run --project Tools/R5Rehab12 -- M09`，每行输入一个命令。控制台依赖 .NET 8，默认使用合成输入。

## 三分钟演示

选择灯、窗帘或电视，指定开或关，再确认。请求中与已回读分开。断线后显示未知，重连须重新选择。

| 操作 | 终端命令序列 | 预期 |
|---|---|---|
| 示例 | `lamp on confirm tick curtain on confirm tick tick tick tv on confirm tick tick finish` | `readback_complete` |
| 反例 | `lamp on confirm offline tick finish` | `no_ack`，不完成 |

示例和反例各从新一轮开始。界面可点击停止、复位或退出，Esc 停止。终端用 `stop`、`reset`、`exit`。中断后必须显式复位。Unity 日志在 persistentDataPath，控制台逐步输出匿名 JSON。个人输入不纳入 Git。

## 模型与限制

进程内设备延迟分别为 100、300、200 ms；超过 800 ms 回执作废。会话和序号联合去重。意图仅对已指定动作做确认。无家庭网络或设备写出。

[测试报告](TEST_REPORT.md) · [本地验收](../../../LOCAL_VALIDATION.md) · [接入边界](../HANDOFF.md)
