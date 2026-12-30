# 2026-12-29T23:34:38+08:00 北京时间 · B 第十五小时

S　B 远端同步到 deadee28，0e32622a 原测试和补测均已封存。PlayMode 原跳过项在补测通过 9/9，四组圆柱放置 46/46。EditMode 仍缺 5 组验收所需的获准录制。

R / T / P　Desk 三文件候选的托盘与翻骰在全量和复测通过，但原有提前松手方盒全量失去一次抓取。BoxBefore 另测通过，BoxFixed1、BoxFixed2 均为 3/3。四文件候选 desk-bar.patch 增加双手交接长方盒的同步更新。Bar 全量方盒通过，掌内换指步 176 超时。Grip 另加短暂换指后再次请求同一指的伸展限制，原计分与验证样例不变。Grip 的旧数据保护场景无有效约束，Sync 在计算接触误差前应用已路由腕部。Sync 全量 PlayMode 425 过、0 败、9 项另测过。全量 EditMode 1171 过、0 败、6 项中 1 项另测过、5 项缺授权记录。原 8 项在定向与全量通过，其中 3 项改变条件。圆柱用例通过，但 46 次中仅 45 次成功。左手 60 mm 第 4 次第 562 步追踪丢失，563 步恢复并记录 Slip、Interrupted。独立同源 30 次复查列在 SyncRepeat，不覆盖本批。各结果单列，供 A 核对。未操作硬件。

- Desk/BFullPlay　通过 424，失败 1，跳过 9
- BoxBefore　通过 3，失败 0，跳过 0
- BoxFixed1　通过 3，失败 0，跳过 0
- BoxFixed2　通过 3，失败 0，跳过 0
- BoxReserve　通过 3，失败 0，跳过 0
- Bar/BEdit2　通过 51，失败 0，跳过 0
- Bar/BFullEdit　通过 1171，失败 0，跳过 6
- Bar/BWindows　结束，详见 checks.txt
- Bar/BSmoke　退出值 0，31 个场景零错误
- Bar/BPlay2　通过 37，失败 0，跳过 0
- Bar/BFullPlay　通过 424，失败 1，跳过 9
- RingRecheck　通过 1，失败 0，跳过 0
- RingRecheck2　通过 1，失败 0，跳过 0
- RingShort　通过 1，失败 0，跳过 0
- RingControl　通过 3，失败 0，跳过 0
- Grip/BEdit2　通过 51，失败 0，跳过 0
- Grip/BFullEdit　通过 1171，失败 0，跳过 6
- Grip/BWindows　结束，详见 checks.txt
- Grip/BSmoke　退出值 0，31 个场景零错误
- Grip/BPlay2　通过 38，失败 0，跳过 0
- Grip/BFullPlay　通过 424，失败 1，跳过 9
- Epoch　通过 1，失败 0，跳过 0
- Sync/BEdit2　通过 51，失败 0，跳过 0
- Sync/BFullEdit　通过 1171，失败 0，跳过 6
- Sync/BWindows　结束，详见 checks.txt
- Sync/BSmoke　退出值 0，31 个场景零错误
- Sync/BPlay2　通过 39，失败 0，跳过 0
- Sync/BFullPlay　通过 425，失败 0，跳过 9
- Sync/BR2　通过 1，失败 0，跳过 0
- Sync/BSignals　通过 4，失败 0，跳过 0
- Sync/BSurvey　通过 1，失败 0，跳过 0
- Sync/BCyl0　通过 1，失败 0，跳过 0
- Sync/BCyl1　通过 1，失败 0，跳过 0
- Sync/BCyl2　通过 1，失败 0，跳过 0
- Sync/BCyl3　通过 1，失败 0，跳过 0
- SyncRepeat/BCyl3　已启动
