# B 双轨验收进度 · 2026-12-29 16:02 北京时间

分支 feature/exo-okr-offline，冻结源码 0e32622ae279fec3f7d349266098918447cbbc93，Unity 2022.3.62f3c1。本轮证据根 N 为工程同级 DualEvidence-1229-1327。原始信号、手部记录、网格与 Windows 包仅留本机。B 专项使用原操作卡，完整对比待补测后归档。无实体运动控制，无人体试验。

|来源|结果|
|---|---|
|N/BFullEdit|1171 过、0 败、6 跳，BR2 另过 1 项。其余 5 项缺获准记录|
|N/BFullPlay|425 过、0 败、9 跳。相对上轮 430 项，新增 4 项，无删除，无原通过项退化。五杯 5/5、交接 9/9|
|N/Test-0e32622a 与 BEdit2|离线 92 过，搬运 540 组复算，定向 EditMode 51/51|
|N/BWindows|Windows 构建成功，BSmoke 启动 31 个场景，0 错误。人工体验待本人操作|

原 8 败中的钢琴、托盘、翻骰、移笔、左圆柱在原输入下通过。翻骰 90.35°，顶面 3，移笔 64.56 mm，各稳定 8 步。翻骰对接触敏感，失败的试验分支及测量保留。下列三项不计作原条件恢复。

- 固定腕 73 mm 回位仍受阻。桌面自由腕松手落稳后按接触检查转 −24°，不改变七轴限制。新场景可切回固定腕并重置。
- WrapEvidence 通过编辑器环境变量 NEURALIFE_G2_GEOMETRY 只读加载经校验的本机 G2Geometry.bytes。未把网格写入工程或 Windows。
- 倒奶历史记录 2079 帧无双手握持意图重叠，按现行规则不计分。CaptureUnsupportedPourMustNotScore 保留原输入。CapturePourControlReplay 新录双手输入再独立重演，286 mL，洒出 0，未放宽正式计分。

复算与证据对照见 [小时记录](HOURLY_PROGRESS.md)、[开源依据](REFERENCES.md)。A 对照所需 B 增量在 edfc1169 到 0e32622a 之间。N/Delivery 中的补丁仅供差异核对。A 已有部分功能，并在修改 BenchView.cs，不应整包覆盖。

## 上一轮冻结交付 · edfc1169

[操作卡](B_MANUAL.md) · [验收与反例](B_ACCEPTANCE.md) · [复算与回退](B_REPRODUCE.md) · [70 项 OKR](OKR.csv) · [装配](B_MECHANICAL.md) · [进度](HOURLY_PROGRESS.md)

2026-12-29 13:25:30 北京时间。Dual / feature/exo-okr-offline。最新研发 602474282232a933318db91fda26ee9162bdbd85，文档提交由 git rev-parse HEAD 确认。GitHub 仍为 4f592722。E 代表工程同级 DualEvidence-1229-0834，V 为 E/Release-a1d56b28。

- 首选 [复核版 Windows](../../../../DualEvidence-1229-0834/Release-a1d56b28/Windows-a1d56b28/Neuralife.exe)，运行时 a1d56b280b87c6ba6e43e793bc3273179d9396ed。原包 E/Windows-4e26fee6 与 12 月 28 日包均保留。编辑器 Unity 2022.3.62f3c1 → Neuralife → 00. Project Dashboard → 外骨骼与遥操作。EX01 采样、EX02 装配、EX03 练习、EX06 复盘、EX07 故障副本。EX04 右手 RH5，EX05 七轴另进原生场景。解析杯独立于 A 的抓取，实际体验、设备、XR 均未验收。
- 最近核对 python -B -m Tools.DualTrack.b_compare，逐项见 V/Ledger。V/BRebuilt 共 19 批正常退出，9 页查看器 E/Recheck-15cd7159/B-Review.html。Test-60247428 双轨 89 过 0 败 0 跳，R6 预检 1632 个路径。E/Delivery 保留 A 核对用的差异补丁。
- V/BEdit2 31/31，V/BPlay2 指定 20/20、扩展 25/26，双手钢琴未过。V/BFullEdit 1163 过 0 败 6 跳，V/BSmoke 31 场景零错误。V/BFullPlay 413 过 8 败 9 跳。与 12 月 28 日的 32 项失败相比，24 恢复，8 仍败，无新增失败。五杯 5/5，交接次数异常的七项 7/7，全部 DeskExchange 8/9，左圆柱仍不稳。见 V/Diagnosis/first-failures.csv。原 PlayMode 9 项跳过均在独立批次过，单手圆柱放置 46/46。BWrap 另用本机许可网格通过。EditMode 另补 1 项，5 项仍缺授权记录。补验不替代全量。

- [A 核对包](../../../../DualEvidence-1229-0834/Delivery/Neuralife-B-Handoff.zip) 不含用户轨迹、受限网格和构建。版本与工作区快照见交接包的 revision.txt。A 本机 fc5b9d97 在 86 个范围内文件上已相同，勿重放历史补丁。仅核对源码，A 仍需检查原生接触和共享测试。GitHub B 分支 13:24 只读核对仍是 4f592722，本轮后续提交只在本地。
- 复测先看 V/Diagnosis/first-failures.csv 和 V/Ledger/old32.csv。沿用 B_REPRODUCE.md 的独立副本，优先按全名复核 DeskExchangeCylinderFromLeft。获准配对与长接触记录到位后再运行 DailyTaskTests 和 HandContactReplayTests。旧 73 mm 与软物例均保留，变节奏对照在 E/Test-60247428/Timing。人工体验留本人操作。