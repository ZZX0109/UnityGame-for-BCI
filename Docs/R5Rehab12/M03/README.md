# M03　躯干与伸手轨迹

在 Unity 2022.3.62f3c1 选 `Neuralife/R5/M03`，进入 Play。也可在仓库根目录运行 `dotnet run --project Tools/R5Rehab12 -- M03`，每行输入一个命令。控制台依赖 .NET 8，默认使用合成输入。

## 三分钟演示

选择同一个中距目标，分别用伸臂、前倾或转身到达；接触、提起、回位。再用仅头手查看指标降级。

| 操作 | 终端命令序列 | 预期 |
|---|---|---|
| 示例 | `mid reach touch lift home` | `returned` |
| 反例 | `near head touch` | `no_contact`，不完成 |

示例和反例各从新一轮开始。界面可点击停止、复位或退出，Esc 停止。终端用 `stop`、`reset`、`exit`。中断后必须显式复位。Unity 日志在 persistentDataPath，控制台逐步输出匿名 JSON。个人输入不纳入 Git。

## 模型与限制

分解式为胸骨平移 + 初始腕臂随体旋转的位移 + 剩余相对伸展。比较向量和的残差，不把各段长度相加成比例。目标命中与提起分离。

[测试报告](TEST_REPORT.md) · [本地验收](../../../LOCAL_VALIDATION.md) · [接入边界](../HANDOFF.md)
