# 北京时间 · 里程碑及小时自检

## 2026-12-28 14:26 开工，14:37 接手核对
S01 原统一版 dd37fb1d 预检通过 1488 路径，专属分支 ebcae2e9 新增 4 项检查通过。仓库 324 分支，对旧矩阵新增统一分支，变更两条 R4 来源。关联仓库 16 分支 main 6b1bc2f0。未动其他本地未推送提交，工作树与引用详见 status.txt、worktrees.txt、branches.txt、github.txt。R/T 未启动，P 登记历史 42 失败和 8 跳过，未重新计分。S06 在 ebcae2e9 加入 ab85acb6 测试，重握释放 72/128 旧确认，4e1ec846 的源码结果 0/128，141 检查全通过，复握证据 108 例无计时差。见 motor-red.log、motor-fixed.log。R4 原报告缺 penetration，interaction-short.log。Unity 在线取包停滞，锁文件核对相同后用统一版 Library 中 3aa3e62bff 缓存，独立 DualBase 执行五个杯测试。下项核实结果与原断言。

## 2026-12-28 15:03 入口里程碑
S06 从 905ebe85 补齐穿入与边界拒绝，消融 36/36 与 48/48 错误，修复后各 0，日志 depth-ablation、interaction-fixed。统一基线左右杯与取消 0/5，修复初始垫位、腕位和关节求解后 20fbe601 在 cupsClean.xml 为 18/18。131039 滑移减小但终点误差从 2.394 增至 5.253 mm，旧默认不变。
R 2198 条肩肘工况记录，9 个高目标的 Trim/Settle/Fast/Bounded 为 8/8/9/3。原按需在 2530 ms 失支撑，限速候选另列。T 在 f715e7d8 对原五条自由腕 5/5，联臂起点 3/5，全程 1/5。45c0207b 多起姿无恢复也无回退，首次失败第 18、366、20、18 帧。包覆回位 13.986 mm 未通过。见 armPlay0、armPlay1。
P 在 4b213501 的 Acceptance 首轮 315 次，空杯正常 9/9，其他物体正常 0/36，故障组完成 0/270。ui1.log 两尺寸脚本通过。c4eade9f 新菜单定向 EditMode 2/2、PlayMode 1/1、scenes1 通过，Unity 全量已启动，另建干净验证副本跑 R6。编辑器改写的 XR、ProjectSettings 与材料待退出后隔离。上游按开工快照，未推送。下一步补小物体、故障与历史输入验证。
