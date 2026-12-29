# B 上肢与手部 · 软件交接

[操作卡](B_MANUAL.md) · [验收与反例](B_ACCEPTANCE.md) · [复算与回退](B_REPRODUCE.md) · [70 项 OKR](OKR.csv) · [装配](B_MECHANICAL.md) · [进度](HOURLY_PROGRESS.md)

2026-12-29 13:02:15 北京时间。Dual / feature/exo-okr-offline。最新研发 602474282232a933318db91fda26ee9162bdbd85，文档提交由 git rev-parse HEAD 确认。GitHub 仍为 4f592722。E 代表工程同级 DualEvidence-1229-0834，V 为 E/Release-a1d56b28。

- 首选 [复核版 Windows](../../../../DualEvidence-1229-0834/Release-a1d56b28/Windows-a1d56b28/Neuralife.exe)，运行时 a1d56b280b87c6ba6e43e793bc3273179d9396ed。原包 E/Windows-4e26fee6 与 12 月 28 日包均保留。编辑器 Unity 2022.3.62f3c1 → Neuralife → 00. Project Dashboard → 外骨骼与遥操作。EX01 采样、EX02 装配、EX03 练习、EX06 复盘、EX07 故障副本。EX04 右手 RH5，EX05 七轴另进原生场景。解析杯独立于 A 的抓取，实际体验、设备、XR 均未验收。
- 上次成功命令 python -B -m Tools.DualTrack.b_study。V/BRebuilt 共 19 批正常退出，9 页查看器 E/Recheck-15cd7159/B-Review.html。Test-60247428 双轨 89 过 0 败 0 跳，R6 预检 1632 个路径。E/Delivery 保留 A 核对用的差异补丁。
- V/BEdit2 31/31，V/BPlay2 指定 20/20、扩展 25/26，双手钢琴未过。V/BFullEdit 1163 过 0 败 6 跳，V/BSmoke 31 场景零错误。V/BFullPlay 413 过 8 败 9 跳。与 12 月 28 日的 32 项失败相比，24 恢复，8 仍败，无新增失败。五杯 5/5，交接次数异常的七项 7/7，全部 DeskExchange 8/9，左圆柱仍不稳。见 V/Diagnosis/first-failures.csv。补验进行中，不能替代全量。
