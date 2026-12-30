# B 四文件候选 · 离线验收

[Windows 启动](Windows-0e32622a/Neuralife.exe) · [操作卡](Manual.md) · [原 8 项对照](eight.csv) · [32 项对照](old32.csv) · [杯与交接](cups_exchange.csv) · [交接时序](box.csv) · [全部用例](play.csv) · [数据摘要](manifest.csv)

## 版本与位置

此版由 B 的独立副本 DualWin 构建，Unity 2022.3.62f3c1。打开本页 Windows → 外骨骼与遥操作 → EX02 机构适配，选专项并拖动腕部。也可用 EX03 手动仿真生成输入，在 EX06 比较无助力与按需。EX04 和 EX05 分别为右手 RH5 与七轴。实际操作留本人，禁止连接运动设备。

项目 Dual / feature/exo-okr-offline，GitHub [deadee288a16e9e9239496283f6b6d20144ae70f](https://github.com/ZZX0109/UnityGame-for-BCI/commit/deadee288a16e9e9239496283f6b6d20144ae70f)，远端最后一提交只更新文档。**本机构建源为 0e32622ae279fec3f7d349266098918447cbbc93 加 [desk-bar.patch](../ClockReview/desk-bar.patch)**。该补丁尚未并入远端，涉及 A 负责的共享抓取与输入模块，留给 A 单独核对。保留 [GitHub 同源包与原始结果](../B-Acceptance.md) 和 [三文件中间版](../Desk/Review.md)。

## 测试与复核

|批次|通过|失败|跳过|
|---|---:|---:|---:|
|[定向编辑器](BEdit2/results.xml)|51|0|0|
|[全量编辑器](BFullEdit/results.xml)|1171|0|6|
|[定向运行](BPlay2/results.xml)|37|0|0|
|[全量运行](BFullPlay/results.xml)|424|1|9|
|[Windows 启动](BSmoke/smoke.log)|31|0|—|

**后续另有[五文件换指候选](../Grip/Review.md)。** 四文件候选的 5 个杯和 9 个交接在全量全部通过，前一轮 8 项均在全量与定向通过，其中 3 项有条件变化。正式倒奶回放定向入杯 286 mL，全量入杯 264 mL，两次均零洒出。液量仍有波动。

全量单一失败为 InHandManipulationLabScenePlayModeTests.FingerTransfer_RebasesOnceAndKeepsOneBinding，在 2026-12-29 11:24:53 UTC 启动。无名指第 121 步开始尝试重新抓握，接触掩码持续为 23，缺少无名指。第 176 步 transfer_timeout。第 295 行断言要求 ring_regrasp 恰好建立一次新参考点，实为 0。原始 [指令与接触记录](BFullPlay/trace/FingerTransferRegrasp.acceptance.ndjson) 已保留。相同四文件差异 [重复一](../RingRecheck/results.xml)、[重复二](../RingRecheck2/results.xml) 均通过，不替换全量失败。

## 改动边界与反例

1. HandInputRouter.cs 增加仅供独立桌面启用的更新开关。物理步已经处理了本次手指指令，渲染更新不再重复推进。开关只在关节腕部和手动授权有效时生效，追踪输入与其他场景沿用原路径。BilateralTaskMenu.cs 对平托盘启用，PhysicalGraspLabDriver.cs 对专用长方盒交接桌启用。未更改接管、失效、持有、释放、判分和测试断言。
2. InHandOperatorRuntime.cs 对翻骰和移笔启用该开关。沿物面滚动的手指指令在 9–10 毫弧度间调整，移笔驱动指每步 470 微米。参数经过有限组合筛选。[实验](../Clock3/results.xml)中另有 4 个失败组合，不能外推至任意速度或真实穿戴。
3. [原 8 项的首个异常](../ClockReview/eight.csv) 和 [上一轮首败](../../DualEvidence-1229-0834/Release-a1d56b28/Diagnosis/first-failures.csv) 按完整用例名定位。原输入下单独核对钢琴、托盘、移笔、翻骰和左手圆柱。三组条件变化分别为落稳后允许自由腕、编辑器使用授权 G2 细网格、新双手倒奶指令。固定腕 73 mm 仍受阻，Windows 未捆绑受限网格。旧倒奶无双手意图重叠，应拒绝计分。每项对照及复现步骤见[基线报告](../B-Acceptance.md)。
4. 另有方盒提前松手的中间版失败。左手交接 406，接收手闭合后等待 0.40 s，张开给出手。最后记录的分离观测在步 598，随后一次绑定断开。按 32 步内始终只有一个有效绑定的原断言复核。日常托盘按钮与自动化用平托盘分开，体验待本人。

## 复现与回退

- 只在独立验证工程的干净 0e32622a 使用 `git apply --check <desk-bar.patch>`，再执行 `git apply <desk-bar.patch>`。它已包含前一版的三文件变化。无需再叠加 private-desk.patch。按[四个文件的源码摘要](changes.csv)核对，基线统一采用 Git 的换行。补丁 SHA256 为 `1b7b1269bfa5a28d1e6da82b60b24616e4506530d4e0e4cc720a1bade3b7b81e`，每批保存的 git diff SHA256 为 `5a9e9c051ad8f636e5acf964bb4f347cf61cca7bca265a15ae82dd6267785348`。已在隔离目录从基线依次试应用、反向恢复并重放，两份补丁生成的源文件一致。
- 沿用[离线复算指令](../Delivery/B-Reproduce.md)，定向 PlayMode 以 [37 项过滤参数](BPlay2/command.txt) 为准。编辑器网格配置仅用于获准的 PlayMode 测试。使用每个批次自己的输出目录。新建 Windows 时先移除环境变量，保留旧包。撤销时在没有其他编辑的隔离工程内先执行 `git apply --reverse --check <desk-bar.patch>`，核对后再反向应用。也可直接启动上级目录中保存的原版。A 的代码已演进，不能在其工作树直接重放本补丁。
- 原始输入、手轨迹、厂商资料、日志和可执行文件仅保留在本机。缺少的配对 PICO 与手部记录、XR、实物参数和真实体验均没有签收。当前结论仅限已测试的软件仿真。