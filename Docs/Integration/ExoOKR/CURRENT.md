# B 上肢与手部 · 软件交接

[操作卡](B_MANUAL.md) · [验收与反例](B_ACCEPTANCE.md) · [复算与回退](B_REPRODUCE.md) · [70 项 OKR](OKR.csv) · [装配](B_MECHANICAL.md) · [进度](HOURLY_PROGRESS.md)

2026-12-29 11:34:38 北京时间。Dual / feature/exo-okr-offline。本地研发 f0769859e3d42b4518834b893630560e8635524a，文档头由 git rev-parse HEAD 取得。GitHub 4f592722。E 为工程同级 DualEvidence-1229-0834。新运行时 a1d56b280b87c6ba6e43e793bc3273179d9396ed。测试副本 DualWin。旧版 E/Windows-4e26fee6/Neuralife.exe 已通过 31 场景启动，新增 EX07 副本仅见复核版。

- Unity 2022.3.62f3c1 → Neuralife → 00. Project Dashboard → 外骨骼与遥操作。EX01 记录、EX02 装配、EX03 手动空杯、EX06 同源对照。杯子为独立代理。EX04 与 EX05 另看 RH5 和七轴。人工和设备待验。
- 上次成功命令 python -B -m Tools.DualTrack.b_station，Test-f0769859/station/station.csv。双轨 87 项过，0 败，0 跳。R6 预检通过。新版九页离线查看器 E/Recheck-15cd7159/B-Review.html。
- 4e26fee6 完整 BFullPlay 411 过 10 败 9 跳，B-ledger 旧 32 恢复 24，8 仍失败，无遗漏。新增 A1_Lid 和 DeskExchangeBoxFromRight。两项早期优先回归均过。杯 5/5，DeskExchange 8/9。下一步保存余下的生成轨迹，使用隔离副本验证 a1d56b28，分别报告共享失败。
