# 运行记录（北京时间）

2026-12-27T13:49:41+08:00 起，启动检查 P00–05。基线见 BASELINES。R6 新分支与 R5 同头，远端尚无 R6。旧回归初跑和修改临时目录后重试退出 1（9 + 11 测试通过后 NuGet-Migrations 锁失败），改在授权环境重试。首位两次 UCI 解析 63196 / 57974 行，缺 7。A01 起步。未完成项见 STATUS。启动时未有可测试的 R6 实现，不追记空提交。

2026-12-27T13:53:37+08:00，干净 ../R5 3fae62b 上 python -B Tools/R5Rehab12/cloud_check.py --scope 第三次退出 0。12/12 M 项，旧证据核对、14 个合成文件、5 个 XML 检查、Python 9/11/11/14/30/21 组全过，未启动 Unity。授权环境解决 NuGet 互斥锁。无原分支改动。

2026-12-27T13:59:57+08:00，阶段记录。7a61156e A01–04、P04 首次保护测试 5/5，e36959b8 实跑 study.py ../cache ../real，退出 0，UCI 尾行修复与时序劣化见 A/README。2f00cc38 数据与面板已读回远端。B01–08 模型、X01 试跑，python -B Tools/R6/check.py --module B --fixtures 6/6，--integration --fixtures 1/1。普通自由刚体为简化对照，未调用 Unity 抓握。下一项 C01。
