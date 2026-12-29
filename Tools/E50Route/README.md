# E50 × M06 去程练习和离线核对

在独立终端先看 M06 的去程，隐藏示范，输入自己记住的方向和物品。接着在 Unity 或 Windows 的 E50 室内场景驾驶。结束试次后，用同一个终端读取该次记录。工具只在本机读取日志并显示汇总，不启动场景、改写驾驶输入或操作实体设备。练习模式的题图可从终端滚动历史找回，只适合练习。

## 人工入口

1. 在 E50 工程根目录运行 `dotnet run --project Tools/E50Route -- practice`。需要交互式终端，项目目标为 .NET 8。记住图后按键，输入动作，Enter 确认。
2. 在独立的轮椅场景选择 E50，按 [驾驶说明](../../Docs/Wheelchair/E50/Guide.md) 从起点通过门口、右转、停稳、取杯、离桌并倒车。终端无实时提示。原始路线、桌面计分与停车条件不变。
3. 结束并保存试次，在终端粘贴包含 `session.json`、`drive.csv`、`input_sources.csv` 和 `events.csv` 的本机目录。留意输出里的 Trial、Build 和设备来源，确保选择的确为本次 E50。手工指定的目录和作答只在当前进程组合，无法证明同一操作者或操作顺序。

本机仅有 .NET 10 运行时时，本次使用 `$env:DOTNET_ROLL_FORWARD='Major'`。已缓存目标包的机器可以先离线还原。

~~~powershell
dotnet restore Tools/E50Route --source "$HOME/.nuget/packages" -p:NuGetAudit=false
$trial = '../E50-C-1229/Candidate/Evidence/Approach/center-387'
dotnet run --no-restore --project Tools/E50Route -- test $trial
dotnet run --no-build --project Tools/E50Route -- score $trial
dotnet run --no-build --project Tools/E50Route -- example $trial
~~~

`test` 要求合成的 387 步三杯纠错记录。其余驾驶数据用 `score`。没有作答时 `recall` 保持 null。`example` 使用一条固定的合成作答，标记为 fixture。测试不可代替真实记忆评估。

## 统计范围

- **无提示复行**使用原 R5 `Navigation(0)`、E50 和 recall 模式，经过 `Step`，每次作答递增一个逻辑毫秒。RouteEdits 是回忆方向与 Demo 去程的最少增、删、改数。WrongTurns 采用图任务自身的远离目标次数，WrongObjects 为取错物品次数。GraphRefusals 包含图上的拒绝，分列几何接触与策略余量拒绝。回忆错误不从摇杆推测。
- **连续驾驶**以原始 `physics_us` 连接驱动、来源和事件，要求同 trial、同输入来源、连续步长和有序事件。仅接受 indoor-3、E50 预览宽度和原泊位。按实际固定步长反算时间允许 1 µs 的整数舍入。OrderedOutbound 只核对过门、首次朝东前行、停稳的先后。朝东前行用与 90° 的最短角差不超过 15°、速度超过 0.02 m/s 的有效帧，这是观察指标，不修改停车规则。ReverseAfterTable 要求离桌后授权且出现负速度。
- **独立指标**包括选错杯、放错垫、已放置数、车身受阻开始次数、首次 DOCKED 的位置和航向误差。初始门宽的 M06 余量只用 `ChairFootprint.SideGap` 和原策略核对。门宽中途改变时 InitialDoorPolicy 仍只表示初始条件。右侧安装与 XR 配置分列，实际来源见 Devices。
- **范围限制**为 M06 去程与单门室内场景的顺序对照。两者地图和长度不同。未把 M06 的绕行或回家边映射成室内连续轨迹。未测试真人记忆、头显显示或临床效果。多人或盲评需要 A 协调在场景中绑定试次和作答票据。

## 本次开发验证

本机 `E50-C-1229/Candidate/M06` 记录了 RouteTest.log 七项通过、RouteExample.json 和 RouteScore.json。开发期间的合成鼠标 387 步任务有 2,968 帧，6.20 秒过门，11.42 秒首次朝东前行，15.30 秒停稳，泊位误差约 0.00329 m、航向误差约 0.299°。车身受阻 0 次，放错垫 1 次，纠正后放稳 3 杯并倒车。另在本机副本中分别替换首个事件的试次 ID、删除一个驾驶帧，均按预期返回 1，详见 RouteBadSession.log 和 RouteFrameGap.log。开发日志的 SHA 为工作树基线，最终构建及新 XML 按当次交付单独核对。
