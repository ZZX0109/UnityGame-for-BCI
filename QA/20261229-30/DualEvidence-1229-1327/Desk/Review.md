# 三文件候选 · 端托盘与掌内训练

**该版保留一项全量失败。** 后续的[四文件验证](../Bar/Review.md)增加长方盒交接。两个版本使用相同的 Git 基线，差异分别保留在每批次的 source.patch。

- 源码为 0e32622ae279fec3f7d349266098918447cbbc93 加 [private-desk.patch](../ClockReview/private-desk.patch)。覆盖 HandInputRouter.cs、BilateralTaskMenu.cs 和 InHandOperatorRuntime.cs。测试文件未改。规范化 Git 差异 SHA256 为 `e2e100f3cb0e063d8fe03c8137467a20a7425bfaabc1206d645da4bb18836034`。 [摘要](manifest.csv) · [操作卡](Manual.md) · [GitHub 同源版本](../B-Acceptance.md)。
- [BEdit2](BEdit2/results.xml) 51/51，[BFullEdit](BFullEdit/results.xml) 1171 过、0 败、6 跳。Windows 31 个场景 [0 错误](BSmoke/smoke.log)。[BPlay2](BPlay2/results.xml) 35/35，同一组原为 33/35。两组唯一改变的结果为 CarryByTwoHandles、ContinuousDieRoll，均通过。移动笔和翻骰的最后稳定帧数各为 8。
- [BFullPlay](BFullPlay/results.xml) 424 过、1 败、9 跳。[旧 32 项](old32.csv) 均按完整名称覆盖，本轮 [原 8 项](eight.csv) 在全量与定向均通过，固定腕、G2 网格与倒奶三项的条件变化仍保留。[杯 5/5，交接 8/9](cups_exchange.csv)。原 GitHub 版的跳过项补测只归属原版，不并入补丁版。
- 新失败 DeskExchangeEarlierBoxOpening。2026-12-29 10:13:04 UTC 开始。用左手交接 406 长方盒，接收手闭合 0.40 s 后张开给出手。第 568 步的抓取锚点深度 −0.3435 mm。最后一个可见分离观测是步 598，左手间距 2.751 mm、弹簧 0。释放后的 32 步检查期里，PhysicalGraspLabScenePlayModeTests.cs 第 953 行要求 1 个有效绑定，实际 0。原批次未记录具体丢失步，不把 598 推定为首败步。[单独复测](../BoxBefore/results.xml) 为 3/3，不能消除原全量失败。
- 三文件开关只在平托盘和掌内训练使用，未开启方盒路由。不能从两轮结果直接推定补丁导致方盒失败。单独试用 A 的 fc5b9d97 接收握姿后 [BoxReserve](../BoxReserve/results.xml) 3/3。另一项只在交接长方盒的专用输入路由再启用物理步同步，不改手指目标，分别 [BoxFixed1](../BoxFixed1/results.xml)、[BoxFixed2](../BoxFixed2/results.xml) 都是 3/3。两次有不同数量的物理步，接收前的抓取锚点深度均为 −0.3480 mm。后续选四文件方案，保持原来的交接握姿。

本页的结果仅来自离线仿真。原始记录留本机。候选补丁未改动远端，未合并到 A。