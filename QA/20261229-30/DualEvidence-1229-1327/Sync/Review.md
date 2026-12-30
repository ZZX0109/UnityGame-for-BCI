# B 五文件候选 · 离线验收

[Windows 启动](Windows-0e32622a/Neuralife.exe) · [操作卡](Manual.md) · [原 8 项对照](eight.csv) · [32 项对照](old32.csv) · [杯与交接](cups_exchange.csv) · [无名指回位](ring.csv) · [全部用例](play.csv) · [数据摘要](final.csv)

## 版本与位置

此版由 B 的独立副本 DualWin 构建，Unity 2022.3.62f3c1。打开本页 Windows → 外骨骼与遥操作 → EX02 机构适配，选专项并拖动腕部。也可用 EX03 手动仿真生成输入，在 EX06 比较无助力与按需。EX04 和 EX05 分别为右手 RH5 与七轴。实际操作留本人，禁止连接运动设备。

项目 Dual / feature/exo-okr-offline，GitHub [deadee288a16e9e9239496283f6b6d20144ae70f](https://github.com/ZZX0109/UnityGame-for-BCI/commit/deadee288a16e9e9239496283f6b6d20144ae70f)，远端最后一提交只更新文档。**本机构建源为 0e32622ae279fec3f7d349266098918447cbbc93 加 [synchronized.patch](../ClockReview/synchronized.patch)**。该补丁尚未并入远端，涉及 A 负责的共享抓取与输入模块，留给 A 单独核对。保留 [GitHub 同源包与原始结果](../B-Acceptance.md) 和 [三文件中间版](../Desk/Review.md)。

## 测试与复核

|批次|通过|失败|跳过|
|---|---:|---:|---:|
|[定向 EditMode](BEdit2/results.xml)|51|0|0|
|[全量 EditMode](BFullEdit/results.xml)|1171|0|6|
|[定向 PlayMode](BPlay2/results.xml)|39|0|0|
|[全量 PlayMode](BFullPlay/results.xml)|425|0|9|
|[Windows 场景启动](BSmoke/smoke.log)|31|0|—|

**定向复现**　GitHub 同源版 35 项通过 33 项，托盘和翻骰未过。本版同组 35 项全部通过，另加 4 项也通过。两版全量的 434 项用例名和结果一致。定向与全量有重叠，分开计数。全量翻骰 90.31°，顶面 3，移笔 64.48 mm，分别连续稳定 8 步。两次正式倒奶回放均入杯 286 mL、洒出 0 mL。历史无双手意图重叠的反例仍未得分。

**回归**　按完整名称和参数核对，旧 32 项全部覆盖。29 项沿用原测试条件，3 项改变条件后通过。上轮的 8 项属于这 32 项，本次定向和全量都通过。原条件 5 项与新条件 3 项见下方。全量杯 5/5，交接 9/9，包含此前关注的 7 项。两次无名指换指均在第 122 步恢复全部接触，在第 129 步建立一次新参考点。两次旧数据保护回放在分离阶段均为 0/4 步持有，恢复后稳定阶段均为 4/4 步持有。

**跳过项**　[原始跳过原因与补测](coverage.csv)按完整名称对应。[同源补测](supplements.csv)通过了 9 项 PlayMode 和 1 项 EditMode。4 项 DailyTaskTests 仍缺获准的双手 PICO 录制，1 项 HandContactReplayTests 缺真实手轨迹。未把缺少输入的项目计入通过。

### 圆柱的逐次结果

[四组放置](cylinders.csv)为 4/4、6/6、6/6、29/30，合计 **45/46**。CylinderMatrix 的 [XML](BCyl3/results.xml) 为通过。原测试检查 30 次是否都能启动，并拒绝把未抬起和中断算成成功，允许存在失败尝试。上层 GitHub 同源版记录为 46/46，本次结果少一次成功。这是 FunctionalAssessment 的无助力单手搬运，原八项中的左手圆柱交接是另一个用例。

- 首次异常在左手 60 mm 第 4 次。第 504 步记录抬起，第 561 步持有手掩码 7。相邻事件间隔约 325 ms 后，第 562 步距提示约 12.182 s，出现 TrackingLost。第 563 步 TrackingRecovered 后记录 Slip 和 Interrupted，未计分。未观测到逆运动学拒绝。[事件摘录](interrupted.csv) · [同组间隔对照](left60.csv)。时间为两条事件记录的差，不能据此确定具体是哪个采样或调度环节引起中断。已检查 FunctionalAssessment.cs 的 Sample、AssessmentDesk.cs 的 ReadTransport、AssessmentTrial.cs 的 Tick 和 AssessmentTransfer.cs 中的失效路径，没有更改追踪失效、持有或判分规则。
- 同一份源码和参数另开独立目录复核一组 [30 次](repeat.csv)，30/30 放置成功、无中断。[复查 XML](../SyncRepeat/BCyl3/results.xml)。左手 60 mm 第 4 次从第 400 步起相邻事件最大间隔为 49.461 ms，首次为 325.258 ms。复查通过与首次滑落分开记录。
- 复现时用独立干净副本应用文末的补丁，将 NL06_MATRIX 设为 30，NL06_EVIDENCE 设为新建的空目录，参照 [CylinderMatrix 命令](BCyl3/command.txt) 将日志和结果路径也改成新目录，再启动批量测试。用本页目录的 `python -B check_cylinders.py cylinders.csv` 检查四组合并结果，本轮预期退出 1。单独 30 次使用 `python -B check_cylinders.py --matrix-only repeat.csv`。退出 0 表示全部实际放置，1 表示有未放置，2 表示记录缺失、重复或格式异常。[脚本](check_cylinders.py)的[五项单元测试](test_check_cylinders.py)均已通过。
- A 可在相同脚本中记录双方手掌授权、食指采样、接近检测有效性与帧间隔，比较第 561–563 步，区分追踪输入失效与调度停顿。当前结果不足以签收连续搬运的可靠性。

**给 A 的差异**　[逐文件清单](A-review.csv)对照了本地 optimization/hands-unified-1228 的 5e68521a 与 qa/neuralife-a-isolated-1229 的 73044048。两处的 5 个文件均已偏离本次基线，均需逐文件核对，Unity 的 .meta 与基线一致。两版本仅作只读对照。[交接包](../Delivery/Neuralife-B-Handoff-0e32622a.zip)含补丁、5 个复验后的源文件和对应 .meta。跨项目联调和 A 最终集成仍待完成。

## 改动边界与反例

1. HandInputRouter.cs 增加仅供独立桌面启用的更新开关。物理步已经处理了本次手指指令，渲染更新不再重复推进。开关只在关节腕部和手动授权有效时生效，追踪输入与其他场景沿用原路径。BilateralTaskMenu.cs 对平托盘启用，PhysicalGraspLabDriver.cs 对专用长方盒交接桌启用。未更改接管、失效、持有、释放、判分和测试断言。
2. InHandOperatorRuntime.cs 对翻骰和移笔启用该开关。沿物面滚动的手指指令在 9–10 毫弧度间调整，移笔驱动指每步 470 微米。参数经过有限组合筛选。[实验](../Clock3/results.xml)中另有 4 个失败组合，不能外推至任意速度或真实穿戴。
3. [原 8 项的首个异常](../ClockReview/eight.csv) 和 [上一轮首败](../../DualEvidence-1229-0834/Release-a1d56b28/Diagnosis/first-failures.csv) 按完整用例名定位。原输入下单独核对钢琴、托盘、移笔、翻骰和左手圆柱。三组条件变化分别为落稳后允许自由腕、编辑器使用授权 G2 细网格、新双手倒奶指令。固定腕 73 mm 仍受阻，Windows 未捆绑受限网格。旧倒奶无双手意图重叠，应拒绝计分。每项对照及复现步骤见[基线报告](../B-Acceptance.md)。
4. 另有方盒提前松手的中间版失败。左手交接 406，接收手闭合后等待 0.40 s，张开给出手。最后记录的分离观测在步 598，随后一次绑定断开。按 32 步内始终只有一个有效绑定的原断言复核。日常托盘按钮与自动化用平托盘分开，体验待本人。

5. [四文件中间版](../Bar/Review.md) 的 InHandManipulationLab 无名指换指回放在第 176 步超时。无名指重新接触后才能建立新参考点。第五个文件 InHandManipulationLabDriver.cs 仅在 FingerTransferRegrasp 的相邻两个换指阶段中，将下一阶段马上要恢复的手指伸展量上限从 0.016 减到 0.008。拇指长时间离开和最终松开沿用原操作，保留真实接触与连续两次观测要求。

6. [前一版的全量回放](../Grip/Review.md)在旧数据保护场景未建立有效约束。第 906 次左手输入修订时，食指离球面约 630 mm。检查到连续物理步有可能使用了尚未应用前一条手腕姿态的指尖位置。本版在 PhysicalGraspLabDriver.cs 的传统接触回放中，先应用输入路由已接受的腕姿，再计算下一步的接触误差。该路径不写持有权，不解除旧输入保护，测试文件保持原样。处理旧输入、恢复和抓取的结果见[分阶段核对](epoch.csv)。旧模型用指尖位置作为接触代理。本次全量的稳定阶段食指有符号距离约为 −81 mm，不能用于人体或表面穿透验收。

## 复现与回退

- 只在独立验证工程的干净 0e32622a 使用 `git apply --check "补丁的完整路径"`，再执行 `git apply "补丁的完整路径"`。它已包含此前所有候选增量。不要与同目录的其他实验补丁叠加。按[五个文件的源码摘要](changes.csv)核对，基线统一采用 Git 的换行。补丁 SHA256 为 `b01b1aba713b3e73388139d04f022e58e87698ccf486f733e612e3855d1d6411`，每批保存的 git diff SHA256 为 `09e236557a16d76f68fb75375e77ee7031f3d50484948c75f504b99aa0c25775`。已在隔离目录从基线依次试应用、反向恢复并重放，导出补丁与各次构建实际用到的源码一致。
- 沿用[离线复算指令](../Delivery/B-Reproduce.md)，定向 PlayMode 以 [39 项过滤参数](BPlay2/command.txt) 为准。编辑器网格配置仅用于获准的 PlayMode 测试。使用每个批次自己的输出目录。新建 Windows 时先移除环境变量，保留旧包。撤销时在没有其他编辑的隔离工程内先执行 `git apply --reverse --check "补丁的完整路径"`，核对后再反向应用。也可直接启动上级目录中保存的原版。A 的代码已演进，不能在其工作树直接重放本补丁。
- 原始输入、手轨迹、厂商资料、日志和可执行文件仅保留在本机。缺少的配对 PICO 与手部记录、XR、实物参数和真实体验均没有签收。当前结论仅限已测试的软件仿真。