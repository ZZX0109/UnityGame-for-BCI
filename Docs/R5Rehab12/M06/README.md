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

复位后、第一次移动前，可点「Orbit」或「E50 预览」，也可先输入 `orbit` 或 `e50`。例如 `e50 guide north east east pick west west south`。开始移动后更换车型须复位。M06 独立选择车型，不读取室内驾驶试次或设备。

M06 与室内驾驶共用 [ChairFootprint.cs](../../../Assets/Neuralife/Wheelchair/Geometry/ChairFootprint.cs) 的车型预设。Orbit 默认宽 0.68 m。E50 的 0.64 m 是未标定预览值。图上每条边只按正对、居中通过计算。开口小于或等于车宽会触发 `geometry_contact`。开口大于车宽但单侧间距不足 0.05 m 时，M06 按任务策略拒绝并记录 `clearance_policy`，不计为碰撞。临时封路仍记录 `blocked`。记录中的 `widthM`、`edgeSideGapM`、`sideMarginM` 单位均为米。

节点假设有 1.5 m 转向空间。Dijkstra 使用同一套通行约束，复行模式隐藏目标高亮和路线。没有在此图上模拟车身转动、斜穿门框或脚踏的扫掠范围。这些测试由室内驾驶场景负责。所有门宽仅供软件复现。

## 车型回归

在仅有 .NET 10 的 Windows 环境，可在当前 PowerShell 会话设置 `$env:DOTNET_ROLL_FORWARD='Major'` 后运行 `dotnet run --project Tools/R5Rehab12 -- test M06`。本轮运行使用 SDK 10.0.403、.NET 10.0.14，结果为 100 项断言通过，包含示例与反例各重复三次、两种车型、临界接触、余量不足、独立切换和复位限制。编译目标仍为 net8.0。

[测试报告](TEST_REPORT.md) · [本地验收](../../../LOCAL_VALIDATION.md) · [接入边界](../HANDOFF.md)
