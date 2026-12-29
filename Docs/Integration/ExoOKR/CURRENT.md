# B 八项复核

2026-12-29 14:34:42 北京时间。Dual / feature/exo-okr-offline。13:28 GitHub 已确认 edfc11696b4022185220b89b3fcb1033dd812a86，原 40 个本地提交均已推送。新证据根 N 为工程同级 DualEvidence-1229-1327。后续变更本地验证，未改 A。已核对 8 项失败的原始档案，原有已构建入口见下方。

Piano1 键盘 6/6，Return2Play 左右圆柱及右盒 3/3，Four4 托盘通过。Seven3 自由腕和授权网格、Return6 正例与旧倒奶反例分别计。cd2925ef 拇指退让 40 微米，待按原例复核，翻骰继续。当前未签收新全量或人工测试。

## 上一轮冻结交付 · edfc1169

[操作卡](B_MANUAL.md) · [验收与反例](B_ACCEPTANCE.md) · [复算与回退](B_REPRODUCE.md) · [70 项 OKR](OKR.csv) · [装配](B_MECHANICAL.md) · [进度](HOURLY_PROGRESS.md)

2026-12-29 13:25:30 北京时间。Dual / feature/exo-okr-offline。最新研发 602474282232a933318db91fda26ee9162bdbd85，文档提交由 git rev-parse HEAD 确认。GitHub 仍为 4f592722。E 代表工程同级 DualEvidence-1229-0834，V 为 E/Release-a1d56b28。

- 首选 [复核版 Windows](../../../../DualEvidence-1229-0834/Release-a1d56b28/Windows-a1d56b28/Neuralife.exe)，运行时 a1d56b280b87c6ba6e43e793bc3273179d9396ed。原包 E/Windows-4e26fee6 与 12 月 28 日包均保留。编辑器 Unity 2022.3.62f3c1 → Neuralife → 00. Project Dashboard → 外骨骼与遥操作。EX01 采样、EX02 装配、EX03 练习、EX06 复盘、EX07 故障副本。EX04 右手 RH5，EX05 七轴另进原生场景。解析杯独立于 A 的抓取，实际体验、设备、XR 均未验收。
- 最近核对 python -B -m Tools.DualTrack.b_compare，逐项见 V/Ledger。V/BRebuilt 共 19 批正常退出，9 页查看器 E/Recheck-15cd7159/B-Review.html。Test-60247428 双轨 89 过 0 败 0 跳，R6 预检 1632 个路径。E/Delivery 保留 A 核对用的差异补丁。
- V/BEdit2 31/31，V/BPlay2 指定 20/20、扩展 25/26，双手钢琴未过。V/BFullEdit 1163 过 0 败 6 跳，V/BSmoke 31 场景零错误。V/BFullPlay 413 过 8 败 9 跳。与 12 月 28 日的 32 项失败相比，24 恢复，8 仍败，无新增失败。五杯 5/5，交接次数异常的七项 7/7，全部 DeskExchange 8/9，左圆柱仍不稳。见 V/Diagnosis/first-failures.csv。原 PlayMode 9 项跳过均在独立批次过，单手圆柱放置 46/46。BWrap 另用本机许可网格通过。EditMode 另补 1 项，5 项仍缺授权记录。补验不替代全量。

- [A 核对包](../../../../DualEvidence-1229-0834/Delivery/Neuralife-B-Handoff.zip) 不含用户轨迹、受限网格和构建。版本与工作区快照见交接包的 revision.txt。A 本机 fc5b9d97 在 86 个范围内文件上已相同，勿重放历史补丁。仅核对源码，A 仍需检查原生接触和共享测试。GitHub B 分支 13:24 只读核对仍是 4f592722，本轮后续提交只在本地。
- 复测先看 V/Diagnosis/first-failures.csv 和 V/Ledger/old32.csv。沿用 B_REPRODUCE.md 的独立副本，优先按全名复核 DeskExchangeCylinderFromLeft。获准配对与长接触记录到位后再运行 DailyTaskTests 和 HandContactReplayTests。旧 73 mm 与软物例均保留，变节奏对照在 E/Test-60247428/Timing。人工体验留本人操作。