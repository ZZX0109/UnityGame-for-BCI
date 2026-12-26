# M10　面部动作反馈

在 Unity 2022.3.62f3c1 选 `Neuralife/R5/M10`，进入 Play。也可在仓库根目录运行 `dotnet run --project Tools/R5Rehab12 -- M10`，每行输入一个命令。控制台依赖 .NET 8，默认使用合成输入。

## 三分钟演示

中立后张口、闭口、微笑、抬眉。试左侧、右侧、镜像和冻结；遮挡时对应曲线缺口。慢放可回看关闭与张开。

| 操作 | 终端命令序列 | 预期 |
|---|---|---|
| 示例 | `neutral jaw neutral smile brow left freeze end` | `comparison` |
| 反例 | `neutral hide end` | `missing_channels`，不完成 |

示例和反例各从新一轮开始。界面可点击停止、复位或退出，Esc 停止。终端用 `stop`、`reset`、`exit`。中断后必须显式复位。Unity 日志在 persistentDataPath，控制台逐步输出匿名 JSON。个人输入不纳入 Git。

## 模型与限制

程序化网格含下颌、左右嘴角与左右眉。姿态补偿使用头姿逆变换。以中立面部尺度归一化，低置信区不评分。无任何相机读写。

[测试报告](TEST_REPORT.md) · [本地验收](../../../LOCAL_VALIDATION.md) · [接入边界](../HANDOFF.md)
