# M07　辅助交流板

在 Unity 2022.3.62f3c1 选 `Neuralife/R5/M07`，进入 Play。也可在仓库根目录运行 `dotnet run --project Tools/R5Rehab12 -- M07`，每行输入一个命令。控制台依赖 .NET 8，默认使用合成输入。

## 三分钟演示

选鼠标，驻留至少 500 ms 后在原格按空格确认，再点朗读。也可逐格扫描、选定、确认。编辑框作用于扫描格或第一格，复位会清除本轮编辑。

| 操作 | 终端命令序列 | 预期 |
|---|---|---|
| 示例 | `hold hold hold hold hold hold confirm speak` | `display_only` |
| 反例 | `hold hold hold away confirm speak` | `no_confirmation`，不完成 |

示例和反例各从新一轮开始。界面可点击停止、复位或退出，Esc 停止。终端用 `stop`、`reset`、`exit`。中断后必须显式复位。Unity 日志在 persistentDataPath，控制台逐步输出匿名 JSON。个人输入不纳入 Git。

## 模型与限制

2×2、3×3 两版面。新进入与保留范围不同，超过 150 ms 间断清空，离开 220 ms 后重臂。语音走本机 SAPI，缺失时只显示。记录仅存短语编号。

[测试报告](TEST_REPORT.md) · [本地验收](../../../LOCAL_VALIDATION.md) · [接入边界](../HANDOFF.md)
