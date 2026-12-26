# M04　左右空间搜索

在 Unity 2022.3.62f3c1 选 `Neuralife/R5/M04`，进入 Play。也可在仓库根目录运行 `dotnet run --project Tools/R5Rehab12 -- M04`，每行输入一个命令。控制台依赖 .NET 8，默认使用合成输入。

## 三分钟演示

先设桌面、货架或坐姿观察，选无提示、边缘或音频，再呈现。看左、看右、转头或遮挡，按档位确认或触碰。用下一项保留遗漏。

| 操作 | 终端命令序列 | 预期 |
|---|---|---|
| 示例 | `show left touch show right touch show right touch show left touch` | `search_ended` |
| 反例 | `show cover left touch` | `fixation_or_mode`，不完成 |

示例和反例各从新一轮开始。界面可点击停止、复位或退出，Esc 停止。终端用 `stop`、`reset`、`exit`。中断后必须显式复位。Unity 日志在 persistentDataPath，控制台逐步输出匿名 JSON。个人输入不纳入 Git。

## 模型与限制

相对身体与屏幕的方位分开，屏幕角为身体角减头向。±45° 范围、4° 命中窗。左右位置配对，侧别由种子奇偶翻转。只用可见有效的机会计算遗漏。

[测试报告](TEST_REPORT.md) · [本地验收](../../../LOCAL_VALIDATION.md) · [接入边界](../HANDOFF.md)
