# R6.1 交接与冻结起点

北京时间 2026-12-27 14:36:46 接续。当前环境无 R6 写入进程或未提交的 R6 工作。三条旧工作区保持原状。首次读取远端 7b52d069517f6cbc1d50abadf2e22ef0201637e4。旧 HANDOFF 的 Q03 未关闭。期间观察到远端 e512f07、d670fc2、e09b7e7，先保留并快进。R61_BASE_SHA=e09b7e78dc250409f5764e615972f0eedd7d5692。旧 65 项表不改。初始单调时钟按接续时间折算约 51747 s，首个检查点 15:36:46 +08:00。

- Linux Python 3.12，numpy 2.3.5、SciPy 1.17、sklearn 1.8.0，.NET SDK 8.0.428。无 Unity 2022.3.62f3c1 及 PICO。7b52d06 的 check.py --preflight、--all --report ../R61-before 和标准 discover 分别通过，47 个 Python、92 条 Chromium 内容加载路径。d670fc2 的 discover 48 项。首次 .NET 受 NuGet-Migrations 互斥锁阻止，授权重试 Tools/R6/core_check.py 20 项和独立 3fae62b 的 python -B Tools/R5Rehab12/cloud_check.py --scope 退出 0。纯 C# 与 Editor 分列。
- d670fc2 运行 python -B Tools/R6/check.py --real ../R61-cache --report ../r61q/real，原 13 份输入字节数与摘要一致，原 A/E 回归退出 0。数据来自 ../DATASETS.md。初次 ASF HTTP 503，按文档用 fairmotion 的 e400e564 Git 对象复原精确字节。已见数据一律回归。
- 用 link_study.measure 对 65000、65011、65020、65041、65013、65002 原样重算，六份完整记录与 X 归档相同。X04 65000、X01 和 X03 65011、X02 65013 均缺失败原因，X03 65002 为 hole_offset。实验侧 X05 六例均 early_closure。修复前 test_r61 2 个行为失败（fixture 会话复用、静息空原因）和 2 个缺入口错误。运行 python -B Tools/R6/historical.py ../historical.json 复现同输入前后记录。historical.json 另报 120 个输入、所有策略对和配对区间。65000 的早闭仍中止，禁止将原意图续发。X04 与 X05 失败交集 31，没有因果结论。
- 新开发输入在生成前扫描已有 seed，原区段 62000–67999 不再用作确认。真实原始数据和逐帧导出保存在仓库外。

## 第二次续作起点

2026-12-27T19:18:23+08:00，单调时钟 68644.27 s。接续分支 r6/six-modules 本地及远端均为 e6db6a9c9a0b07ba0bcadc964ec50488132d1326。main 观察值 a73a3a6c4997540851325afaa478188d5fd33781。工作树干净，无旧实验运行或待回收。读取上一轮交接、状态、巡检和冻结协议，空档不补写。初检 --all 为 94 个 Python、63 个独立 C# 检查和 92 个浏览器变体。X05 65000 两组均提前闭合，2700 ms 中止。开发和确认分开落盘至仓库外 r61deep。新引擎对照只改夹具和控制逻辑，复用 R5 样本生成器。详见 [八项实测](DEEP.md)。

## 第三次续作起点

2026-12-27T23:21:03+08:00，单调时钟 83204.28 s。r6/six-modules 远端与本地均为 7527ae3c80852395ec8e12e5d2f92bc7afc7c37e，工作树干净，未发现上一轮待写入的同一实验。main 为 a73a3a6c4997540851325afaa478188d5fd33781。前一轮交接至恢复间未运行巡检，不补写空档。恢复检查 X05 种子 65000 双臂在 2700 ms 中止，双层翻页 203 案 17255 步无分歧。起点全量检查 105 个 Python、124 项纯 C#、92 个 Chromium 回放变体。新数据与独立种子见 PROTOCOL.md、DATASETS.md。

## 第四次续作起点

2026-12-28T01:30:27+08:00，单调时钟 90967.71 s，r6/six-modules 本地和远端 58f11c25a928a658bc4bd908c5ad14cd6d5f3527，工作区干净，main a73a3a6c4997540851325afaa478188d5fd33781。已检查交接与实验进程。恢复检查重跑 preflight、65000 X05、Guard 和 TransferPilot confirm。无运行中的旧试次。接续 D16 原表面重物、E13/E16、U13 原生接触。首个整点为 02:30:27 +08。
