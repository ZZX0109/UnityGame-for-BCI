# B 五文件候选 · 离线验收

[Windows 启动](Windows-0e32622a/Neuralife.exe) · [操作卡](Manual.md) · [原 8 项对照](eight.csv) · [32 项对照](old32.csv) · [杯与交接](cups_exchange.csv) · [无名指回位](ring.csv) · [全部用例](play.csv) · [数据摘要](manifest.csv)

## 版本与位置

此版由 B 的独立副本 DualWin 构建，Unity 2022.3.62f3c1。打开本页 Windows → 外骨骼与遥操作 → EX02 机构适配，选专项并拖动腕部。也可用 EX03 手动仿真生成输入，在 EX06 比较无助力与按需。EX04 和 EX05 分别为右手 RH5 与七轴。实际操作留本人，禁止连接运动设备。

项目 Dual / feature/exo-okr-offline，GitHub [deadee288a16e9e9239496283f6b6d20144ae70f](https://github.com/ZZX0109/UnityGame-for-BCI/commit/deadee288a16e9e9239496283f6b6d20144ae70f)，远端最后一提交只更新文档。**本机构建源为 0e32622ae279fec3f7d349266098918447cbbc93 加 [handoff.patch](../ClockReview/handoff.patch)**。该补丁尚未并入远端，涉及 A 负责的共享抓取与输入模块，留给 A 单独核对。保留 [GitHub 同源包与原始结果](../B-Acceptance.md) 和 [三文件中间版](../Desk/Review.md)。

## 测试与复核

|批次|通过|失败|跳过|
|---|---:|---:|---:|
|[定向编辑器](BEdit2/results.xml)|51|0|0|
|[全量编辑器](BFullEdit/results.xml)|1171|0|6|
|[定向运行](BPlay2/results.xml)|38|0|0|
|[全量运行](BFullPlay/results.xml)|424|1|9|
|[Windows 启动](BSmoke/smoke.log)|31|0|—|

旧 32 项均按完整用例名覆盖并通过，包括从前版保留的三项条件变化。原 8 项也在定向通过，杯 5/5、交接 9/9。换指第 122 步接触齐全、第 129 步建立新参考点，仅一次。正式倒奶回放全量入杯约 286 mL、定向约 282 mL，均无洒出。全量跳过的 PlayMode 9 项和 EditMode 1 项在[同源补测](supplements.csv)通过。[圆柱放置](cylinders.csv)为 46/46，零中断。5 项 EditMode 仍缺授权外部输入。

**保留失败**　2026-12-29 13:06:41 UTC 开始的 ProductionScene_AllRequiredScenariosTerminateAndExport 在 StaleDuplicateProtection 中没有建立有效约束。测试要求忽略旧时序，在新时序恢复接触时重新抓取。第 906 个左手输入修订号对应的食指有符号距离约 630 mm，第 914 个约 511 mm，没有产生接触事件。见 [接触记录](BFullPlay/archived/evidence/R19/traces/StaleDuplicateProtection.contacts.ndjson)。后续对照见[回放验证](../Sync/Review.md)。

## 改动边界与反例

1. HandInputRouter.cs 增加仅供独立桌面启用的更新开关。物理步已经处理了本次手指指令，渲染更新不再重复推进。开关只在关节腕部和手动授权有效时生效，追踪输入与其他场景沿用原路径。BilateralTaskMenu.cs 对平托盘启用，PhysicalGraspLabDriver.cs 对专用长方盒交接桌启用。未更改接管、失效、持有、释放、判分和测试断言。
2. InHandOperatorRuntime.cs 对翻骰和移笔启用该开关。沿物面滚动的手指指令在 9–10 毫弧度间调整，移笔驱动指每步 470 微米。参数经过有限组合筛选。[实验](../Clock3/results.xml)中另有 4 个失败组合，不能外推至任意速度或真实穿戴。
3. [原 8 项的首个异常](../ClockReview/eight.csv) 和 [上一轮首败](../../DualEvidence-1229-0834/Release-a1d56b28/Diagnosis/first-failures.csv) 按完整用例名定位。原输入下单独核对钢琴、托盘、移笔、翻骰和左手圆柱。三组条件变化分别为落稳后允许自由腕、编辑器使用授权 G2 细网格、新双手倒奶指令。固定腕 73 mm 仍受阻，Windows 未捆绑受限网格。旧倒奶无双手意图重叠，应拒绝计分。每项对照及复现步骤见[基线报告](../B-Acceptance.md)。
4. 另有方盒提前松手的中间版失败。左手交接 406，接收手闭合后等待 0.40 s，张开给出手。最后记录的分离观测在步 598，随后一次绑定断开。按 32 步内始终只有一个有效绑定的原断言复核。日常托盘按钮与自动化用平托盘分开，体验待本人。

5. [四文件中间版](../Bar/Review.md) 的 InHandManipulationLab 无名指换指回放在第 176 步超时。无名指重新接触后才能建立新参考点。第五个文件 InHandManipulationLabDriver.cs 仅在 FingerTransferRegrasp 的相邻两个换指阶段中，将下一阶段马上要恢复的手指伸展量上限从 0.016 减到 0.008。拇指长时间离开和最终松开沿用原操作，保留真实接触与连续两次观测要求。

## 复现与回退

- 只在独立验证工程的干净 0e32622a 使用 `git apply --check <handoff.patch>`，再执行 `git apply <handoff.patch>`。它已包含前一版的四文件变化。无需再叠加 private-desk.patch。按[五个文件的源码摘要](changes.csv)核对，基线统一采用 Git 的换行。补丁 SHA256 为 `fc2c2713a9026f8ee8cde6b19dee4897a055d7f181f92574c0318439ce49db8a`，每批保存的 git diff SHA256 为 `564b851cb9c3300bfaef165711c9850e05415bc46fabbabea3db050d9c8b6c81`。已在隔离目录从基线依次试应用、反向恢复并重放，两份补丁生成的源文件一致。
- 沿用[离线复算指令](../Delivery/B-Reproduce.md)，定向 PlayMode 以 [38 项过滤参数](BPlay2/command.txt) 为准。编辑器网格配置仅用于获准的 PlayMode 测试。使用每个批次自己的输出目录。新建 Windows 时先移除环境变量，保留旧包。撤销时在没有其他编辑的隔离工程内先执行 `git apply --reverse --check <handoff.patch>`，核对后再反向应用。也可直接启动上级目录中保存的原版。A 的代码已演进，不能在其工作树直接重放本补丁。
- 原始输入、手轨迹、厂商资料、日志和可执行文件仅保留在本机。缺少的配对 PICO 与手部记录、XR、实物参数和真实体验均没有签收。当前结论仅限已测试的软件仿真。