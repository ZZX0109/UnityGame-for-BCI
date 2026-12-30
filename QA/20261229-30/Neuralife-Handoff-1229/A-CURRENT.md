## A Windows 候选 · WinA3 · 12 月 29 日 17:21

**可用回放说明**　[本机统一入口](../A-Week-1229/启动%20Neuralife.lnk) · [操作卡](../A-Week-1229/演示卡.html) · [七段录像](../A-Week-1229/演示回放.html) · [验收记录](../A-Week-1229/演示与验收.md)

本轮工作树 A-Sim-1229，qa/neuralife-a-isolated-1229 @ 106fce62647f4da84f4ae0628b7141caa86b888f。34 场景和 EX01–07 入口通过，E50 模拟鼠标双件全程连续三次、半单 Esc 另开、单杯及推盒均已验证。切土豆预设完整三片及松手。真人手测待做，禁止实体出力。现有 Opt、各专项和旧包均保留。

冻结版全量 EditMode 1349 通过、0 失败、1 跳过。PlayMode 536 通过、18 失败、16 跳过。十场交接复核通过。另有后继本地提交 3be97272 保护超时未清手重抓，早餐专项 10+16 通过，未打入 WinA3。演示使用鼠标。参见[本地备份](../A-Week-1229/Neuralife-WinA3-106fce62.zip)。

## 12 月 29 日 A 演示整合时段

16:44 起在已有 A-Sim-1229 的独立 Library 串行跑首轮和同版回归、构建。请保留 Opt 和 A-Sim-1229 给 A，其他专项使用各自工程和证据目录。首个 Windows 包与验收放在 A-Week-1229，继续保留旧 win5。

# A 共享整合交接 · 2026-12-29 10:10 本机时间

<!-- Neuralife A Dec29 begin -->
## 当前可运行的桌面候选 · win5

**2026-12-29 16:03 GitHub**　[优化分支](https://github.com/ZZX0109/UnityGame-for-BCI/tree/optimization/hands-unified-1228) 已从 08c3dcdd 快进 94 个提交至 [5e68521a](https://github.com/ZZX0109/UnityGame-for-BCI/commit/5e68521ac3fb7b958b3538f706191bc7d68f5cdf)，main 仍为 a73a3a6c。win5 软件包的构建源仍是 892934e6。额外两项为切片凸包诊断及微小偏移保护，详见[复核](../A-Verify-1229-1008/回归核查.md)。隔离树、并行未提交内容、本地回放与运行包未推送。[核验记录](../A-Verify-1229-1008/github-1603.txt)

- 唯一推荐的包源为 optimization/hands-unified-1228 @ 892934e6ff59d32292a3ae97c90d0e3222228b44。工程 %USERPROFILE%/Desktop/Brain-computer Rehabilitation/Opt。桌面启动 34 个场景无报错，含 EX01–07、E50 与 Orbit、经典和早餐重开、回手动抓握。完整开发树以 Git 当前 HEAD 及待提交清单为准，快照包保留独立状态。人工未测。[启动](../A-Verify-1229-1008/启动与验收.md) · [联动实录](../A-Verify-1229-1008/联调演示-station4.html) · [程序](../A-Verify-1229-1008/win5/Windows/Neuralife.exe)。
- B 已接入 a1d56b28 的复算和故障副本及 60247428 的离线工具，EX01–07 已挂接，策略只进入本机仿真。C 选择接入至 21314bbd，E50 v2.1 未标定与 Orbit 保留。D 初始版本见 DReview，后按 02dc8841 接入 E50 的 B 单杯、K 拨盒和 L 双件，保留原联动会话与许可字段。合成输入与实际指腹抓取不能相互替代。
- 全量结果见 [回归复核](../A-Verify-1229-1008/回归核查.md)。892934e6 同源 EditMode 1345 过、0 败、1 跳，PlayMode 530 过、19 败、16 跳。原 505 个通过项全部仍过。首测使用已归档 win5，Opt 另有 7 份源码和 4 份资料在全量运行期间写入。
- A 独立核对在 A-Sim-1229，使用 qa/neuralife-a-isolated-1229 @ aef047ad，未并回 Opt，仅验证 ArmFit 七个文件在统一版与本机外置细网格下的行为。没有实体指令或设备连接。细网格不能分发，QA 分支不代表新发布许可。[隔离版 70 项](../A-Verify-1229-1008/armJointFinal/tests.xml) 含原 37 项联调，69 过、1 败、0 跳，固定腕回位仍差 13.986 mm。
- A 在 Opt 独立 Library 串行做专项、全量及构建，以 Temp/UnityLockfile 和实际进程为准。其他对话使用各自工程，勿写 Opt。事件样本在 A-events.jsonl。原始记录保留在各模块，跨域映射与限制见验收说明。以下 10:10 内容是开始时快照。
<!-- Neuralife A Dec29 end -->

唯一候选 %USERPROFILE%/Desktop/Brain-computer Rehabilitation/Opt，optimization/hands-unified-1228，起点 124675aca33d347b528a9bea15e7c6fc8dc71f4b，Unity 2022.3.62f3c1。开工时远端为 08c3dcdd，main 保持 a73a3a6c。对应核对见 ../A-Verify-1229-1008/heads.txt 和 Opt-status.txt。原有试测改动、Unity 设置与轨迹均不作为已发布内容。

- A 维护 Assets/VirtualHand/Experiments/R6/Editor、R6/Shared/UnifiedDesk.cs、共享抓握及全局构建。当前 Neuralife → 00. Project Dashboard → 桌面模拟可进入桌面抓握。R6 F Exo 与七项专项入口分列。
- B 导入候选 Dual 2bba391b7896efc86f0bc3a557922a52bab6aef1，R6/Shared/DualPanel.cs、独立策略及资源，暂未接入。保留 4f592722 作远端对照。
- C 导入候选 E50 3d60510de42f127a434c796092aea009914dd78c，Assets/Neuralife/Wheelchair，暂未接入。独立练习与同会话驻车许可分开。
- D 候选 71da17f29f2a0d90ef6614ad9d1637a9a5cf5ef6，仅 Assets/GooseCove、必要依赖及适配。早餐订单与停车联动待提供或核实，暂不计通过。
- A 仅在 Opt 运行 Unity，计划首批 10:10–11:10，随后按状态表顺延。请在各自副本使用独立 Library。A 证据与运行清单在 ../A-Verify-1229-1008。真人、头显和实体均未验收。
- 事件约定 1.0 与合成样例见 A-events.jsonl。runId、session、epoch、seq、sourceTime、sourceUnit、receivedTime、clock、source、version、kind 为公共字段，receivedTime 为单调秒，epoch 为候选映射后的代次。C 提供 dock，A 提供 grasp，B 只提 assist 建议，D 只报 result。holdId 由 A 按实际绑定映射。退场和旧许可失效优先，结束事件不能恢复驾驶。应用各自的原始记录器继续保留原字段。
