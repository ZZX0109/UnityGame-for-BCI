# M01　坐姿踩踏与步态

在 Unity 2022.3.62f3c1 选 `Neuralife/R5/M01`，进入 Play。也可在仓库根目录运行 `dotnet run --project Tools/R5Rehab12 -- M01`，每行输入一个命令。控制台依赖 .NET 8，默认使用合成输入。

## 三分钟演示

选择交替。按住 A 再放开，按住 D 再放开。也可用左踩、保持、抬脚和右侧对应操作。慢放播放合成周期，分开记账。

| 操作 | 终端命令序列 | 预期 |
|---|---|---|
| 示例 | `alternate left hold lift right hold lift` | `pedals_complete` |
| 反例 | `both hold lift loss` | `loss`，不完成 |

示例和反例各从新一轮开始。界面可点击停止、复位或退出，Esc 停止。终端用 `stop`、`reset`、`exit`。中断后必须显式复位。Unity 日志在 persistentDataPath，控制台逐步输出匿名 JSON。个人输入不纳入 Git。

## 模型与限制

坐姿模拟只控制踝角与虚拟足底。脚跟、前掌接触阈值为 4 mm 和 14 mm，至少 90 ms 保持，水平滑移不超过 25 mm。独立趾骨缺测时为空。

[测试报告](TEST_REPORT.md) · [本地验收](../../../LOCAL_VALIDATION.md) · [接入边界](../HANDOFF.md)
