# M12　观察与运动想象

在 Unity 2022.3.62f3c1 选 `Neuralife/R5/M12`，进入 Play。也可在仓库根目录运行 `dotnet run --project Tools/R5Rehab12 -- M12`，每行输入一个命令。控制台依赖 .NET 8，默认使用合成输入。

## 三分钟演示

选择观察、想象或反馈组，切换固定辅助。依次输入静息、闭合、心跳、张开与休息。反例把 STOP 和 CLOSE 放在同一逻辑帧。

| 操作 | 终端命令序列 | 预期 |
|---|---|---|
| 示例 | `feedback assist rest rest rest close beat open rest rest rest rest rest` | `placed` |
| 反例 | `feedback rest rest rest conflict` | `STOP`，不完成 |

示例和反例各从新一轮开始。界面可点击停止、复位或退出，Esc 停止。终端用 `stop`、`reset`、`exit`。中断后必须显式复位。Unity 日志在 persistentDataPath，控制台逐步输出匿名 JSON。个人输入不纳入 Git。

## 模型与限制

v1 逻辑边界为 100、300、500、800、1000 ms。提示与预测字段分开。辅助把圆柱定位偏差缩小 50%，不伪造预测。R4 先验证完整文件，三手路径保持关闭。

[测试报告](TEST_REPORT.md) · [本地验收](../../../LOCAL_VALIDATION.md) · [接入边界](../HANDOFF.md)
