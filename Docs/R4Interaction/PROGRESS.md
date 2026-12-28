# NL-OTH 云端开发记录

时间均为北京时间 UTC+8。2026-12-27 01:00 接续研发，01:01 完成任务登记。每小时读取最新检查点，未运行时不补造实验。独立工作树 /workspace/NL-OTH，分支 r4/interaction-tool-haptics。远端 r3/b-desktop-1710 与审查 SHA 6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5 相同，工作树初始干净。历史为浅获取。未发现适用的 AGENTS.md、NLObjectLab、NLToolLab、餐夹、镊子或匹配的公开可见 PR。无法读取其他电脑上未推送的开发。

初检确认场景 PhysicalGraspLab.unity 具有桌面和手臂绑定。新入口计划为 Neuralife / R4 / Open Interaction Lab，由原场景生成副本。Unity 2022.3.62f3c1，Test Framework 1.1.33，XR Hands 1.4.0、OpenXR 1.11.0、PICO 固定 Git 引用。云端缺 Unity Editor、可用授权和 PICO 实机，无 /dev/dri。初始功能缺口为候选等分时按编号决定、没有双夹头关系和分区反馈证据。

- O 复用 PhysicalGraspLabDriver.TickManualMode → StepManualGrasp → executor.PhysicsStep → ManualGraspDesk.ObserveGrasps → ManualStepCompleted。ContactGrasp 可选选择器只收窄既有合格接触。原托盘双持及交接仍归 BimanualGraspCoordinator。
- T 用同一组动态物体，夹头接触同物后受限约束。分离松夹与松柄。对照 KitchenCut 现有方向、刃高、向下轨迹、SkinVolumeGuard 和 AssessmentTransfer 的结算限制。
- H 只读分区接触，默认无输出，区分请求、模拟、驱动和实测。复核 Runtime/Feedback/FeedbackCommand.cs。保存 nl-lab/1 事件与独立反馈记录。

## 2026-12-27 01:03:29 · baseline · 检查点 6ffc1f0

python Tools/R4Interaction/baseline.py 通过 3 项结构检查，0 失败。O/T/H 均处于宿主核查阶段。接下来验证候选顺序与稳定结算。

## 2026-12-27 01:12:34 · objects · 检查点 b805b15

O 已增加场景副本菜单、同一步接触筛选、单刚体物体、三种布局、手动面板和按需导出。dotnet run --project Tools/R4Interaction/Check.csproj 通过 210 个断言，python Tools/R4Interaction/baseline.py 通过 3 项。首次 C# 9 编译 CS0188 已修复。临时 .NET 兼容编译在补齐缺失的外部 API 替身后 0 错误，3 项旧代码警告。无 Unity 物理运行。T 下一步接夹头实碰，H 待实现。

## 2026-12-27 01:15:19 · tools · 检查点 848f8f0

T 接入夹柄、可动双夹头、限力约束、餐盘和两种行程。dotnet run --project Tools/R4Interaction/Check.csproj 通过 278 个断言。python Tools/R4Interaction/kitchen.py 从两个 Git 版本抽取实际 KitchenCut 判定段，标量输入下刀刃均切 1 次，刀背、失去持柄、悬停均为 0。兼容编译 0 错误。尚未运行碰撞、装盘或实际切片。O 保持已有入口，H 下一步接入。

## 2026-12-27 01:18:27 · feedback · 检查点 2f679e2

H 复用 FeedbackDispatcher 和 RecordingFeedbackSink，分开视觉、模拟和能力受限的显式 XR 请求。掌面只读已烘焙快照，缺失不赋强度。dotnet run --project Tools/R4Interaction/Check.csproj 通过 299 个断言，含 4 条同输入合成条件记录。兼容编译 0 错误，3 项旧代码警告。无控制器测试、无实测力。O/T 待物理回归，接下来补报告校验与 Unity 测试源码。

## 2026-12-27 01:25:13 · regression · 检查点 7eabc74

O 已补同款杯换手、空挥推碰、失追与计分保护，T 增加连续越沿检查，H 失焦与暂停停止。python Tools/R4Interaction/check.py 通过 6 项结构检查、308 个 C# 断言、4 个合成条件、7 个损坏流反例及 4 组双版本切片判定。python -m pytest -q 通过 275 项，181 个子测试通过，1 个插件弃用警告。新增 EditMode 与 PlayMode 测试，跨程序集 .NET 兼容编译 0 错误，Unity 仍未运行。git diff --check 通过。下一步整理交接，复核启动、停止与事件日志。

## 2026-12-27 01:27:31 · guard rim crossing and discard stale jaw contacts · 检查点 f0e8a52

复查发现夹头批次跨步、已越沿物体出盘后重新计分及柄接触无效的风险。已增加碰撞步新鲜度、丢失支撑保护和独立装盘资格，显示最近提示。python Tools/R4Interaction/check.py 通过 310 个断言、6 项结构检查及所有事件与切片对照。python -m pytest -q 再次通过 275 项，含另列的 181 个子测试，1 警告。兼容编译 0 错误。下一步完成最终核查和验收说明。

## 2026-12-27 01:29:56 · document local acceptance and recovery · 检查点 3ebeca0

本轮终检，启动约 29 分钟。工作树 /workspace/NL-OTH，分支 r4/interaction-tool-haptics，代码检查点 3ebeca01f097072f60e654ab05cf622c163690f6。已执行 git status --short --branch、git rev-parse HEAD、git diff --stat、git diff --check 及全基线差异检查。仅余本次新增验收文档待提交。远端桌面基线仍为 6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5。python Tools/R4Interaction/check.py 复跑退出 0，6 项结构检查、310 个断言、4 条合成试次、7 条损坏反例、4 类双版本切片对照通过，0 失败、0 跳过。O/T/H 代码与测试源码已交付。Unity、实际手动试次、原五任务物理回归、交接、掌内、VR、控制器和 Win64 待本地验收。未满一小时，未补造巡检。已登记逐小时任务，计划 02:01 起复查。恢复先核验 HEAD、工作树和远端，按 HANDOFF.md 恢复工具链。下一次优先审查夹持清理、接触可视化和 12 件布局性能，检查新证据并复测。

## 2026-12-27 02:08:43 · require fresh acquisition and an uninterrupted grip for plate credit · 检查点 233cdde

北京时间 02:05:08 开始本次小时复查。上次终检为 01:29:56，间隔约 35 分钟，未补记空档。起始分支 r4/interaction-tool-haptics 干净，本地和远端均为 233cdde4f24ff662c495ff6e7d519dda7f116413，桌面基线仍为 6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5。已查 git status、rev-parse、diff --stat、diff --check、进度和旧失败记录。原 check.py 通过 310 个断言。新增反例先后复现持物期间擦碰提前累计、断夹同帧松夹误判正常释放，原逻辑两次均在对应断言失败。
O 清除跨持物累计，拒绝重复和倒退步。T 记录真实手侧与物理关节身份，故障优先，松夹只认当步明确释放的目标，落稳全程保持同一柄。握点调整但关节不变时不中断。餐夹和镊子各核对连续两件及落稳中断。python Tools/R4Interaction/check.py 复测退出 0，864 个 C# 断言、6 个结构检查、4 条合成条件、7 个损坏反例和 4 类新旧切片对照通过。临时跨程序集兼容编译退出 0。新增 2 个 EditMode 参数用例未运行，缺少 Unity Editor。真机依用户要求暂缓，未进行设备操作。接下来复查 H 的失追处理、左右手隔离和多物体循环。

## 2026-12-27 02:10:52 · stop feedback before processing a stale hand sample · 检查点 bd4a3c6

H 将双手追踪检查提前到本步任何提示之前，停止后不补发。分手侧记录回执；夹头接触缺失时掉落只记事件、强度为空。新增反例复现张手后再分离会重复发 release，已将同一接触周期的释放去重。补了左右隔离、跳步、无穷滑移、穿入过深和失追后恢复测试。python Tools/R4Interaction/check.py 通过 876 个断言，结构、记录及切片比较均通过；dotnet build /workspace/scratch/r4only/R4.csproj --no-restore 兼容编译退出 0。新增 EditMode 用例待 Unity 桌面环境。无真机操作。下一步检查 12 件布局的重复计算与离线分配。

## 2026-12-27 02:13:00 · reuse current-step samples and profile 12-object selection · 检查点 fa60b55

复用每只手在本物理步采集的候选、持有和反馈数据，按步号隔离，避免过期读取。去除每物体的临时回调和碰撞体 LINQ 枚举，交接时把释放记到原手侧。Tools/R4Interaction/LayoutProbe.cs 在 .NET 8 对同一输入预热 128 步，再测 12 件 × 双手 × 4096 步。用 Git 233cdde 版 ObjectRules.cs 在临时工程复测得到 458752 字节，本次同一 Arbiter.Choose 循环为 0 字节。仅为该线程的托管分配观测，非 Unity 帧耗时。check.py 通过 877 个断言和所有既有结构、记录与切片检查，兼容编译 0 错误。下一步检查导出证据能否拒绝异常装盘。

## 2026-12-27 02:15:11 · reject inconsistent tool results and feedback receipts · 检查点 536af39

事件审计已补工具身份、持柄手侧、夹持与松夹状态、放稳来源、回执有效性与请求强度检查。原审计器在新增反例中接受 11 类错误记录。修复后 python Tools/R4Interaction/check.py 退出 0，4 组对照通过，1 个关节丢失的合成变体保留失败原因且无得分，21 个损坏变体全部拒绝。兼容性核对仍通过，未引入样本数据或覆盖旧任务。接下来复跑全库 Python，更新验收边界并核验远端。

## 2026-12-27 02:16:23 · record hourly verification and deferred hardware scope · 检查点 283df69

本次终检距 02:05:08 恢复约 11 分钟。当前分支 r4/interaction-tool-haptics，代码检查点 283df6903701db5e7644a0c4a8e4d4c5ab2b600f。已复核 HEAD、git status --short --branch、git diff --stat、git diff --check，范围限 R4Interaction。python -m pytest -q 退出 0，275 通过、0 失败、0 跳过，另有 181 个子测试通过，1 条 anyio 插件弃用警告。python Tools/R4Interaction/check.py 退出 0，877 个断言、6 项结构检查、4 组同输入对照、1 个已保留失败变体、21 个损坏反例和 4 类切片对照均符合预期。结构检查单独复跑通过。Unity Editor 不可用，源码预期 13 个 EditMode、5 个 PlayMode 用例，未执行。真机按用户要求暂缓，不作本期阻塞。
恢复先核对本地和远端提交及工作树状态，按 HANDOFF.md 复跑 check.py。下一轮优先核查交接时的事件顺序、重置或中断时记录的完整性，以及可用的桌面仿真证据。

## 2026-12-27 03:07:28 · require airborne carry and verify both sides of a handoff · 检查点 88d4d58

本轮北京时间 03:00:09 恢复，距上次终检约 44 分钟。工作树干净，远端与本地均 88d4d581fba169f10920f99f0f3f0ced1afa1481，基线 r3/b-desktop-1710 为 6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5。起始自检通过 877 个断言。新增反例先复现低位交接沿用上手搬运证据，以及审计接受删除交接标记的记录。已修复。徒手搬运从离桌开始计水平位移，落区外降低、低位换手或失追会清除旧搬运证据。记录交出侧、接手侧及放稳前的释放侧。旧日志保留旧口径。
python Tools/R4Interaction/check.py 通过 905 条断言、6 项结构检查，双向高低交接 4 组，拒绝 14 个交接损坏变体和原 21 个反例，4 条件对照、失败保留及切片对照均符合预期。兼容编译退出 0。新增两例 EditMode 源码，Unity 未执行。真机按用户要求暂缓。恢复用 HANDOFF.md 的检查命令，下一步复现导出半写和中断后丢记录。

## 2026-12-27 03:11:47 · publish complete trial pairs and retain failed exports for retry · 检查点 d34c6b5

临时目录反例首次失败，旧导出在第二个文件写入失败前已经覆盖第一个文件。改为同级暂存目录写齐两份 JSONL 才发布，目标已存在时不覆盖。试次中快照与正式归档分开，中断写入原因和两流计数。已结束但保存失败的试次留在当前组件内存中，可在面板重试，同名冲突不影响其他试次。组件销毁或进程退出不能保证恢复未保存的记录。
check.py 通过 933 个断言，覆盖不可写路径、单项冲突、恢复后只保存一次及结束后拒绝追加。报告复核 2 份快照、11 种结束原因、4 组带装盘得分的前后对照，拒绝 14 个损坏归档。前一阶段各项继续通过。临时兼容编译退出 0。新增 PlayMode 时间暂停与重开用例，Unity 尚未执行。真机按用户要求暂缓。恢复先核对分支、HEAD 和工作树，再复跑 check.py。下一步复核报告对错手、拒绝和无数据的展示，执行仓库回归。

## 2026-12-27 03:14:32 · bind each cue to its own outcome and audit proxy strength · 检查点 e791930

复现同一手不同分区在冷却窗口内提示时显示上一个模拟回执。已将每条观测的处理结果独立记录并显示，缺测、释放、视觉和冷却状态均清除旧回执。反馈审计按间隙、持有状态、步长复算代理强度和提示决策，区分请求、回执与未发送原因，旧数据缺少字段时不推算。没有修改或调用设备适配器。
check.py 通过 946 个断言，新增 12 类异常全部拒绝，包括请求和回执同时篡改，旧格式回退通过。临时兼容编译退出 0。新增 EditMode 缺测脱落用例，Unity 未执行，真机暂缓。恢复按 HANDOFF.md 运行自检，再核对每个物体的报告、复测 Python 全库。

## 2026-12-27 03:15:36 · report actual acquisitions and validate per-object measurements · 检查点 faede57

报告增加实际抓取的步号、实例、手侧、持有关系和工具，以及最近记录的累计误抓、额外抬升、换物数和逐物汇总。记录缺失时返回 null。复测合成 1 mm 穿入连续 3 步、无观测物体和放稳前释放证据。发现释放时未确认搬运仍可由损坏的放稳行声称成功，现同时核验两行。拒绝累计值和峰值倒退。
check.py 退出 0，946 条断言通过，交接 14、反馈 12、归档 15、其他事件流 25 个反例全部拒绝。Unity 桌面仿真未执行，真机暂缓。下一步按当前 HEAD 跑全库 pytest、自检和兼容编译，更新 TEST_REPORT.md。

## 2026-12-27 03:17:13 · document desktop recovery, audit results and outstanding Unity checks · 检查点 72760f2

北京时间 03:00:09 开始的本次复查历时约 17 分钟，未跨满一小时。分支 r4/interaction-tool-haptics，代码检查点 72760f21d6a933ae864efec69bf95c3cab7c3283。终检前已核对 git status --short --branch、git rev-parse HEAD、git diff --stat、git diff --check 和远端，基线未变。本轮仅修改 R4Interaction 源码、工具、测试与文档。
O 完成双向交接和连续离桌搬运核验。T 复测餐夹、镊子、松夹留柄、连续两件的合成规则和 4 类新旧切片条件。H 复测 4 种离线条件、提示归属、强度和缺测。python Tools/R4Interaction/check.py 退出 0，946 条断言、6 项结构、66 个损坏反例和失败保留通过。python Tools/R4Interaction/baseline.py 单独复跑通过。python -m pytest -q 退出 0，275 通过、0 失败、0 跳过，另 181 个子测试通过，1 条 anyio 弃用警告。兼容编译退出 0，不能替代 Unity 2022 验证。
Unity Editor 不可用，源码预期 16 个 EditMode、6 个 PlayMode 均未执行，桌面碰撞、连续装盘、旧任务回归和场景性能仍待验证。全部真机项目用户暂缓。恢复按 HANDOFF.md 先核对远端和本地、复跑 check.py。下一轮优先核查实际工具脱落时的手侧和接触反馈、12 件长试次的记录开销与可用桌面证据。

## 2026-12-27 04:06:50 · isolate jaw contacts across grip changes and reconcile loss evidence · 检查点 c32554b

北京时间 04:02:12 恢复，距 03:17:13 终检约 45 分钟。开始时远端、本地均为 c32554bcb1e37077d7ceedb42b54662b4a2dbeca，工作树干净，r3/b-desktop-1710 基线仍为 6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5。起始自检 946 条断言通过。复查发现工具脱落后接手方继承掉落标志，原报告还接受 52 条把夹具脱落手侧、反馈工具等改错的变体。已把本步丢失方与物体持续状态分开。夹头读数须连续两步同手、同关节。换手、丢柄时原侧只保留缺测脱落，不向接手方传递旧接触。新增 jaw_v=1 在报告中关联工具、物体和反馈，原格式保持可读。
python Tools/R4Interaction/check.py 退出 0，1723 条断言、左右手和两种工具共 20 组夹头过渡，拒绝上述 52 组和另 16 组伪造的正常释放。原有 66 组异常、失败样本和 4 类切片对照均符合预期。临时兼容编译退出 0，新增两例 EditMode 源码，未运行 Unity。真机用户暂缓。恢复先按 HANDOFF.md 核对状态并复跑自检，下一步测量 12 件布局的长试次记录开销。

## 2026-12-27 04:09:37 · store trial logs in UTF-8 chunks and benchmark a twelve-object session · 检查点 ed18c92

以 ed18c92 的 Trace 为对照，采用同一份新增 TraceProbe，.NET 8 Release 预热 256 步，再模拟 12 件、双手各 6 区、视觉反馈 32768 步。dotnet run --project Tools/R4Interaction/Check.csproj -c Release -- --trace-probe 两版各三次，旧版保留 10146912 B、累计分配 47736144 B。新版本采用 UTF-8 分块缓存和复用行构造器，保留 4973168 B、累计分配 29536304 B，三次分别一致。导出的 4110 行主事件与 8192 行反馈只归一化随机 trial_id 后逐字节相同，审计结果一致。未逐帧写盘，仍随事件量增长，不代表 Unity 帧性能。
check.py 退出 0，1724 条断言，通过跨块读写、超长多字节中文、转义、缺失值、快照及 134 个异常变体，兼容编译退出 0。Unity 未运行，真机用户暂缓。恢复按 HANDOFF.md 复测。下一步减少报告读取时复制完整日志的开销，并核对新旧报告结果。

## 2026-12-27 04:12:01 · audit paired JSONL streams incrementally and verify step boundaries · 检查点 9ca0d95

报告按序读取主事件与反馈，逐步核销观测、请求和回执，保留跨步冷却、逐物状态和试次汇总。新增 --profile 从标准错误输出 tracemalloc 峰值，标准输出仍为 JSON。使用同一份 12302 行的合成文件，新旧报告逐字段一致。Python 3.12 同进程每次先回收再分别启动 tracemalloc，旧版三轮峰值 32227631、32227952、32227961 B，当前三轮 97744、80333、77795 B。只计审计期间可追踪的分配。大量实际抓取、拒绝列表或单行超长内容会增加内存占用。
check.py 退出 0，1724 条断言、共 141 个损坏变体通过，包括截尾、缺口、重复、跨步回执、错误首行及结束后追加共 7 个新反例。补测超长中文、补充平面字符及行内 Unicode 分隔符。Unity 未运行，真机用户暂缓。下一步按本次 HEAD 跑全库与兼容检查，更新文档并核验远端。

## 2026-12-27 04:13:42 · document hourly regression and reproducible desktop memory checks · 检查点 a7cd223

北京时间 04:02:12 开始，本轮约 11 分钟，尚未满一小时。分支 r4/interaction-tool-haptics，最后代码提交 a7cd223823831c06748ed3f371d605b9fe356a08。终检已核对状态、HEAD、git diff --stat、git diff --check、远端和变更范围，仅涉及 R4Interaction。O 修正新持有方继承脱落状态，复查双向交接和 12 件模拟记录。T 核查双手双工具、换柄、失柄、断夹和正常松夹。H 修正接触归属，验证缺测无提示及跨流证据。自检和单独运行 baseline.py 均退出 0，6 项结构、1724 条断言、141 个异常反例、4 类新旧切片输入均符合预期。最终代码复跑长试次，除 trial_id 外 12302 行与旧版逐字节相同。
python -m pytest -q 退出 0，275 通过、0 失败、0 跳过，另有 181 个子测试通过和 1 条 anyio 弃用警告。dotnet build /workspace/scratch/r4only/R4.csproj --no-restore --no-incremental 退出 0，3 条既有宿主警告。Unity Editor 仍不可用，源码预期 18 个 EditMode、6 个 PlayMode 未执行。实际碰撞、连续两件装盘和旧任务场景回归未测。真机按用户要求暂缓。恢复先核对远端与本地状态，按 HANDOFF.md 运行 check.py。下一轮可检查握柄与夹口操作手侧、交接时的输入清除及长试次模拟反馈接收器内存增长。

## 2026-12-27 05:04:05 · bind jaw edits to the holding hand and prioritize hand release · 检查点 0a3d7ee

北京时间 05:00:11 恢复，距上次终检约 46 分钟。远端和本地均为 0a3d7eee1ba60f48bc7a853983db6cf6c69ee747，工作树干净，r3/b-desktop-1710 仍为 6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5。起始自检 1724 条断言通过。代码复查发现未持柄侧可以操作夹口，新增反例复现同时松手、松夹时误判正常松夹。已限制夹口操作到实际持柄手，切换观察手侧不改变现有夹持。拖动因换手、关节更换、失追、步号异常或重置中断后须重新按下。松手优先于松夹，落稳期主动松手即取消装盘资格。
python Tools/R4Interaction/check.py 退出 0，2062 条断言、24 组左右手双工具过渡、88 组夹具异常记录和原有其他检查均符合预期。临时兼容编译 0 错误。新增 2 例 EditMode 源码，Unity 未运行，真机用户暂缓。恢复按 HANDOFF.md 复测，下一步检查交接后原手的握持输入和模拟反馈缓存。

## 2026-12-27 05:05:42 · withdraw stale grip intent after handoff or tracking loss · 检查点 96f6975

原逻辑在交接、滑脱或缺少本步手部采样时仍可能保留握持请求。现按物理步汇总全部物体再清除对应手的旧输入、参考编号与候选持续步数。保留步号防重放，不撤销另一手有效持物，也不因松夹清除持柄。松手优先解除握持请求，失追时不接受新握持，恢复后须再次按握住。面板显示当前输入。
python Tools/R4Interaction/check.py 退出 0，2078 条断言通过。新增左右手、交接、换序、夹具松夹、无效绑定、重复步和取消后重新累计检查。临时兼容编译 0 错误。新增 PlayMode 单侧漏采与恢复用例，Unity 未执行，真机用户暂缓。恢复按 HANDOFF.md 复测。下一步测量模拟回执与调度缓存的占用。

## 2026-12-27 05:09:03 · bound feedback histories and reject delayed cross-hand samples · 检查点 230734d

复现第二手迟到样本可触发 step went backwards 异常。现在跨手和分区共用最新步号，迟到样本丢弃，同步两手仍可处理。倒退的整步停止观察器，结束的试次不能重新打开。私有调度按 256 个请求分批，保留跨批次的源序号、冷却与累计接收数。观察器内两个接收器各仅保留最近 256 条命令，JSONL 不截断。未修改公共反馈类和硬件适配器。
dotnet run --project Tools/R4Interaction/Check.csproj -c Release -- --feedback-probe 在 12 件布局双手模拟 32768 步，改动前后各测三次。固定保留同一条 Trace，释放观察器前后的托管内存差由 1052304 B 降至 83216 B。归一化随机 trial_id 后 20494 行逐字节一致，4096 次请求及模拟回执均保留，报告字段相同。check.py 通过 2387 条断言和全部既有检查，临时兼容编译 0 错误。新增 EditMode 迟到样本用例，Unity 未运行，真机暂缓。恢复先复测，再检查操作面板、跑全库测试及更新文档。

## 2026-12-27 05:11:30 · distinguish missing contact data from measured clearance · 检查点 cd47242

面板增加中文夹具状态、拒绝原因和手侧输入说明，区分无本步数据、接触冲突和未匹配。夹持、工具抬升、正常松夹均须有当前碰撞批次。日志保留 tip_batch 标记，缺少有效深度时峰值和最长穿入步数同为 null，实际测量到零仍为 0。报告兼容旧记录中缺测的零步占位。非有限深度不计为穿入。
python Tools/R4Interaction/check.py 通过 2405 条断言和 185 个异常变体，其中新增 24 组将夹取批次改成过期的记录。兼容编译 0 错误，UI 仍待 Unity 桌面验证。真机按用户要求暂缓。下一步按当前 SHA 运行全库 pytest、完整兼容编译和长试次，更新文档。

## 2026-12-27 05:13:16 · record hand control, feedback retention and offline validation evidence · 检查点 f620eba

北京时间 05:00:11 恢复，本轮约 13 分钟，未满一小时。分支 r4/interaction-tool-haptics，最后代码提交 f620eba68182c9488e592bf65eaa7b478f90afb9。已复核 HEAD、工作树、git diff --stat、git diff --check 与远端。O 处理交接和失追的旧输入、穿入缺测。T 处理左右持柄授权、滑条失效和同时松手松夹，24 组过渡符合预期。H 限制模拟命令缓存、过滤跨手迟到样本。最终长试次复测 4096 组请求与回执完整，观察器内存差 83216 B，主事件相比初版只将 12 个未知持续步数改为 null。所有改动仅在 R4Interaction 内。
python Tools/R4Interaction/check.py 和单独的 baseline.py 退出 0，6 项结构、2405 条独立断言、185 个损坏反例、4 类切片对照均符合预期。python -m pytest -q 退出 0，275 通过、0 失败、0 跳过，另有 181 个子测试通过，1 条 anyio 弃用警告。dotnet build /workspace/scratch/r4only/R4.csproj --no-restore --no-incremental 退出 0，3 条既有宿主警告。云端没有 Unity Editor，源码预期 21 个 EditMode、7 个 PlayMode，均未运行。实际手动操作、碰撞装盘、旧任务回归和帧性能待桌面验证。全部真机项目用户暂缓。
恢复按 HANDOFF.md 先核对远端、工作树和空档，复跑 check.py。下一次优先核查多目标争抢、持柄稳定期间夹口滑条抖动和装盘越沿的物理证据。

## 2026-12-27 06:07:10 · reject conflicting object snapshots before scoring contact dwell · 检查点 86b5a25

06:05:36 可核查的恢复点距上次 05:13:16 检查约 52 分钟，空档不补记。独立工作树 r4/interaction-tool-haptics 干净，HEAD 与远端同为 86b5a25733b79a30edc5cb39677d8ed99ad960ba，远端基线仍为 6ffc1f0。已查工作树、diff、失败记录、包和工程版本，未发现适用 AGENTS.md。python Tools/R4Interaction/check.py 起点 2405 条断言和 185 个异常变体通过。
O 先复现同一步内候选重复且冲突时仍选杯的独立测试失败。注册层已有去重，本次防止异常采样绕过仲裁。整批预检实例编号、五指位和唯一性，重复或倒退步清除累计。两个种子、三种布局、三种遍历顺序覆盖重复、冲突、持有及恢复。复测 check.py 退出 0，6 项结构、2617 条断言和原有日志、切片对照通过，双手 12 物 4096 步预热后仲裁分配 0 B。H 仅回归模拟反馈。Unity 用例新增 2 条源码，编辑器缺失，全部真机按用户要求暂缓。恢复从本提交核对工作树并复跑 check.py，下一步验证 T 夹口临界值和越沿。

## 2026-12-27 06:08:23 · stabilize near-closed simulated jaw input for both tools · 检查点 309837c

T 已复现接触稳定时从 100% 拖至 95.9% 即触发主动松夹。改用闭合 >96%、松开 ≤90% 两个桌面仿真阈值，原始滑条值单独保留，闭合阶段目标为最小开口，仍按各工具速度限幅。手指主动松开、关节变化或失追立即清除，不受滑条滞回影响。面板已加当前操作提示。独立测试按先读接触后驱动夹头的顺序覆盖左右手、两工具的临界抖动和一次性松夹。
python Tools/R4Interaction/check.py 退出 0，2801 条断言通过，24 组过渡和 185 个异常变体符合预期。Unity 新增 2 条 EditMode 源码尚未执行，未校准桌面操作手感。O/H 仅复跑，硬件用户暂缓。恢复从本提交复跑 check.py，下一步检查盘沿部分重叠、返回盘内及装盘记录。

## 2026-12-27 06:11:11 · verify full target clearance and continuous grip across the plate rim · 检查点 30cd0bd

T 新反例在修改前失败，已入盘的目标高位退回盘沿后仅需稍向内移动就能重新获得装盘资格。改为整颗青果或橡皮投影完全在盘外并抬过 24 mm 后开始，整个投影进入内圈才可降低，退到盘沿需重新从盘外越沿。内半径 71 mm，外侧按 32 段盘壁的角点取保守包络 76 mm，橡皮按刚体姿态投影八角。重用原有速度、支撑和 16 步落稳条件。重复、缺步、原柄失效、落稳前滚出都清理资格。同步显示越沿状态。O 取消过期的工具搬运标记，H 仅回归。
python Tools/R4Interaction/check.py 退出 0，2840 条断言、185 个异常变体和旧切片标量对照通过。dotnet build /workspace/scratch/r4only/R4.csproj --no-restore 兼容编译通过。新增旋转橡皮 EditMode 和自由落果盘底接触 PlayMode 源码，Unity 未运行。物理操作、容差和手感待桌面验证，真机用户暂缓。恢复从本提交复跑 check.py，下一步闭合事件报告的越沿证据。

## 2026-12-27 06:14:55 · audit paired rim crossings and settle timing across feedback conditions · 检查点 65f25a0

复现旧审计缺口。把合成的第一件 T.tool_lift 改成 tip_contact 后仍返回 [310, 311]。新夹具试次声明 plate_v=1。O.release 保留盘外和入盘步，O.placed 写入落稳计数。报告逐步核对夹取、抬升、松夹与同一步 O 事件、原手、目标、越沿先后和最早落稳时间。无越沿的正常松夹保留为空。改版前 32 份临时合成记录可读且 plate_routes 为 null。
python Tools/R4Interaction/check.py 退出 0，4632 条独立断言，32 个双目标合成试次。左右手和两工具各测正常装盘、第二件仅从盘沿开始，两情形各对照四种反馈。O/T 记录一致。每次静默无 H 记录，视觉 12 次观测，模拟和无设备各 12 次观测、4 次请求及 4 个对应回执。新增 76 个损坏变体全部拒绝，累计 261 个。未做场景物理试验，硬件用户暂缓。恢复从本提交复跑 check.py、baseline.py、全库 Python 与工程外兼容编译。

## 2026-12-27 06:16:42 · document dual-target controls and offline regression evidence · 检查点 7690b2a

06 点复查，距可核查的 06:05:36 恢复点约 11 分钟，未满一小时。开发分支 r4/interaction-tool-haptics，最后代码提交 7690b2af09194ea162f30a7e7030fdc9869ebccb。已核对 git status、HEAD、工作树、git diff --stat、git diff --check 与远端，推送前远端仍在 86b5a25，基线 6ffc1f0 未变。本轮改动限 R4Interaction 三个目录。
O 增加整批冲突拒绝和恢复。T 增加模拟滑条滞回、目标投影和连续越沿判断。H 四条件双目标试次的 O/T 记录一致，诊断回执按模式核对。确认所有修改前反例及修复见 TEST_REPORT.md。python Tools/R4Interaction/check.py、单独的 baseline.py 均退出 0。6 项结构、4632 条独立 C# 断言、32 个双目标合成试次、261 个异常变体和 4 组切片对照符合预期。python -m pytest -q 退出 0，275 通过、0 失败、0 跳过，181 个子测试通过，1 条 anyio 弃用警告。dotnet build /workspace/scratch/r4only/R4.csproj --no-restore --no-incremental 兼容编译退出 0，0 错误、3 条宿主既有警告。
云端仍缺 Unity Editor，26 个 EditMode、8 个 PlayMode 为源码预期，均未执行。手动双杯、连续装盘、反馈视觉、真实碰撞与旧任务场景待无设备桌面复验。全部真机项目用户暂缓。下一次按 HANDOFF.md 核对分支、远端、空档、工作树及失败日志，复跑 check.py。优先核查夹取后重新抓取同一实例、两件交错落稳时的记录和桌面交接边界。

## 2026-12-27 07:01:29 · separate trial credit from current rest and re-grasp state · 检查点 dc14405

北京时间 06:58:37 恢复，距上次 06:16:42 约 42 分钟，空档无补记。独立工作树 r4/interaction-tool-haptics 原先干净，HEAD 与远端同为 dc14405febe022e58bc2353335fc5e7d1e5d7eed，远端基线未变。已核对 AGENTS.md、Unity 版本与依赖、进度、失败记录和 git diff，未见冲突。起点 python Tools/R4Interaction/check.py 通过 4632 条断言、261 个异常变体。
O/T 新增测试先在已计分目标再次移动时报错。当前稳定步数、脱落与累计计分现已分离。已得分的物体再次有效放稳仍只记一次，握柄在完成放稳后松开不会改变物体的稳定状态。无主抬升按每次从低位升高记录，去除旧抬升状态造成的漏记。H 仅回归。复测 check.py 退出 0，4728 条断言、原 261 个异常变体均符合预期。新增 3 条 EditMode 源码未执行，真机用户暂缓。
恢复从本提交复跑 check.py，下一步复核双手交接时两侧的采样、动作中断和掉落归因。

## 2026-12-27 07:03:43 · require consecutive observed steps and a valid giver sample for handoffs · 检查点 368e71e

O 在修改前复现重复和倒退采样提前凑满落稳步数。现已接入宿主完成步号，旧样本不推进，观测间断清除未完成的搬运、放稳和连续穿入。区分接手方与原手的当前物体采样，仅在两者均有效的连续空中交接继承搬运。原手缺测时保留新手的真实持有，记录原方丢失，禁止继承得分。为后续审计保存释放步和本次不间断稳定起点。
python Tools/R4Interaction/check.py 退出 0，4768 条断言、261 个异常变体通过，T/H 合成对照无差异。dotnet build /workspace/scratch/r4only/R4.csproj --no-restore 增量兼容编译通过。新增 2 条 EditMode 源码未执行，双手接触仍待无硬件 Unity 验证。硬件用户暂缓。恢复按本提交复跑 check.py，下一步用临时合成记录检验交错装盘和同物重抓时的落稳来源。

## 2026-12-27 07:07:03 · verify release provenance for retries and interleaved plate settlements · 检查点 7e42135

审计反例复现于 7e42135 的临时合成试次。将两个方向的正常交接放稳事件提前到松手同一步，旧工具均仍接受 #101。桌面新记录声明 settle_v=1，保存各物体配置、对应释放步和连续稳定起点。O.lost 记录缺测原因。报告核查放稳归属、稳定时长以及累计与当前状态。旧日志无此证据时不补写。首轮自测发现杯子的稳定步数被旧盘沿字段检查误拒，已将该字段限定在相应版本的 O.placed。
新增 20 组合成试次覆盖双向交接、原手缺测、同一实例重抓、得分后再抓或滑脱和两件交错放稳。不同目标按同一固定步推进，#310 先松夹，#311 第 31 步先放稳，#310 第 35 步放稳。python Tools/R4Interaction/check.py 退出 0，6488 条断言、152 个新增异常变体与原 261 个均符合预期。兼容编译通过。没有运行 Unity 或真机，真机用户暂缓。恢复从本提交复跑 check.py，下一步验证模拟反馈与持有、滑移证据的关联。

## 2026-12-27 07:09:39 · align contact display with the observer and reject unsupported slip cues · 检查点 29d4f50

H 复现删除 slip_m 后报告仍接受滑移提示。现校验首次接触间隙、持有及滑移开启阈值，同区同原因当步只允许一次。分区显示采用观察器的接触、稳定和滑移滞回状态，明确区分确认、释放、分离、脱落和过深。相同优先级与间隙的多个目标标为多物，不借用遍历顺序指定目标和读数。显示仅汇总各对象观察结果，不影响控制或计分。
python Tools/R4Interaction/check.py 退出 0，6810 条断言通过，新增 8 个无效提示反例均被拒绝，累计 421 个异常变体。临时对照脚本首次误读归档失败测试特意构造的同名目录，改为仅比较实际非空反馈文件。70 份文件、2907 行，去除随机 trial_id 后全部字段相同。兼容编译通过，新增 3 条 EditMode 源码，未运行 Unity。真机用户暂缓。恢复从本提交重跑 check.py，下一步核查重复事件的瞬时标记及 Unity 验收源码，完成全库回归。

## 2026-12-27 07:10:45 · suppress replayed lift and drop edges and verify cup export in PlayMode tests · 检查点 cc8c9ac

O 追加反例发现，重复步被拒绝时上一物理步的无主抬升标记仍为真。将抬升、掉落归因、丢失原因的瞬时标记清理提前到旧步判断之前。左右杯 PlayMode 源码补充核验正式结束导出的事件，按物体检查 20 步落稳、释放和第一稳定步，以及最终状态。未改动旧任务。
python Tools/R4Interaction/check.py 退出 0，6820 条断言通过，421 个异常变体全部拒绝。兼容编译通过。T/H 合成回归通过，34 个 EditMode 和 8 个 PlayMode 为源码计数，未运行。真机用户暂缓。恢复从本提交执行全库 pytest、完整兼容编译和最终检查。

## 2026-12-27 07:12:14 · record repeat-grasp, interleaved settlement and feedback validation · 检查点 734e782

北京时间 06:58:37 恢复，本次连续运行约 13 分钟，未满一小时。已复核独立分支 r4/interaction-tool-haptics、HEAD、工作树、git diff --stat、git diff --check 和远端。最后代码提交 734e782225e5136d45be2ce8152ac8ca612dc1a8，推送前远端为 dc14405，审查基线仍为 6ffc1f0。所有变更限 R4Interaction 三个目录。O 修复已计分物体再次移动或脱落后的当前状态、重放和交接缺测。T 区分不同释放与交错落稳，H 统一显示与观察器并核对提示依据。失败样例、修复和复跑方法见 TEST_REPORT.md 与 HANDOFF.md。
最终 python Tools/R4Interaction/check.py、python Tools/R4Interaction/baseline.py 退出 0，6 项结构检查、6820 条独立断言、421 个异常变体、4 个新旧切片标量对照均符合预期。python -m pytest -q 退出 0，275 通过、0 失败、0 跳过，另有 181 个子测试通过和 1 条 anyio 弃用警告。dotnet build /workspace/scratch/r4only/R4.csproj --no-restore --no-incremental 退出 0，3 条既有宿主警告、0 错误。
Unity Editor 缺失，34 个 EditMode 和 8 个 PlayMode 均为源码计数，未执行。连续物理抓取、现场显示、旧场景与性能仍待无设备 Unity 验收。真机按用户要求暂缓。恢复按 HANDOFF.md 核对远端、工作树与间隔，复跑 check.py。下一轮优先核对试次中断与快照中的持有关系、记录能否识别错配的最终状态以及连续失效后的反馈恢复。

## 2026-12-27 08:01:49 · audit tool shutdown against the last observed owners · 检查点 c3d76f9

北京时间 07:59:34 恢复，距上次 07:12:14 约 47 分钟，空档无补记。工作树 r4/interaction-tool-haptics 干净，HEAD 与远端同为 c3d76f9fcdf09bfc735e0cce1ee876d2d27d18f9，基线 6ffc1f0 未变。已核查 Git 状态、工作树、差异、进度、失败记录、Unity 2022.3.62f3c1 及包依赖，未发现适用的 AGENTS.md。起点 python Tools/R4Interaction/check.py 通过 6820 条断言、421 个异常变体。
O/T 用临时合成归档修改 T.reset 的手侧、持柄者、夹持目标、对象、原因或事件种类，旧报告对这 6 种损坏均仍给出 ended。现于清理前保留持有清单和持柄手侧，核对工具重置的归属、有效性、顺序、夹持清零及终态汇总的工具身份。明确区分关闭时清理和主动释放。4 组左右手和夹具组合新增 36 个异常变体均拒绝。复跑 check.py 退出 0，6820 条断言通过，累计 457 个异常变体，H 仅离线回归。云端缺少 Unity Editor，用户暂缓真机。恢复从本提交复跑 check.py，下一步用快照和中断样例核对实际状态与事件。

## 2026-12-27 08:05:16 · persist the last observed object frame in snapshots and interrupted trials · 检查点 5477eaf

O/T 新版桌面记录声明 frame_v=1。仅在快照和结束时读取已经求解的 Transfer，保留步号、持有关系、释放和稳定进度、当前与累计放稳、跌落及穿入。首步前 last_frame 为 null，工具强制清理不生成虚假松夹。审计按物体核对事件、保持者、汇总和稳定时序，旧记录不补写测量。
python Tools/R4Interaction/check.py 退出 0，7060 条断言。双杯、餐夹、镊子和两手分别覆盖首步前重开、持有时失焦、等待落稳时停用及正常结束，共 24 个合成试次和 60 份快照。最后快照与归档逐份一致，102 个快照变体、12 个终态错配变体均拒绝，累计 571 个。H 回归无变化。兼容编译通过。PlayMode 时间停止及左右杯用例增加终态断言，Unity 未执行，真机用户暂缓。恢复从本提交复跑 check.py，下一步检验停止后同一试次更换观察器和缺测恢复。

## 2026-12-27 08:10:26 · latch feedback shutdown for the lifetime of a trial · 检查点 32764aa

H 在右手失追后重新给同一试次创建观察器，旧实现仍接受新模拟提示。已将注册和停止状态绑定到试次，拒绝重复注册、替换与同次恢复。新试次从两步确认重新开始。启用末帧记录的非静默模式另存一次 H.stop，记录原因与步号，无强度、传感器测量或延迟。失追先标记受影响手的失效记录，再停两侧，保留其余物体和工具记录。未改控制器适配器。
python Tools/R4Interaction/check.py 退出 0，7376 条断言通过。三个离线模式各测 7 种停止原因，共 21 个合成试次和 42 份快照，新增 105 个损坏变体均按预期拒绝，累计 676 个。O/T 回归通过。增量兼容编译通过。新增 3 条 EditMode 用例源码，Unity 未运行，真机用户暂缓。恢复从本提交复跑 check.py，下一步检查缺测与过量穿入相邻时的提示记录并做全库回归。

## 2026-12-27 08:11:53 · preserve deep contact warnings across missing samples · 检查点 3168406

H 新复现为第 12 步接触丢失并脱落、第 13 步继续缺测、第 14 步穿入 3 mm。原显示已变成穿入但日志和最近提示仍停留在脱落，新增断言在修改前退出 134。改为按连续且有效的过量穿入区间去重，非有限值和缺步结束连续段，超过 2 mm 的穿入仅记警告，代理为空且无请求，恢复仍要求两步确认。
三种离线反馈条件、双手、手指、掌面与两夹头共 24 组，每组增加 7 条检查。python Tools/R4Interaction/check.py 退出 0，7544 条断言通过，676 个损坏变体均拒绝。增量兼容编译通过，新增 1 条 EditMode 源码未执行。O/T 未调整，真机用户暂缓。恢复从本提交复跑 check.py，下一步交叉核对同一夹取中途停反馈时的物权、快照、得分与静默对照。

## 2026-12-27 08:13:23 · compare interrupted feedback with silent cup and tool transfers · 检查点 0fe1b2b

O/T/H 联合回归以双杯、餐夹、镊子各两手和四个结束时刻的 24 个静默试次为对照，新增视觉、模拟和无设备 72 个试次及 180 份快照。长试次第 5 步持有并抬升时仅在规则层注入 User 停止，之后继续同样的释放与落稳输入。逐份比较 O/T 全部行，去除 trial_id、seq、condition、feedback_stop_v 和 feedback_count 后完全一致。逐份核对 H 停止前后的观测、请求、接收和无设备回执，未发现补发。
python Tools/R4Interaction/check.py 退出 0，6 项结构、9074 条独立断言、676 个异常变体和 4 组切片对照符合预期。没有验证物理轨迹或界面输入。真机用户暂缓。恢复从本提交执行 check.py、全库 pytest 和完整的临时兼容编译，再核对文档和远端。

## 2026-12-27 08:14:44 · document interruption evidence and offline regression results · 检查点 918ec96

北京时间 07:59:34 恢复，本次连续运行约 15 分钟，未满一小时。已复核 r4/interaction-tool-haptics、HEAD、工作树、git diff --stat、git diff --check、进度、失败样例和远端。最后代码提交 918ec96af83d9fa2026cd4ec70ac347caac27ece，推送前远端 c3d76f9，审查基线仍为 6ffc1f0。改动限三个 R4Interaction 目录。O/T 增加最后观测、快照和清理前的持有者检查。H 停止状态绑定试次，单独记录停止和缺测后的穿入警告。三模块联合检查的 72 个非静默试次及 180 份快照与静默对照一致。复现、实际范围和限制见 TEST_REPORT.md。
python Tools/R4Interaction/check.py、python Tools/R4Interaction/baseline.py 退出 0，6 项结构检查、9074 条独立断言、676 个损坏变体和 4 组原切片条件符合预期。共审计 284 份快照。python -m pytest -q 退出 0，275 项通过、0 失败、0 跳过，另有 181 个子测试通过和 1 条 anyio 弃用警告。dotnet build /workspace/scratch/r4only/R4.csproj --no-restore --no-incremental 退出 0，3 条既有宿主警告，0 错误。
云端缺少 Unity Editor。38 个 EditMode、8 个 PlayMode 仅为源码统计，物理抓放、连续装盘、现场显示、旧场景和性能未实测。真机由用户暂缓。恢复按 HANDOFF.md 核对远端、实际 HEAD、工作树与空档，再执行 check.py。下一轮优先检查快照和归档写入失败后的重试、跨试次隔离和长试次内存占用。

## 2026-12-27 09:06:32 · retain failed snapshots at the original solver step across trial resets · 检查点 110e324

北京时间 09:03:03 恢复，距上次 08:14:44 约 48 分钟，空档未补记。已核对远端、HEAD、工作树、git diff --stat、git diff --check、进度、失败记录、任务规格和包依赖。工作树干净，开发分支与远端同为 110e3240b15e7c399b53ba25052892a3cd58cb36，审查基线 6ffc1f0 未变。未发现适用的 AGENTS.md。起点 check.py 通过 9074 条断言、676 个损坏变体。
旧版本遇到 snapshots 被文件占用时，第 5 步快照失败，队列仍为 0，恢复后再次点击得到第 6 步。现在将末帧、文件名和两条流的写入边界同时冻结。O/T、H 只共享已写入的字节，重试时不读取变化的运行状态。面板分别提示待保存试次和快照。按试次重新开始以及夹具或手侧变化时，失败的记录仍可单独重试。
python Tools/R4Interaction/check.py 退出 0，6 项结构检查、9751 条独立断言、676 个异常变体和 4 个切片对照符合预期。连续阻塞快照及一份归档，再分批恢复，240 份快照与 96 份正式归档的双流均与原步对照逐字节一致。这些副本不另计试次。临时兼容编译通过，新增 EditMode 和 PlayMode 各 1 条源码。未安装 Unity 2022.3.62f3c1 Editor，未运行场景测试，真机用户暂缓。恢复后从本提交复跑 check.py，下一步检查长试次的内存占用及复查快照和最终记录间的一致性。

## 2026-12-27 09:08:41 · reuse UTF-8 conversion storage and probe long snapshot queues · 检查点 a1f7f57

O/T/H 记录使用复用的字符数组写入 UTF-8 块，减少逐条分配完整字符串，超长元数据独立编码。.NET 8 Release 在 32768 步合成双手 12 件视觉输入下，a1f7f57 与本次各跑 3 次，线程累计分配 29551616 B 降至 19543216 B，减少 33.87%，保留内存 4989416 B 增至 4991496 B。连同起点 110e324 共 9 份报告，统一随机 trial_id 后报告相同，两份日志逐字节相同。新增 --retry-probe 在保留整份试次时测 64 份写盘失败快照的队列开销，3 次差值均为 61120 B，仅为独立进程探针估计。
python Tools/R4Interaction/check.py 退出 0，9764 条断言通过，676 个异常变体均拒绝。新增 1024 步试次的 8 份跨块重试快照分别核查两个文件的原始字节边界。临时兼容编译通过。未测 Unity 帧率、实际场景与进程总内存。真机用户暂缓。恢复从本提交重跑 check.py，下一步对比快照与最终归档，尝试识别独立检查不易发现的跨试次错配。

## 2026-12-27 09:11:10 · verify snapshots against the final trial and reject ambiguous JSON evidence · 检查点 b71e840

O/T/H 旧报告接受了种子单独变更的快照、重复 seed、末帧重复 owner 和指数溢出。新增 report.py <快照目录> --archive <正式试次目录>。两者各自审计后，再对比试次 ID、时间边界、双流逐行前缀与累计测量。同一步结束还核对末帧，快照私有末行不计入前缀。重复 JSON 字段和非有限数值单份检查即拒绝。
python Tools/R4Interaction/check.py 退出 0，9764 条独立断言、292 份快照配对、84 个新增异常样例均符合预期，累计 760 个反例。命令行对有效配对返回报告，误用快照作正式归档退出 2。未执行 Unity 或真实场景测试，真机用户暂缓。恢复从本提交复跑 check.py，下一步核对 6 件及 12 件布局中方形物体压线的判分，复跑全库回归。

## 2026-12-27 09:13:21 · require the rotated footprint of desktop blocks and erasers to fit the target · 检查点 87bf998

O 用 6 件和 12 件两种布局、17 与 81 两个种子中的 20 个方形实例复现边角出圈仍计分。旧算法按中心到圆心距离加半宽判断，中心偏移 38 mm 时判为 56 mm，实际最远角 58.822 mm，超过 58 mm 半径。现与镊子盘内判据共用八角投影检查，按求解后的刚体旋转判断。证据面板对参考或持有的积木和橡皮显示是否完整入圈。杯子、水果、原有任务和放稳步数未改。
python Tools/R4Interaction/check.py 退出 0，10729 条断言通过。新增 240 组左右手、偏移、旋转或倾斜的合成搬运。120 组完整入圈第 16 个稳定步计分，120 组越界没有计分。另测移出后再进入不追补分数。工具和反馈回归通过，760 个损坏或错配变体均拒绝。面板及 Unity 源码在临时兼容工程编译通过，未运行 Unity 或真机。恢复后从本提交执行最终 check.py、全仓 pytest、非增量兼容编译，复核文档与发布边界。

## 2026-12-27 09:14:51 · record retry, archive comparison and desktop placement evidence · 检查点 d32bbee

北京时间 09:03:03 恢复，本次连续运行约 12 分钟，未满一小时。已复核 r4/interaction-tool-haptics、HEAD、工作树、git diff --stat、git diff --check、进度、失败样例和远端。最后代码提交 d32bbee69640651e2db84cc7e3c8761942ae957f，推送前远端 110e324，审查基线仍为 6ffc1f0。所有改动限三个 R4Interaction 目录。O 修复积木和普通橡皮的边角越界计分，T 复用相同的投影检查，H 与 O/T 在重试时保留原步记录，支持快照与正式归档配对。失败复现、测量方法和恢复命令见 TEST_REPORT.md 与 HANDOFF.md。
最终 python Tools/R4Interaction/check.py、python Tools/R4Interaction/baseline.py 退出 0。6 项结构、10729 条独立断言、760 个异常变体、292 份快照配对和 4 个切片对照符合预期。python -m pytest -q 退出 0，275 项通过、0 失败、0 跳过，另有 181 个子测试通过和 1 条 anyio 弃用警告。dotnet build /workspace/scratch/r4only/R4.csproj --no-restore --no-incremental 退出 0，3 条既有宿主警告，0 错误。
Unity Editor 缺失。41 个 EditMode 和 9 个 PlayMode 仅统计源码，物理抓放、连续装盘、界面、旧任务和性能均待桌面仿真。真机由用户暂缓。下次恢复按 HANDOFF.md 核对实际分支与远端、工作树、空档，复跑 check.py。优先检查多物密集接触时的选择证据、夹头碰撞时序，以及长试次报告在大量拒绝事件下的开销。

## 2026-12-27 10:06:56 · consume jaw batches once and exclude separated or invalid working faces · 检查点 1205734

北京时间 10:03:44 恢复，距上次 09:14:51 约 49 分钟。已核对工作树、远端、实际 HEAD、差异、进度及失败记录、包依赖与上传规格。未发现适用的 AGENTS.md。开发分支起点 1205734386d14ab79311fa6521268c66eb46894b 与远端一致，基线仍为 6ffc1f0。工作树干净，起点 check.py 通过 10729 条断言。空档未补记。
T/H 根据旧的碰撞点转换方法向 Clamp 输入两侧各有 0.25 mm 正间隙的合成样本，餐夹及镊子均在三步后错误取得 #310。现区分临近与有效接触，过滤非有限测量和无效法线，保留最深穿入，等强点按固定顺序取样。每批仅允许下一物理步读取一次，迟到回调不能填回已经消费的批次，夹头背面不提供接触代理。
python Tools/R4Interaction/check.py 退出 0，11380 条独立断言、28 组夹头与模拟反馈序列、3 种固定步长通过。760 个异常变体及 O 回归符合预期。临时兼容编译通过。新增 3 条 EditMode 源码，扩充 PlayMode 双夹头用例。缺 Unity 2022.3.62f3c1 Editor，未执行 PhysX 验证，正间隙过滤在接触抖动时的容差仍待桌面观察。真机用户暂缓。恢复从本提交复跑 check.py，下一步检查密集接触与重复拒绝事件的记录。

## 2026-12-27 10:10:07 · record separate air grips and explain ambiguous multi-object choices · 检查点 50b6173

O 用旧面板中的原因去重条件和实际 Arbiter 复现先松后空握、第 4 步松开再第 5 步空握，两次拒绝均漏记。按手侧和试次独立跟踪握住请求，持续相同拒绝只记一次，松开后重新计数。新增候选数、达到三步数与并列编号。编号排序仅用于解释并列，不参与选取。记录姿势参考与实际抓取，审计参考和误抓累计数的一致性。追踪不可用时不补造候选数。
两个种子 × 2、6、12 件 × 双手 × 正序、逆序、随机共 36 组。第 2、5 步空握均记录，第 9 步 #101 和 #102 并列拒绝，第 11 步实际 #101 与参考 #102 不同。python Tools/R4Interaction/check.py 退出 0，12208 条独立断言通过，初版 60 个排名变体均拒绝。增加误抓与参考冲突后定向复跑 check_dense 共拒绝 72 个。12 件双手 4096 步预热后托管分配 0 B。T/H 离线回归与临时兼容编译通过。Unity 未执行，真机用户暂缓。恢复从本提交复跑 check.py，下一步测量长试次多次拒绝的报告内存。

## 2026-12-27 10:11:41 · bound optional rejection detail without skipping any audit checks · 检查点 572303d

O/T 增加 report.py --rejection-limit N，仍逐条读取及校验，仅保留 rejected 列表最后 N 项，注明总数与省略数，默认完整保留。配对快照时不重复保存正式记录的拒绝明细。H 记录与核查方式不变。
--rejection-probe 在 12 件、双手、16384 步间交替注入无支撑及单步接触，生成 32768 条拒绝。原报告和新默认报告逐字节相同。--profile 原审计峰值 4691380 B，新默认 4698726 B，限制至 32 条三次分别为 91306、91621、91497 B。两类各 16384 次，其余报告内容一致。python Tools/R4Interaction/check.py 退出 0，12209 条断言、5 个显示上限、4 个非法参数、3 份省略区域内的损坏记录均符合预期，累计 835 个损坏变体。Unity 未运行，真机用户暂缓。恢复从本提交复跑 check.py，下一步核验夹持事件能否排除错误夹口间距和朝向，再完成全仓回归。

## 2026-12-27 10:13:18 · cross-check jaw span, surface normals and penetration on confirmed tool transitions · 检查点 81eea40

T 在餐夹和镊子的合成装盘记录中只将首次夹口改成 999 mm，旧报告仍给出两件得分。新版对已知夹具核验夹口范围。jaw_contact_v=1 在夹住、抬升、松夹三类成功事件上保留并核查持柄新鲜度、双侧朝向、接触点轴向距离和最大穿入。两个损坏原例均拒绝。复跑旧版 32 份装盘记录全部可读，未写入的几何信息不补造。
python Tools/R4Interaction/check.py 退出 0，12209 条断言通过。4 个夹具与手侧组合、每组 3 类事件各注入 10 个几何异常，本次新增 120 个均拒绝，含原有路线错误共 196 个，全套共 955 个异常变体。O/H 回归、临时兼容编译通过。Unity 未执行，真机用户暂缓。恢复从本提交执行非增量兼容编译、check.py、全库 pytest，核对发布范围。

## 2026-12-27 10:14:52 · document dense grip evidence, tip sampling and refusal audit measurements · 检查点 8c1ec91

北京时间 10:03:44 恢复，本次连续工作约 11 分钟，未满一小时。核查工作树、分支、HEAD、git diff --stat、git diff --check、失败样例和远端。最后代码提交 8c1ec91eb442b4f2023facd7fe6908a58aa82876，推送前远端 1205734，基线仍为 6ffc1f0。所有改动限 R4Interaction 的源码、工具和文档。O 补齐独立空握和并列证据，T 修复正间隙误夹和批次重用，H 避免背面与无效触点提供代理，报告可限制拒绝明细并核验夹持几何。复现与实测详见 TEST_REPORT.md。
最终 python Tools/R4Interaction/check.py、python Tools/R4Interaction/baseline.py 退出 0，6 项结构、12209 条独立断言、955 个异常变体、292 份快照配对及 4 个切片对照符合预期。python -m pytest -q 退出 0，275 项通过、0 失败、0 跳过，另有 181 个子测试通过和 1 条 anyio 弃用警告。dotnet build /workspace/scratch/r4only/R4.csproj --no-restore --no-incremental 退出 0，3 条既有宿主警告，0 错误。
缺 Unity Editor，45 个 EditMode 与 9 个 PlayMode 均为源码计数。未测场景夹持间隙抖动、实际装盘、界面与旧任务物理回归。真机用户暂缓。恢复按 HANDOFF.md 核对远端、HEAD、工作树、间隔和失败样例后复跑 check.py。下一轮优先检查连续夹取中的单侧接触中断与再闭合、手与夹具同时争抢同一目标，以及报告能否区分手动撤回和约束丢失。

## 2026-12-27 10:57:45 · 本轮恢复 · 检查点 96233fe

北京时间上次记录 10:14:52，间隔约 43 分钟。核对原工作树与远端同为 96233fe，基线 6ffc1f0，工作树干净。原自检通过 12209 个断言。10:59:27 在独立测试复现徒手占有刚解除，夹具沿用旧合夹输入自动夹住目标。当前正在修复连续夹取恢复、争抢和释放证据，保留同一每小时复查任务，避免重复写入。真机按用户要求暂缓。

## 2026-12-27 11:00:52 · cancel interrupted jaw gestures and reserve both tips against hand claims · 检查点 96233fe

旧代码的首个失败为 stale auto-grab: owned after 0。T 将左右单侧接触和原约束目标一并对照徒手绑定，避免只查左夹头。发生占用、已开始三步确认后中断或换物即撤销旧输入，重新按下后重新累计。无占用且尚未形成有效夹对时允许正常接近。O 继续使用宿主实际绑定，已有夹持期间手部不累计，H 沿用原观察器。
python Tools/R4Interaction/check.py 退出 0，14777 条独立断言通过，含 80 组中断后重新越沿放稳、16 组接近对照和 8 组同物争抢。临时兼容编译 0 错误。增加 4 个 EditMode 源码用例，未执行 Unity，真机用户暂缓。恢复执行 check.py，下一步核查徒手释放、约束失效和夹具脱落事件报告。

## 2026-12-27 11:04:32 · separate voluntary releases, handoffs and physical drops in scoring and reports · 检查点 153f8d3

O 复现 unverified_binding misclassified: release。松手与无可核实持有者的残余绑定同时出现时归为 lost。按执行器新增记录的物体、原手侧和序号读取 physical_drop，滑移超限和无效物理各有原因。不会将一般手动张开产生的接触取消等同物理故障。桌面状态及 departure_v=1 报告区分主动释放、交接、滑脱和失效。T/H 原测试回归。
python Tools/R4Interaction/check.py 退出 0，14841 条独立断言，16 份左右手记录、234 个新矛盾变体及历史协议回退通过。临时兼容编译 0 错误。扩展两侧杯子 PlayMode 源码核对实际释放证据，Unity 未执行，宿主回调时序仍待无设备仿真验证。真机用户暂缓。恢复执行 check.py，下一步检验松夹与断约束同时出现的报告。

## 2026-12-27 11:07:46 · verify jaw detachment causes against grip, contact and ownership evidence · 检查点 ea7fac5

T 在旧报告分别把 lost 原因改成 open、unclamp 改成 joint_lost 均会被接收。新版 jaw_detach_v=1 核对当步合夹、断约束、占用、原持柄关系和工作面。试验中发现 owned 与 O.release_signal=true 的矛盾仍被接受，现已要求 O 的脱落和夹具核实的松夹互斥。缺少匹配双侧触点时不写入虚构距离与深度。
python Tools/R4Interaction/check.py 退出 0，15069 条独立断言。新增 76 组夹具异常，拒绝 784 个矛盾变体，原 24 组含模拟反馈的夹具过渡扩至 148 个变体。复核上轮 100 组旧日志，保留原结果、缺失字段为 null。临时兼容编译通过。未执行 Unity 和用户暂缓的真机测试。恢复执行 check.py，下一步反向复查已被夹住时的徒手请求能否在松夹后偷跑。

## 2026-12-27 11:10:03 · prevent a sustained hand grip from taking a freshly unclamped target · 检查点 52817d8

O/T 反向复现 old hand press stole released fruit。徒手对已夹住物体提供有效支撑时，仅该手针对该物体的旧请求失效。重复物理步不解锁，手动撤销或松手后重新累计三步。另一件可正常抓取。界面和 O.rejected 增加 retry_grip。持续争抢在餐夹连续装盘样例中仅记一次，第二件先于第一件放稳，两件各计一次。
python Tools/R4Interaction/check.py 退出 0，15197 条独立断言，含双侧、双目标、两种枚举次序及 H 模拟反馈回归。新增两个 EditMode 源码用例，临时兼容编译无错误。Unity 未执行，真机继续暂缓。恢复从本提交复跑独立测试、仓库 pytest、非增量编译和旧协议检查。

## 2026-12-27 11:11:42 · record recovery, two-way contention and departure validation evidence · 检查点 781888d

北京时间 10:57:45 恢复，连续约 14 分钟。已核对原每小时任务仍启用并更新复查重点，未创建重复任务。起点和推送前远端 96233fe，最后代码提交 781888d87092ba0fd2db16ed80e3e6e033a26e51。O/T 双向争抢、中断后的重新确认和释放证据已修复。H 模拟回归及归档检查见 TEST_REPORT.md。
python Tools/R4Interaction/check.py、python Tools/R4Interaction/baseline.py 退出 0。6 项结构检查、15197 条独立断言、2009 个异常变体、292 份快照核对、4 个 KitchenCut 标量对照符合预期。另复读 100 份旧合成记录及 8 个反例。python -m pytest -q 退出 0，275 项通过，另有 181 个子测试通过，1 条 anyio 弃用警告。临时 dotnet build /workspace/scratch/r4only/R4.csproj --no-restore --no-incremental 退出 0，3 条宿主既有警告，0 错误。
未找到 Unity Editor。51 个 EditMode、9 个 PlayMode 为源码计数，未实测。真机由用户暂缓，不作阻塞。恢复按 HANDOFF.md 核对进度间隔、远端和工作树后复跑自检。下一轮关注执行器记录滚动与重开试次、松手和约束解除跨步、夹持接触抖动以及切手时旧输入是否跨物体重用。

## 2026-12-27 11:26:06 · freeze motion credit during delayed hand opening and audit release latency · 检查点 2f16f24

北京时间 11:22:54 恢复，距上一条约 11 分钟。两工作树干净，与各自远端一致。交互起点 2f16f24，脑电 c0df6f2。复跑起点通过 15197 个断言。已在原每小时任务补充 R4.1 至 R4.6 的离线开发顺序和分支隔离，保持单 Agent。
复现 late_motion 失败，发出松手后仍被约束的位移能补出搬运信用。现在原手和有效约束仍在时显示等待，不再增加抬升、搬运和落稳，取消松手后重算位移起点。真正失去持有仍按原丢失路径处理。事件保留请求步，报告对正常徒手释放计算延迟。执行器序列漏段或重开时，缺失的脱落证据不作正常释放。
check.py 退出 0，15656 条规则断言，36 组跨步释放和 144 个错误时间变体通过，T/H 回归正常。新增两项 EditMode 源码，未运行 Unity。真机用户暂缓。恢复先执行 check.py，下一步检查夹持抖动及随机序列。

## 2026-12-27 11:28:56 · add passive slip trend warnings and reproducible offline stress checks · 检查点 e4bc0b9

T 增加按持柄关节、目标及连续采样隔离的滑移趋势提示。仅作桌面预警，不改变 3 mm 约束断开规则，不增加设备输出。交替抖动不触发。第一次测试的最后一次抖动已向上，连同下一步实际形成两次上升，修正对照起点后重测。50、90、100 Hz 两工具双侧共 12 组，第 6 步提示，第 10 步按硬阈值脱落。拒绝 60 个损坏预警。
check.py 通过 18165 条断言，含种子 1710 的 2048 组随机序列。另跑 --stress 1123 50000，640 万步未触发不变量错误，支持缩减与重放。临时兼容编译无错。新增仅当前分支触发的只读 GitHub Actions 工作流，本地解析 YAML 并执行等效入口，未宣称远端运行成功。Unity 未执行，真机暂缓。下一阶段恢复自检后接入离线动作评价。

## 2026-12-27 11:32:04 · measure virtual object paths and compare causal training previews offline · 检查点 8691460

R4.3 增加默认关闭的本地持物轨迹记录，只取仿真刚体中心。对应试次须先通过事件审计，轨迹分段隔离交接和漏步，缺测返回空值。按原始、固定和参考既往表现的自适应时间常数比较因果轨迹平滑，生成下一轮练习顺序。结果只用于离线研究，不写入控制或改变得分。按来源、时钟、版本、条件、种子、布局、物体及手侧分组。
check.py 通过 18177 条独立断言和 3 项训练逻辑单测，6 组确定性双杯合成序列验证前缀不变、拒绝重复、缺测保留、导出一致和 30 项运动样本错误。临时兼容编译无错。Unity 未执行，真机暂缓。恢复从本提交运行 check.py，下一步生成独立浏览器报告，核对回放和导出。

## 2026-12-27 11:35:52 · ship self-contained study playback, contact map and local JSON and CSV export · 检查点 7b397ac

R4.4 通过 study.py 从审计后的试次生成离线 index.html、study.json 和 metrics.csv。八轮双杯合成示例包含两次失败与六次完整放稳，允许演示自适应变化和同条件耗时趋势。未将演示数据作为真实治疗结果。check.py 通过 18181 条断言、6 项结构和 4 项分析测试，拒绝 40 个轨迹变体。浏览器第一次直接访问 file URL 被环境策略拦截，改为在无头 Chromium 中使用页面源文本。校正测试的首个事件步号和不兼容 CSP 的等待函数后，1440 与 390 宽度下的切换、投影、定位、播放、导出和导入均通过，网络请求为 0。未执行 Unity，真机暂缓。恢复从 check.py 及 check_dashboard.py 复跑。下一步在独立脑电分支进行离线评估。

## 2026-12-27 11:40:17 · check Unity evidence against the current source inventory without launching the editor · 检查点 c8ee937

R4.6 增加 unity_evidence.py。无输入仅输出 source_only 及源码清点，53 项 EditMode、9 项 PlayMode。提供两份 NUnit XML 时核对本模块用例完整名称去重、各方法个数、跳过和失败。仅给一份证据时退出非零。test_evidence.py 的两个独立测试使用内存合成 XML，覆盖两套的 16 个反例。不存在 Unity 通过结论。真机按用户要求暂缓。恢复先执行 check.py 和 pytest 并检查新工作流。

## 2026-12-27 11:44:25 · document offline replay, reproducible stress and evidence limits · 检查点 e157d3a

北京时间 11:44。交互代码 e157d3a 的 check.py、仓库 pytest 及独立稀疏检出复跑通过。18181 个 C# 断言，2253 个损坏变体被拒绝。仓库 281 项及 181 个子测试通过，1 条 anyio 弃用警告。压力测试另跑 640 万步。临时兼容编译 0 错误和 3 个既有警告。无头页面两种宽度通过，文件直接打开未核实。Unity 未运行，真机用户暂缓。脑电工作另在 r4/bci-motor-control-lab，已核实远端 5b84784。
恢复先核对两树 HEAD 与远端，再依 HANDOFF.md 运行离线自检、压力和示例。下一步核对跨手交接与缺采对路径和练习建议的影响，检查远端工作流状态。

## 2026-12-27 12:09:48 北京时间 · separate handoff directions and withhold whole-trial metrics on motion gaps · 检查点 a32ba8f

北京时间 12:06:18 恢复，距交互上次记录约 22 分钟。两树干净，远端和本地为 a32ba8f、5b84784，基线未变。复核附件第 1 至 4 节。起点 check.py 通过，种子 1206 扩展压力 50000 组、640 万步通过。GitHub 未返回上次工作流运行记录。
O 复现逆向交接算成第 4 个同条件样本、100 mm 路径缺采后误报 60 mm、开手第 10 步与第 12 步持握点冲突仍通过。修正后按首次持有选择既往训练记录，按整个交接顺序比较耗时，持有区间按物体计数。缺采与中途结束不更新练习历史。T 的持柄不算目标，H 及原始放稳得分未更动。check.py 退出 0，18191 个 C# 断言，新 10 组跨手试次和 15 个重叠反例符合预期，其余 O/T/H 自检通过。未运行 Unity，真机用户暂缓。
恢复运行 python Tools/R4Interaction/check.py，下一步核对界面缺采提示和同步交接标点。

## 2026-12-27 12:11:45 北京时间 · show handoff timing and sampling gaps in the offline player · 检查点 0bb1121

新增 --exchange-demo，持有区间、同一步交出与抓取、缺采提示可在浏览器中复核。上一版游标会同时保留交出方和接收方的标点，现在只画当前步实有采样。最初复用浏览器页加载第二份报告，未发现预期的 10 项。改用独立页面，从导出的源码检查两份报告。check_dashboard.py 在 1440、390 像素宽度通过双杯与单杯交接、漏采、延迟松手、文件导入导出和零外部请求检查。check.py 通过，种子 1123 另跑 640 万步通过。
未运行 Unity，未验证直接双击本地文件的浏览器策略。真机用户暂缓。恢复看 README.md 的两个离线入口，下一项加强合成 NUnit XML 对参数化用例的核对。

## 2026-12-27 12:17:28 北京时间 · match NUnit evidence to source argument values as well as case counts · 检查点 4f6327a

发现原检查器对手侧改为 99 的合成 XML 仍返回 xml_consistent。现在按源码参数值比对，规范化布尔值、浮点数和枚举，新增参数错换、缺失、重复等 8 个反例。test_evidence.py 3 项通过。工程外仅提取 EditMode 方法签名和属性并用 NUnit 发现空方法，得到 53 个完整名称，与检查器清点一致。未运行这些方法，没有 Unity 实测结果。PlayMode 仅清点 9 项。真机用户暂缓。
check.py 退出 0，18191 个 C# 断言、2268 个损坏变体，pytest 282 项及 181 个子测试通过，1 条 anyio 弃用警告。恢复先运行 unity_evidence.py，使用真实 XML 前需核对提交号。下一步整理本次离线结果并核实远端。

## 2026-12-27 12:18:42 北京时间 · record handoff coverage, regression totals and independent NUnit discovery · 检查点 f6d5b5c

北京时间 12:18 完成。代码 f6d5b5c 已核实远端，GitHub 未返回工作流运行记录。本次用时约 12 分钟。Git 原生连接已恢复，独立脑电分支核实为 ed1fd65。交互自检、仓库 pytest、两组压力和两种宽度的离线浏览器检查通过，明细见 TEST_REPORT。未启动 Unity，真机用户暂缓。
恢复先核对分支和远端，复跑 check.py、--exchange-demo 和 check_dashboard.py。优先查撤回张开、双物体同时持有与结束时未释放的持有区间，防止把不同原因的空段混为缺采。

## 2026-12-27 12:27:44 北京时间 · track cancelled openings and unfinished multi-object holds independently · 检查点 86f765d

北京时间 12:23:21 从 86f765d 和 ed1fd65 恢复，距上次记录约 5 分钟。两工作树干净，与各自远端及基线核对一致。原每小时任务已更新为五项重点。首版测试轨迹在撤销后只移动 10 mm，未达到原搬运阈值，已调整为 50 mm 后保留原判据。复现两次撤销时覆盖率误算 19/24，停止时仍持两杯被计作 0%。新增 wait_v、逐物体等待与撤销记录、末帧待松手核验和同一物理步结束后的驱动排他检查。未变更夹持、反馈或计分阈值。
check.py 退出 0，18271 个独立断言。新增 32 轮双杯并发与 32 份快照，40 个等待或持有矛盾被拒绝。暂停有证据时为 19/19，另一手确实缺一步时为 18/19。未完成持有时放稳率为空。T 与 H 原有回归通过。Unity 与真机按用户要求暂缓。恢复运行 check.py，再核对可视化及脑电分支。

## 2026-12-27 12:32:55 北京时间 · visualize independent hands and pending releases in the offline study · 检查点 bd2ac8d

提供 --concurrent-demo，八轮合成双手同步持杯。可定位等待、撤销与脱落，显示峰值、逐手点数、末步持有数量。check_dashboard.py 在 1440、390 像素下验证三套报告，等待时显示另一手位置、撤销后恢复两个位置点，未发出外部请求。50 份旧格式样本保留未知字段。复跑 check.py 及种子 1223 压力 640 万步通过。仓库 pytest 282 项及 181 个子测试通过，1 条 anyio 弃用警告。Unity 和真机暂缓。恢复先执行三种演示并查看本轮报告，下一项复核时间缺口与末帧一致性。

## 2026-12-27 12:33:49 北京时间 · document concurrent capture, stop boundaries and reproducible offline checks · 检查点 5789aae

交互代码 5789aae 已推送核验。核实三种离线演示、自检、压力和浏览器结果，GitHub 尚未返回远端工作流记录。同步 README、HANDOFF 与 TEST_REPORT。未运行 Unity 或真机。恢复核对远端后按 README 运行 --concurrent-demo，保持单 Agent 和五项重点，下一步查等待过程中丢步后重新采样。

## 2026-12-27 13:09:19 北京时间 · separate resumed holds from cancelled openings across missing steps · 检查点 bf30c50

双手分持两杯，单侧漏 1 或 3 步。修复前误拒 8 份结束档案与 24 份快照，24 轮缺步试次被纳入练习。现按物体记录恢复时的持有证据，核对末帧，清除旧等待，恢复步仍请求松手时重新计时。缺步不更新练习或耗时趋势，保留原始放稳事件。
check.py 通过，18439 个独立断言。新增 84 轮与 84 份配对快照，拒绝 660 份篡改记录。50 份旧格式样本仍可读。种子 1301 压力 640 万步通过。仓库 pytest 282 项与 181 个子测试通过，1 条 anyio 弃用警告。四套报告在 1440、390 像素下通过无头检查。Unity 和真机按用户要求暂缓。恢复先核对远端，重跑 --gap-demo 和 check.py，后续检查反复丢步与换手叠加。

## 2026-12-27 13:11:22 北京时间 · document missing-step recovery and paired offline evidence · 检查点 d71ec7a

交互代码 d71ec7a 已推送并核验。记录缺步事件含义、修复前统计与 7 轮可视化复现。GitHub 暂无该提交工作流结果。未运行 Unity 或真机。恢复核对 HEAD 与干净工作树，按 README 生成四套合成报告，复查连续缺口和交接。

## 2026-12-27 13:24:04 北京时间 · audit outgoing holds across repeated gaps and simultaneous hand swaps · 检查点 5d417b1

新增双杯三次换手对照。修复前 48 份合成档案中有 24 份将 sample_gap 改写为 prior_contact_invalid 后仍被接受。现保留离手前最后观测步，逐物核对缺步与末帧，分开标记同手恢复和换手前失效。双手同时换杯，缺步不借用旧搬运证据。关闭位置记录也能验证。旧档案缺失的步数留空。
check.py 通过 18775 个独立断言。48 轮换手、192 份快照配对通过，拒绝 480 份损坏输入，182 份旧格式归档可读。仓库 pytest 282 项与 181 个子测试通过，1 条 anyio 弃用警告。种子 1317 压力 640 万步通过。五套报告通过 1440 和 390 宽度离线浏览器检查。Unity 和真机用户暂缓。恢复核实远端后复跑 --swap-demo，下一项核查跨手争抢与离手窗口重合。

## 2026-12-27 13:25:03 北京时间 · record repeated exchange evidence and offline replay steps · 检查点 49741ba

代码 49741ba 已推送并核验，补全 README、HANDOFF 和复测报告，记录 6 轮示例与 192 份快照的对账方法。GitHub 暂无该代码提交工作流结果。未运行 Unity 或真机。恢复先比对远端与工作树，按 README 复跑 --swap-demo 和 check.py，后续检查工具争抢与换手叠加。

## 2026-12-27 13:43:15 北京时间 · reconcile jaw reservations and holder changes during competing grabs · 检查点 6f1d0d3

从 6f1d0d3 恢复。原先换柄会撤销旧动作，但离线审计放过了 240 份占用或持柄信息被改写的记录。现在交叉核对夹头、旧目标、接柄者与物体绑定。换手或同手重绑均只向原手计一次脱落。回放合并同一步的工具和物体失效标记，两条原记录仍可查。旧记录的具体占用物体保留未知。
check.py 通过 20535 个断言。新增 80 轮、240 份快照和 800 个拒绝用例，另读回 80 份旧格式。压力种子 1333 跑完 50000 轮共 640 万步。仓库 Python 282 项通过，另 181 个子测试，1 条 anyio 弃用警告。6 种离线页面均通过 1440 与 390 像素检查，含 20 轮新示例。Unity 与真机按用户要求暂缓。
恢复时核对本分支与远端，运行 python Tools/R4Interaction/check.py，使用 study.py --jaw-demo 复查第 7 与第 12 步。下一步更新交接说明，继续核对多目标占用与接触恢复。

## 2026-12-27 13:46:25 北京时间 · distinguish simultaneous tether and neighboring tip claims in replay · 检查点 f5457e6

在 f5457e6 上叠加原目标和邻物同时被占用的场景。首次构造把两件物体都交给同一只手，被现有审计拒绝。修正输入以保留邻物未确认的占用，随后复现页面把 #310 和 #311 均标为原目标。现在按目标编号分开显示，未改动单手持物约束。
重新通过 check.py 的 20887 个断言、96 轮夹具争抢、288 份快照、960 个矛盾用例、种子 1333 的 640 万步压力测试。仓库 Python 282 项通过，另 181 个子测试和 1 条 anyio 弃用警告。六套离线页面在 1440 和 390 像素下复测通过。Unity 与真机暂缓。
恢复方式为重新生成 study.py --jaw-demo，复查第 6、12、18、24 轮中 #310 与 #311 的标注和第 12 步重新夹取。后续检查争抢解除与接触恢复错开一步的情况。

## 2026-12-27 13:46:58 北京时间 · record simultaneous jaw claim cases and replay checks · 检查点 8eec400

已核验远端代码 f5457e6 和 8eec400。README 新增 24 轮离线回放入口，HANDOFF 记录占用与接手的区别，TEST_REPORT 更新验证范围和累计 4408 份损坏或错配变体。离线演示仅含合成页面、JSON、CSV，解压读回与已验证页面逐字节一致。GitHub 未返回两次代码提交的工作流记录。
恢复时核对远端和工作树后重跑 check.py 和六套页面检查。后续关注争抢解除与接触恢复错开一步。Unity 与全部真机项目按用户要求暂缓。

## 2026-12-27 13:52:31 北京时间 · prevent hidden reservations from reactivating an old jaw closure · 检查点 0c24fed

从 0c24fed 恢复。餐夹先丢失 #310，夹头无数据时再次合夹，第二步占用解除且夹头重现，原实现已开始沿用提前按下的请求。现按本次合夹逐物记住曾被占用的目标，拒绝旧请求并提示重新合夹。无关自由目标与合法的单侧接近保持可用。
3200 组错步复测通过，含 1280 组被拒后重按及 1920 组自由接近。check.py 通过 117528 个断言。原压力测试与新增含隐蔽占用的 --stress-claims 各跑种子 1348、50000 轮、640 万步。Python 282 项及 181 个子测试通过，anyio 弃用警告 1 条。未启动 Unity，真机按用户要求暂缓。
恢复时核对本分支远端 SHA，运行 check.py 或 dotnet run --project Tools/R4Interaction/Check.csproj -- --stress-claims 1348 50000。下一步核对快速松夹再按压的输入边界。

## 2026-12-27 13:56:45 北京时间 · export and cross-check staggered jaw recovery timing · 检查点 db72c40

在 db72c40 上增加可复现的 --staggered CSV，记录两种夹具、原手和接柄手、接触与占用时序、拒绝原因、重按及实际重新夹住的步数。3200 条逐行复核，960 条仍在占用时拒绝，320 条在恢复接触时识别出过期按压，1920 条可正常接近。新增随机动作 k，覆盖双方争抢时首次按下且夹头无数据，检查过期请求不得开始计数。
check.py 117528 个断言，种子 1348 两套模式各 640 万步，仓库 Python 282 项与 181 个子测试均通过。anyio 弃用警告 1 条。未执行 Unity、真机。恢复后用 --staggered 新文件名导出，用 check.py 交叉核对。下一步检查没有跨过完整观测步的松手再按压。

## 2026-12-27 13:58:06 北京时间 · record staggered recovery evidence and offline reproduction steps · 检查点 84c4522

已推送并核验 db72c40、84c4522。TEST_REPORT 列出占用更早解除、同时解除及较晚解除的分组结果。两次 CSV 导出逐字节一致，3 条短序列复测通过。GitHub 尚未返回这两个代码提交的工作流记录。未运行 Unity 与真机。
恢复时核对远端与本地状态，按 README 生成新 CSV。按 HANDOFF 复测 --stress-claims。后续关注同一观测间隔内的快速松夹再按，保持对自由邻物的回归。

## 2026-12-27 14:12:55 北京时间 · restart pending jaw contact counts after rapid reopen and close · 检查点 bf99195

从 bf99195 恢复。先复现同一观测间隔内先松夹再按下时的两个错误。无接触时按过合夹的旧占用记录会拦住新按压，已有两步接触时则能借旧计数立即夹住。现在保存有效越过松夹阈值的动作，在下次观察到重新合夹时先清除未完成的接触计数和旧占用，再判定本步绑定。已夹住的目标仍按接触和约束判定，未观察到物理松夹时不生成释放事件。
1152 组快速输入通过，check.py 共 124057 个断言。种子 1406 的原压力、争抢和快速输入各 50000 轮，共 1920 万步通过。3200 组错步 CSV 与上轮一致。Python 282 项和 181 个子测试通过，anyio 弃用警告 1 条。Unity 和全部真机按用户要求暂缓。
恢复时核对分支再运行 check.py 与 --stress-rapid 1406 50000。下一步复查快速松夹再按发生在间断观测前后时的释放证据。

## 2026-12-27 14:13:39 北京时间 · record rapid jaw checks and replay sequences · 检查点 b2cc95a

已核验远端代码 b2cc95a。README 与 HANDOFF 已注明尚未夹住时重新计数、持有时撤销松夹以及异常优先规则。完整独立回归和压力测试见 TEST_REPORT。GitHub 未返回该提交的工作流记录。未运行 Unity 和真机。
恢复时先核实工作树与远端，再用 --replay True 90 .ppq..o 和 check.py 复查。后续关注多次松夹撤销与丢步叠加时的反馈和归档。

## 2026-12-27 15:16:22 北京时间 · retain confirmed jaw losses across gaps and separate handle interruptions · 检查点 733b898

起点 733b898，分支与远端一致。先复现缺两步后未记录夹头脱落，随后在 64 轮合成试次中发现换手会将两次目标失效显示成四次，且审计会接受旧接触字段。现只为原持有侧记录已确认脱落，清空接触量并禁止该步请求。手柄丢步单列，目标失效从物体记录恢复原因，保留夹具原因为 tracking。新增 8 轮离线报告和定位自检。
两次 check.py 通过，128283 个独立 C# 断言，核对新增 128 份快照，拒绝 768 个旧接触变体。种子 1502 的三组压力各 50000 轮，3200 行错步数据与前次一致。仓库 pytest 282 项及 181 个子测试通过。7 套离线页面在 1440、390 像素下通过检查。未运行 Unity 或真机。
恢复先核对分支及远端，复跑 check.py 与 study.py --jaw-gap-demo，下一步补充试次说明并核验推送。

## 2026-12-27 15:18:13 北京时间 · record jaw gap replay and cross-stream validation results · 检查点 88f48f8

核验远端代码 88f48f8 及 GitHub push 工作流 52073914828 成功。更新回放、训练排除规则、交接和结果。八轮示例的 HTML 内嵌数据与 JSON 一致，CSV 试次编号和分项数匹配，压缩文件读回通过。未运行 Unity 和真机。
恢复先核对两树及远端，按 README 复跑 --jaw-gap-demo、check.py 及七套页面。下一步复查两夹头交替失效和只有一侧具备持有史时的反馈。

## 2026-12-27 16:06:39 北京时间 · preserve jaw feedback receipts and verify alternating tip evidence · 检查点 9774598

15:59 起点 9774598，与远端和基线核对一致。先复现区 6 的有效模拟回执被区 7 缺测覆盖。对同一步、同侧、同物、同工具的两夹头同类提示，保留实际回执。分区事件、冷却和命令发送逻辑不变。审计原先接受把左右区互换、背面接触、无双侧接触却声称滑移及缺测仍有测量的变体。现按当步工具脱离事件核对。
新增 64 组持有史与提示对照，192 轮交替夹头试次、576 份快照和 864 个损坏变体。初次跨模式比较发现反馈条数不同，改为独立核验条数，再比较相同输入的物权、轨迹、动作和计分，通过全部对照。check.py 134715 断言通过。种子 1559 三组各 50000 轮共 1920 万步，3200 组错步 CSV 与上轮相同。仓库 pytest 282 项及 181 个子测试通过，anyio 警告 1 条。
未运行 Unity 和真机。恢复核对分支后复跑 check.py，检查 GitHub 离线工作流及更新交接与验收说明。

## 2026-12-27 16:09:18 北京时间 · export audited alternating tip trials after offline checks pass · 检查点 e577d9b

新增 check.py --tip-report 选项。只有全部自检通过才写新 CSV。解除占用和恢复接触的预设步与归档结果分列。192 轮中四种反馈模式各 48 轮，无请求与无回执处留空。两次导出逐字节一致，旧路径重用被拒且文件未改动。核对实际分区、输出、接触顺序和失效、恢复、释放时间。check.py 通过，pytest 282 项、181 个子测试通过。代码 e577d9b 的 GitHub 离线工作流 52079122053 成功。
未运行 Unity 与真机。恢复核对工作区与远端，使用新路径复跑 --tip-report。下一步更新 README、验收与交接。

## 2026-12-27 16:10:24 北京时间 · document alternating tip receipts and offline audit evidence · 检查点 1977f7b

已核实 e577d9b 和 1977f7b 的 GitHub 离线检查均成功。README 说明导出、预设与观察值的区别，验收报告和交接已更新。实际测试范围限独立规则、合成输入和模拟反馈。未运行 Unity 和真机。
恢复先核对两分支远端、工作树和进度，再运行 check.py --tip-report 指向新文件。后续复查同一夹头在两个相邻目标间切换时的提示和滑移归属。

## 2026-12-27 17:07:28 北京时间 · isolate jaw slip by target and continuous grip across contact changes · 检查点 3e9b425

16:58 核对远端和两基线，起点 3e9b425。两夹头从 310 同时切换到 311 时，8 份合成脱离档案都错误保留旧参照的 71 mm，旧审计全部接受。新增独立滑移计算，在持有时保留原锁定位，换目标、换关节、丢步或丢接触后重新取参照。首个接触步只开始确认，不能提供滑移数值。事件与反馈按物体编号读取，旧版脱离档案不推断滑移。
144 组切换与错步争抢、4096 组独立平移、84 组脱离故障通过，拒绝 912 份脱离变体。156219 项 C# 断言、282 项 Python 及 181 个子测试通过。种子 1658 的三组 50000 轮压力共 1920 万步通过。3200 组错步和 192 组交替夹头 CSV 与前轮相同。另对账故障注入的 8 组换物与 8 组同物滑移。未运行 Unity 或真机，桌面调用接入未经过 Editor 编译或物理验证。
恢复先核实工作树与远端，复跑 check.py 和各压力入口。下一步核实 GitHub 检查及记录验收边界。

## 2026-12-27 17:08:35 北京时间 · document slip attribution, recovery checks and offline evidence · 检查点 9048ce2

远端代码 9048ce2 的 GitHub 离线检查 52085781531 成功。README、交接及测试报告已补充同物参照、旧版取值范围、错步对照和 16 组故障注入。未运行 Unity 与真机，调用接入仍待后续桌面仿真验证。
恢复先核对本地和远端、工作树与基线，复跑 check.py 和压力测试。下一步检查松夹后重新夹住同一目标时的滑移预警、复位与冷却。

## 2026-12-27 18:11:12 北京时间 · Separate jaw approach from held slip on same-target regrips · 检查点 4556a4c

本地与远端均从 4556a4c 恢复，已核对基线、工作树及此前失败记录。旧实现跑 576 组时，左右夹头累计误报 1728 次，192 组后续回执不符。现保留夹紧前的接近位移用于约束判定，刚夹住的反馈滑移留空。只有同手连续持有才报告持有期间的位移。两种工具、左右手、三种频率、四种提示模式和三个争抢解除时机的重新夹取复测通过。
离线自检 189340 个 C# 断言通过。种子 1800 的三组压力测试各 50000 组，共 1920 万步。3200 组错步和 192 组交替接触输出均与上次逐字节一致。仓库 Python 282 项及 181 个子测试通过。Unity 和真机按用户要求暂缓。
恢复时核对远端，再运行 dotnet run --project Tools/R4Interaction/Check.csproj -- --regrip MyRegrip.csv。下一步核对离线分析是否接受夹住当步的异常滑移记录。

## 2026-12-27 18:15:18 北京时间 · Audit jaw onset and trend against the current clamp episode · 检查点 9902b10

代码 9902b10 的 GitHub 离线检查 52093001619 成功。针对该版合成档案注入错误，原审计可接受 480 份越限、提前、错物等反馈和 24 份过早趋势预警。新版 jaw_slip_v=2 将持有反馈与本次夹持的目标、手侧和起始步核对。分析保留输入版本。旧版档案仍可读取。
首轮缺少反馈版本的测试先触发了原有停止元数据检查。改为同时移除两项反馈版本后复测，48 份不完整档头全部被新规则拒绝。另有 480 份错误提示、24 份过早预警均拒绝，96 份正常起始和 96 份 v1 兼容对照获接受。C# 189340 断言、Python 282 项及 181 个子测试通过。576 组同物复夹和 192 组交替接触 CSV 与上一步逐字节一致。未启动 Unity 或连接设备。
恢复先核对分支和工作树，运行 python Tools/R4Interaction/check.py。下一步同步分析版本说明与复测清单。

## 2026-12-27 18:16:25 北京时间 · Document regrip evidence, slip versions and independent checks · 检查点 ba7aefd

已核验远端代码 ba7aefd，GitHub 离线工作流 52093473161 成功。更新运行说明、版本兼容、交接与测试报告。最终代码再跑种子 1800 三组各 50000 轮，全部通过。错步、交替接触和复夹结果已逐字节比对。四条件 144 组对照未见夹取步号、争抢、预警步号或脱落数差异。Unity 及真机仍按用户要求暂缓。
恢复先核实远端与工作树，再按 README 生成 MyRegrip.csv 并运行 check.py。下一步离线检查 180 ms 冷却边界和更换关节后同侧重新接触的提示。

## 2026-12-27 18:44:30 北京时间 · Align the 180 ms feedback boundary across float steps and offline audit · 检查点 91e3a12

从 91e3a12 恢复，基线、工作树与远端一致。50、100 Hz 单精度步长在 9、18 步时略小于 180 ms。旧规则在 1536 组中错判了 96 组，其他步未出现额外请求。新规则仅认可边界的准确单精度表示或达到阈值的双精度间隔。审计输出 feedback_v，v1 保持原乘法判定，v2 同步新边界。
1536 组复测通过。48 份合成档案通过，拒绝 51 份错误冷却，3 份 v1 对照保留原判定。独立 C# 190877 个断言、仓库 Python 282 项与 181 个子测试通过。种子 1838 三组压力各 50000 轮，合计 1920 万步。错步、交替接触和复夹 CSV 与此前逐字节相同。Unity 及真机均暂缓。
恢复时核对分支和远端，再执行 dotnet run --project Tools/R4Interaction/Check.csproj -- --cooldown MyCooldown.csv。继续核对持有后换手重绑、滑移和稳定提示分别冷却的情况。

## 2026-12-27 18:45:53 北京时间 · Exercise repeated held cues through grip changes on both tools · 检查点 45bae8e

45bae8e 的 GitHub 离线检查 52096776779 成功。补充 144 组持有后重绑，向反馈观察器输入两段已确认的持有和中间一次失效。覆盖餐夹与镊子、双方顺序、冷却前后一步及边界、同手换关节、换到对手和换回。首次接触、滑移和稳定各自计时。原持有人失效一次，持续持有不重复输出。
独立 C# 194837 个断言通过。check.py 全部通过，1536 组普通换绑 CSV 及 192 组交替接触 CSV 与前次一致。用户暂缓 Unity 与真机。恢复时运行 --cooldown 和 check.py，下一步记录对照结果与限制。

## 2026-12-27 18:47:02 北京时间 · Record cooldown boundaries, archived behavior and rebind results · 检查点 47a6125

已核验 47a6125 的远端提交及 GitHub 离线检查 52096934429 成功。补充 CSV 说明、v1 与 v2 复核方法及持有重绑结果。最后一次仓库 pytest 282 项、181 个子测试通过，有一次 anyio 弃用警告。1536 行对照按手侧与条件独立复算了请求总数。未运行 Unity 或真机，按用户要求暂缓。
恢复先核对远端与工作树，按 README 运行 check.py 和 --cooldown。下一步检查丢步跨越冷却边界、同侧多物接近及停止优先级。

## 2026-12-27 19:06:41 北京时间 · Preserve hand losses across gaps and select concurrent feedback deterministically · 检查点 9f132e7

从 9f132e7 恢复。远端、工作树、基线与进度一致。旧观察器 96 组徒手丢步均漏记已确认脱落。1152 组接触与重绑中有 264 组手侧摘要与新的确定性选择不一致，提示请求数均正确。修复后首次恢复的脱落不补写强度或位移，摘要按当步回执、事件和物体编号选择，不改变实际反馈或冷却。
旧审计接受 384 份错误手侧、伪造持有、位置或滑移的合成记录。增设物体与反馈记录交叉检查后全部拒绝。独立 C# 195702 个断言通过，仓库 Python 282 项、181 个子测试通过，anyio 弃用警告 1 条。种子 1858 普通、隐含占用、快速输入三组各 50000 轮，共 1920 万步通过。四份既有 CSV 逐字节相同。Unity 与真机按用户要求暂缓。
恢复核对远端和工作树，再运行 python Tools/R4Interaction/check.py 与 dotnet run --project Tools/R4Interaction/Check.csproj -- --multi-contact MyMulti.csv。下一步复核不同读取顺序的对照及交接文档。

## 2026-12-27 19:09:06 北京时间 · Document hand loss evidence and multi-contact receipt checks · 检查点 61ee1fe

已核验远端代码 61ee1fe，GitHub 离线工作流 52099225671 成功。1152 行合成多物对照按正反读取顺序组成 576 对，摘要、回执和请求数一致。576 组另一侧失追均未新增提示。恢复步骤和选择规则已写入 README、HANDOFF 和验证记录。Unity 与真机按用户要求暂缓。
恢复先核实分支、远端和工作树，再运行 check.py 和 --multi-contact。下一步复查同物不同区域先后恢复，以及脱落、滑移和失效同一步发生时的摘要。

## 2026-12-27 19:27:38 北京时间 · Suppress repeated cues when contact returns on a second region · 检查点 bfa5416

从 bfa5416 继续。两树和远端一致。旧规则在 3072 组同物接触恢复中有 576 组重复提示，共 1440 次多余请求。按前一步不同区域的接触、稳定和滑移状态分别去重，保留区域观察并在 feedback_v=3 记录 continued_from。所有区域中断后重新确认仍独立计时。首次执行新审计时辅助函数作用域错误，已移至模块级并完整复跑。
独立 C# 202136 个断言通过，包括 3072 组错开恢复、96 组同一步区域变化与 3840 组并发事件。1536 对正反顺序结果一致，真正中断的对照与修复前相同。96 份错开恢复档案中核对 90 条持续提示，拒绝 540 份损坏变体，60 份 v2 对照通过。另 96 份同时切换档案通过。种子 1918 三类压力共 1920 万步，五份既有 CSV 逐字节一致。仓库 Python 282 项通过，另 181 个子测试通过、anyio 弃用警告 1 条。Unity 与真机按用户要求暂缓，未验证实际采样或面板显示。
恢复核实分支、远端及工作树后运行 python Tools/R4Interaction/check.py 和 --regions。下一步核实远端工作流，补充版本兼容性和复现步骤。

## 2026-12-27 19:28:42 北京时间 · Document region continuity and concurrent feedback regressions · 检查点 3f9112a

远端代码 3f9112a 与本地一致。GitHub 离线检查 52101606672 通过。已更新区域对照入口、反馈 v3、旧档案读取及验证范围。未启动 Unity，真机继续按用户要求暂缓。
恢复核对远端、分支和工作树，按 README 的 --regions 生成合成 CSV，再执行 check.py。下一步复查三个及以上区域轮换支撑与临界滑移叠加，以及缺测跨冷却边界时的提示。

## 2026-12-27 20:08:17 北京时间 · Keep slip hysteresis for one missing reading during continuous support · 检查点 2653626

从 2653626 恢复。已核对远端、两树状态和失败记录。拇指、中指和掌面轮换时，单步位移缺测会被当作滑移已退出，原 2304 组多发 960 次请求。仅在同区域持续持有且接触有效时保留一步滞回。未测步只显示持有，负值和非有限值按缺测处理。连续两步缺测、真实退出、松手和接触断开均重置。跨区延续使用短缺测记忆时用 prior_slip_missing 标记。
独立 C# 203481 个断言通过。384 组六种读取顺序一致，三种重新触发对照共 720 次请求全部保留。960 组滑移阈值和复位对照通过。首次审计从汇总取步长导致 KeyError，改读试次首行后完整通过，48 份档案核对 40 条跨区短缺测并拒绝 160 份损坏记录。Python 282 项通过，另 181 个子测试、1 条 anyio 弃用警告。额外压力种子 1957 共 1920 万步通过，六份既有 CSV 逐字节一致。Unity 及真机按用户要求暂缓。
恢复核实分支和远端，复跑 check.py 和 --slip-continuity。下一步检查 GitHub 离线工作流，补充对照、失效条件和恢复步骤。

## 2026-12-27 20:09:24 北京时间 · Record slip memory evidence and rotating support checks · 检查点 7ef3285

远端代码 7ef3285 已核验。GitHub 离线工作流 52106201133 通过，交接和报告已补充单步位移容错范围、对照条件及复跑方法。HTTPS 认证曾短暂中断，恢复后仅正常推送各自分支。Unity 及真机继续暂缓。
恢复先核对本分支、远端和工作树，再按 README 运行 --slip-continuity 与 check.py。下一步检查多处同时支撑时，实测滑移和短时缺测在不同区域交替出现的证据选择。

## 2026-12-27 21:10:32 北京时间 · Prefer sampled slip regions over one-step memory during contact recovery · 检查点 50c87f0

从 50c87f0 恢复，核对远端、两树、基线及历史失败记录。864 组离线合成区域试次中，旧逻辑有 144 组优先选到仅保留记忆的低编号区域。现优先使用上一步有读数的滑移区域，其次采用一步记忆，同类仍取最小编号。v4 记录两类候选集合并校验来源和顺序。改后归因偏差 0，864 组 v3 对照通过，6480 条损坏记录被拒绝。新旧 7776 条观察、2736 条请求和 2736 条模拟回执排除试次号与来源标记后完全一致。
独立检查通过 205209 个 C# 断言。Python 282 项通过，另 181 个子测试通过，1 条 anyio 警告。种子 2059 三组各 5 万条压力序列，共 1920 万步，无失败。上轮七份 CSV 复跑逐字节一致。宿主可共用物体位移，逐区缺测使用合成输入。Unity 和真机按要求暂缓。
恢复时核对分支与远端，用 python Tools/R4Interaction/check.py --support-report MySupport.csv 复跑。下一步同步格式说明、离线交接和 CI 结果。

## 2026-12-27 21:11:54 北京时间 · Record slip support evidence, archive compatibility and CI verification · 检查点 88ff670

代码 88ff670 已推送并核验，GitHub 离线检查 52113508817 成功。补充 v4 两类区域集合、优先顺序、旧版对照和离线复现步骤。仅独立逻辑及模拟回执，逐步真实位移无法从事件档案还原，Unity 和真机均继续暂缓。
恢复核对本分支与远端，按 README 使用两个未占用的 CSV 路径复测。下一步检查原区域更换工具与新区域恢复同一步出现时的依据及摘要，继续保留冷却、换手和并发复测。

## 2026-12-27 22:08:31 北京时间 · Preserve prior tool evidence across simultaneous region recovery and rebind · 检查点 b3d99f6

从 b3d99f6 恢复。核对远端、两树、基线、附件交互规格及历史失败。旧版区域切换时提前覆盖工具编号，1440 对正反顺序中有 176 对结果不符，共多发 208 次模拟请求。现随上一步活动状态保留工具编号，本步重绑仍立即重置本区，缺步不延续。日志按整步核销已更换的旧工具依据，不允许同一手、物体和区域在同一步报告两种工具。
2880 组合成输入的请求与摘要偏差均归零。首次总测发现新用例只接进了单项命令，已接入默认自检并核对 360 份新档案。190 份同一步重绑对照通过，旧版放行的 380 份冲突记录现均拒绝。自检 205210 个独立 C# 断言通过。Python 282 项、181 个子测试通过，1 条 anyio 警告。种子 2200 三组各 50000 条共 1920 万步通过，上轮八份 CSV 逐字节一致。
本轮按区域注入工具编号仅验证观察器输入，宿主通常整轮固定工具。Unity 与真机暂缓。恢复时核对分支和远端，运行 python Tools/R4Interaction/check.py，查看 tool transitions 与 tool rebind archives。下一步核对 GitHub 离线检查并同步复验步骤。

## 2026-12-27 22:10:11 北京时间 · Document tool rebind recovery, archive controls and offline CI · 检查点 031226f

代码 031226f 已推送并核验，GitHub 离线检查 52120416589 成功。README 补充 2880 组 CSV 阅读方法和缺测与漏步对照，交接记录整步更换区域工具的审核规则，测试报告保留修复前后差异。Unity、真机均按要求暂缓。
恢复时核对分支和远端，按 README 使用 --region-tools 和 check.py。下一步复查同一区域连续切回原工具、同时失去持有与结束试次时的提示和档案一致性。

## 2026-12-27 23:16:48 北京时间 · Cross-check final drop feedback with ownership and test rapid tool returns · 检查点 a5229c9

从 a5229c9 恢复。核对两树、远端、基线、附件交互规格及历史失败。新增双杯试次结束检查，原审核器接受了 1600 份停止数据、来源或状态错误的记录。追加 144 份夹头归属和先后顺序检查后仍漏判 72 份反馈早于物体事件的记录。审核现核对同一步原手侧、物体、工具、接触类型和全局序号，限制停止事件携带接触字段。
192 组工具反复切回对照、168 组双杯末步和对应快照通过，1744 份损坏变体均拒绝。默认自检通过 208234 个 C# 断言。Python 282 项和 181 个子测试通过，anyio 弃用警告 1 条。种子 2306 三组各 5 万条共 1920 万步通过。上轮九份 CSV 逐字节一致。新增 --exit-report 支持合成终止对照。Unity 与真机按要求暂缓，范围仅为规则、试次记录与模拟反馈。
恢复时核对当前分支和远端，运行 python Tools/R4Interaction/check.py --exit-report MyExits.csv。下一步同步格式说明、CI 结果和后续核对重点。

## 2026-12-27 23:18:36 北京时间 · Record final-step ownership checks, replay commands and CI results · 检查点 627db8a

远端代码 627db8a 已核验。GitHub 离线检查 52128797787 成功。更新双杯末步数据说明、脱落来源和终止字段条件、失败变体与九份兼容 CSV 记录。Unity 和真机继续暂缓，不计入失败或通过。
恢复时核实远端和本地开发分支，再按 README 复跑 --exit-report 与完整离线自检。下一步检查同一物体脱落后立即换手、双手末步同时失去持有及多次快照导出的归属。

## 2026-12-27 23:50:04 北京时间 · Resolve stale hold flags on drop and verify dual losses and immediate catches · 检查点 019622a

从 019622a 恢复。已核对双方分支、基线、工作树、上轮失败及附件范围。构造双杯同一步失去持有、立即接手、下一步接手、正常交换、单杯接手、混合松手和双手失追。24 组旧持有标记与脱落同现时都显示旧负载并在分开时重复报松手。旧审核器误收 96 份未声明接手和 216 份仍持有的脱落记录，已能拒绝 216 份错手记录。
确认脱落时清除旧持有与滑移，保留真实接触间距。审核器按物体和步号核验后续接手，并核查脱落手已解除持有。两次完整离线检查通过，213083 个 C# 断言，168 组双杯、504 份配对快照、528 个矛盾变体、24 组状态冲突均符合预期。Python 282 项、181 个子测试通过，anyio 警告 1 条。种子 2340 三类共 1920 万步通过。上轮十份 CSV 逐字节一致。只用独立规则和模拟反馈。Unity 与真机按用户要求暂缓。
恢复时核对本地和远端后运行 python Tools/R4Interaction/check.py --loss-report MyLosses.csv。下一步补充审计证据、验收步骤和 GitHub 离线检查结果。

## 2026-12-27 23:51:58 北京时间 · Record dual-loss replay steps, snapshot evidence and offline CI results · 检查点 a4296de

远端代码 a4296de 已核验。GitHub 离线检查 52132945199 成功。补充 7 种双杯情形、接手步号与归属、轨迹缺测、反馈终止和 528 份损坏对照的前后结果。两次生成的合成 CSV 一致。未启动 Unity，未做真机测试，两项按用户要求暂缓。
恢复时先核对分支、工作树与远端，运行 README 中带 --loss-report 和 --exit-report 的自检。下一步可检查同杯短时内连续脱落、接手后撤销松手及原手在冷却期内接回时的反馈顺序。

## 2026-12-28 00:01:17 北京时间 · Audit recatch counts and synchronous cue order across cancelled openings · 检查点 aad80ce

从 aad80ce 恢复，核对远端、两树、基线和失败记录。第一版合成记录多注册了未推进的第二只杯，末帧检查正确拒绝。改为只注册试验杯。每轮 5 次脱落、4 次重新接回和 2 次撤销。原规则在 192 组下的归属与冷却符合预期，但审核器放过 384 份中间累计脱落次数错误、96 份请求与回执穿插其他观察的记录。现按对象核对所有权转换时的累计次数，校验 v4 同步反馈写入顺序。
独立 C# 237323 个断言通过，672 份矛盾变体按预期原因拒绝。Python 282 项、181 个子测试通过，anyio 弃用警告 1 条。压力种子 2354 三组共 1920 万步通过。上轮 11 份对照 CSV 逐字节一致。仅独立逻辑和模拟反馈。Unity 与真机按用户要求暂缓。
恢复先核对分支和远端，运行 python Tools/R4Interaction/check.py --recatch-report MyRecatch.csv。下一步同步表格字段、旧版失败和离线 CI 记录。

## 2026-12-28 00:02:50 北京时间 · Document repeated catch matrix, cooldown receipts and offline CI · 检查点 254e3ac

已核实远端代码 254e3ac 和 GitHub 离线检查 52134312473 成功。工作树再次运行完整自检，192 行结果与提交前逐字节一致。补充每次脱落时原手、间隔、回执和累计次数的核查步骤。当前仅有独立逻辑证据，Unity 和真机继续按用户要求暂缓。
恢复时先核对远端和工作树，按 README 复跑 --recatch-report。下一步可检查只接住一步即再脱落、撤销松手时同时丢步及多个区域在冷却期末同一步恢复。

## 2026-12-28 00:10:32 北京时间 · Prevent a one-step catch from confirming contact on loss · 检查点 5af9baf

从 5af9baf 恢复。已核实远端、两树、基线及上轮进度。新增 576 组单步接手、丢步撤销与双区同时恢复测试。原逻辑在脱落步将未确认区域计为首次接触，多记 432 条首次接触和 432 条后续释放，其中 96 次额外提示请求，均为离线模拟或不支持条件。现将脱落步排除在两步确认计数之外，保留已确认区域的掉落及物体本身的脱落。另查 12 组徒手、餐夹、镊子立即重触。
独立 C# 259380 个断言通过，首次接触误报、重复释放和脱落归属错误均为 0。288 组撤销步丢失保留中断，不进入训练。Python 282 项与 181 个子测试通过，anyio 警告 1 条。种子 2404 三组共 1920 万步通过。上轮 12 份对照 CSV 逐字节一致。Unity 与真机按用户要求暂缓。
恢复时先核对远端及工作树，运行 python Tools/R4Interaction/check.py --brief-report MyBrief.csv。下一步汇总字段、训练资格、复跑与 CI 证据。

## 2026-12-28 00:11:46 北京时间 · Record brief hold evidence and missed cancellation checks · 检查点 807fb46

已核实远端代码 807fb46，GitHub 离线检查 52135478400 成功。复跑导出 576 行 CSV 与提交前逐字节相同，另逐行核对起手、脱落、观察数量、请求数和训练资格。更新 README、测试报告、交接和恢复步骤。Unity 与真机仍由用户暂缓。
恢复时核对分支与远端，按 README 复跑 --brief-report。下一步可查连续短接手与稳定持有交替、冷却末点缺测以及停止与撤销同一步。

## 2026-12-28 01:13:43 北京时间 · Reject contradictory patch cues across repeated one-step catches · 检查点 9e20d26

从 9e20d26 恢复，已核对远端、基线、工作树、进度和失败记录。合成杯子连续三次由另一只手短暂接住再返回，叠加 3 次松手撤销、终止仍持物、冷却边界缺测和末步稳定与滑移。384 组独立 C# 行为符合预期，未改模拟提示策略。发现审计会接受同区域同时脱落与释放 288 份、双提示位移不一致 288 份、稳定与滑移次序颠倒 96 份。
在带停止记录的 v4 反馈中按同一步、手、物体、区域核对单次采样。672 份损坏记录已全部拒绝，保留先首次接触或稳定、再滑移的合法组合。新命令 --alternating-report 仅在完整自检通过后写出汇总。独立 C# 301236 个断言通过，Python 282 项和 181 个子测试通过，anyio 弃用警告 1 条。种子 2505 三类压力测试各 50000 例，共 1920 万步。13 份既有 CSV 与上轮逐字节一致。无 Unity 或真机测试，按用户要求暂缓。
恢复先核对分支、工作树和远端，运行 python Tools/R4Interaction/check.py --alternating-report MyAlternating.csv。下一步复跑提交后的离线检查，核对 CI 和汇总字段。

## 2026-12-28 01:15:08 北京时间 · Record cooldown gaps and alternating catch audit results · 检查点 31c0482

代码 31c0482 已核验远端，GitHub 离线检查 52143315684 成功。提交后再次完整自检通过，新增 384 行合成汇总与提交前逐字节一致。Fake 条件下正好间隔 180 ms 的 32 组中有 24 组在第二次脱落发出模拟请求，其余 8 组双区缺测，在第三次脱落恢复请求。未进行 Unity 或真机测试，按用户要求暂缓。
恢复先核对两树、基线和远端，按 README 的 --alternating-report 和 --brief-report 复跑。下一步可复查工具与短暂接手交错、连续两段冷却内缺测后的首次滑移。

## 2026-12-28 01:38:48 北京时间 · Audit overlapping jaw release and brief hand claims after missing contacts · 检查点 0dec230

从 0dec230 开始，核对远端、基线、工作树和历史失败记录。新增 1152 组餐夹与镊子试次，覆盖松夹同一步或下一步出现占用、左右手、反向遍历、50 和 100 Hz、四种反馈，以及连续 2 至 49 步缺测。缺测期间目标平移 60 mm，复夹后只采信新的 2 mm 位移。夹持、释放与冷却本身符合预期，未调整物理参数。
修复前审计接受 864 份夹具持有时伪造的同目标徒手持有提示、432 份夹具丢失篡改为释放提示、288 份松夹下一步伪造的徒手抓取微型橡皮。修复后全部拒绝。纯 C# 490164 个断言、Python 282 项和 181 个子测试通过，anyio 弃用警告 1 条。种子 2637 三类压力测试各 50000 组，共 1920 万步。14 份旧 CSV 与上轮逐字节一致。Unity 和真机继续按用户要求暂缓。
恢复先核对当前分支、工作树和远端，再执行 python Tools/R4Interaction/check.py --jaw-catch-report MyJawCatch.csv。下一步复跑提交版本并确认 CI，记录正常接手与占用冲突的区别。

## 2026-12-28 01:40:24 北京时间 · Record jaw recovery evidence and offline workflow results · 检查点 c6fec2c

已核对远端代码 c6fec2c 和 GitHub 离线工作流 52146415229，状态成功。提交后完整离线复跑通过，新增 1152 行合成 CSV 一致。缺测时长不足 180 ms、180 至不足 360 ms、至少 360 ms 各 384 组。Fake、Unsupported 各 32 组保持冷却，各 256 组恰好一次请求。Unity 与真机按用户要求继续暂缓。
恢复核实两树 HEAD、工作树及远端，按 README 运行 --jaw-catch-report 并核对 interval_ms 与 missing_tip_steps。下一步可复查长缺测期间换柄或换目标、两侧夹头错开恢复，以及停止反馈后仍持物的归档。

## 2026-12-28 02:11:57 北京时间 · Check each jaw tip against contact history after a blind rebind · 检查点 481c9a3

从 481c9a3 开始，核对本地两树、远端、基线与上轮失败记录。夹具松开同一步发生短暂占用，缺测 360 ms 后原手重绑或换手，原目标或新目标的两侧夹头错开 1 至 2 步恢复。新增 640 组独立试次，其中 128 组复夹后主动关闭反馈，后续物体运动与松夹仍正常归档。
修复前审计接受 640 份单侧接触被写为双侧、512 份首次提示归错夹头、512 份首次提示归错目标。修复后全部拒绝。只核对明确记录的当前批及首次接触所需的前一批，不跨缺测推断。纯 C# 697780 个断言通过，Python 282 项及 181 个子测试通过，anyio 弃用警告 1 条。三类压力测试种子 2802 各 50000 组，共 1920 万步。15 份旧 CSV 与上轮逐字节相同。Unity 和真机按用户要求暂缓。
恢复核对两树与远端后运行 python Tools/R4Interaction/check.py --jaw-return-report MyJawReturn.csv。下一步复测已提交版本，记录持续集成和 360 ms 缺测后的提示顺序。

## 2026-12-28 02:13:35 北京时间 · Record staggered tip recovery evidence and feedback cutoff checks · 检查点 83fa742

已核对远端代码 83fa742 和 GitHub 离线工作流 52150459444，状态成功。提交后的完整复测通过，新增 640 行合成 CSV 与提交前一致，其中 160 组同时换手和换物。128 组复夹时停止反馈，之后无请求，夹具仍能正常解除。仅检查独立逻辑，Unity 和真机按用户要求暂缓。
恢复时先核对两工作树、基线及远端，按 README 运行 --jaw-return-report 和 --jaw-catch-report。下一步可检查恢复中途再次换目标、接触面歧义与第二次中断重叠。

## 2026-12-28 03:10:48 北京时间 · 复夹中途再次中断 · 检查点 f21b3b1

云端执行环境启动失败，无法读取两棵本地工作树。经 GitHub 核实两个远端分支仍为 f21b3b1 和 ecb968d，分别包含指定基线。只在交互开发分支以已核实的父提交为前提更新，不覆盖本地内容。脑电工作树待恢复，未在交互分支改动脑电代码。
静态核查发现关闭提示时，夹头变化与复夹前的连续三步没有交叉检查。补充已记录批次的一致性校验，保留稀疏记录缺省语义。新增合成用例覆盖短暂争抢后缺测、重绑、再次换物或失联、旧闭合重放及重新打开。准备通过现有离线工作流复测，当前未计通过。Unity 和真机均按用户要求暂缓。
恢复先核对本地状态与远端，工作树干净且为远端祖先时才快进，运行 python Tools/R4Interaction/check.py --jaw-return-report MyJawReturn.csv。下一步检查工作流结果及失败日志。

## 2026-12-28 03:13:04 北京时间 · 复夹证据复测 · 检查点 29a2325

已核对远端代码 29a2325632485306655940dafa7ffc6eab2d2144 和[GitHub 离线检查 52157722617](https://github.com/ZZX0109/UnityGame-for-BCI/actions/runs/52157722617)。独立自检通过，700852 个 C# 断言通过。256 组再次中断均未沿用旧闭合，重新打开后均可复夹。640 组恢复试次的 3328 份异常记录全部被拒绝，其中新增 1664 份来自关闭反馈的试次。种子 1123 额外压力测试 50000 组共 640 万步通过。执行环境仍不可用，未重跑本地全仓 pytest 和导出文件比对。Unity 与真机按用户要求暂缓。
恢复时核对 /workspace/NL-OTH 的分支、未提交改动及远端。若仍为 f21b3b1，先确认工作树干净且本地为远端祖先，仅快进后再开发。运行 python Tools/R4Interaction/check.py --jaw-return-report MyJawReturn.csv。下一步核查夹头编号不变时，打开或拒绝事件是否与复夹计时冲突。

## 2026-12-28 04:04:17 北京时间 · 接触目标不变时撤销合夹 · 检查点 d745ad7

云端执行器连接返回 502，重试仍无法读取两棵本地工作树。已沿 GitHub 核实两条分支仍为 d745ad7 和 ecb968d，包含各自基线。借助远端父提交校验防止覆盖并发提交。未跨分支修改，也未更新本地工作树。
静态核查发现仅检查夹头变化无法识别两侧仍接触同一物体时的主动松开和夹距异常。按夹具记录判断本次连续合夹是否被中断，区分夹持中矛盾的取消与正常松夹后的张开。增加缺测 360 ms 后的二次操作和模拟提示检查。现有离线工作流待运行，未计通过。Unity 和真机按用户要求暂缓。
恢复先核实工作树和远端，干净且为远端祖先时仅快进。执行 python Tools/R4Interaction/check.py，检查 jaw restarts 行。下一步核实工作流和错误记录。

## 2026-12-28 04:06:28 北京时间 · 持续接触下的取消时序复测 · 检查点 a56fbe3

已核实远端代码 a56fbe365601c9e50d4b8cec35475a9a53112f74，[GitHub 离线检查 52164103031](https://github.com/ZZX0109/UnityGame-for-BCI/actions/runs/52164103031) 成功。独立 C# 951988 个断言通过，1024 组新试次连续接触期间未重复请求首次提示。关闭反馈时插入 2560 条矛盾的松开或拒绝记录，全部按预期原因拒绝。正常松夹后的同一步张开合法。额外普通压力测试 50000 组共 640 万步通过。
本地执行器仍不可用。未重跑全仓 pytest、CSV 文件比对和本地兼容编译。Unity 与真机按用户要求暂缓。恢复时先检查 /workspace/NL-OTH 的分支、未提交内容和远端，若仍停在 f21b3b1 或 d745ad7，确认工作树干净且可快进后再同步。执行 python Tools/R4Interaction/check.py，核对 jaw restarts 与 jaw returns。下一步可检查中断后立刻停止或切换快照时，尚未完成的合夹是否被误记为持有。

## 2026-12-28 05:00:19 北京时间 · 合夹中断与快照截止时的手侧 · 检查点 8759569

执行器启动时返回 502，重试仍无法读取两棵本地工作树。已通过 GitHub 核实交互 8759569 和脑电 ecb968d 均包含指定基线，查阅进度与失败记录。仅基于已核实的交互远端父提交推进，未覆盖本地工作。
静态检查发现取消时序审计没有核对取消行的目标、夹持状态及持柄侧。快照和终止归档也未将仍被持有的夹柄与工具事件中的握柄侧交叉核对。补上两处校验，在取消当步、重新闭合第二步和夹住当步停止，分别比较关闭模拟反馈前后的快照及终止记录。现有 GitHub 离线工作流待复测，未计通过。未启动 Unity，真机按用户要求暂缓。
恢复时核实工作树、分支和远端，干净且为远端祖先时仅快进。执行 python Tools/R4Interaction/check.py，查看 jaw interruptions 行。下一步检查本次离线工作流与异常记录。

## 2026-12-28 05:02:02 北京时间 · 中断快照及归属冲突复测 · 检查点 3ee50b3

远端代码 3ee50b372a2aed7cc214b8aab785ef95df9604b5，[GitHub 离线检查 52170771242](https://github.com/ZZX0109/UnityGame-for-BCI/actions/runs/52170771242) 成功。纯 C# 1035124 个断言通过，384 组模拟中断共 768 份快照与各自归档一致。尚未夹住时只持柄，已夹住时保留清理前的夹持证据。拒绝 5760 份取消记录矛盾及 384 份夹柄归属冲突。额外压力输入 50000 组共 640 万步通过。未运行本地全仓 pytest、CSV 比对及兼容编译。Unity 和真机按用户要求暂缓。
下轮先核对 /workspace/NL-OTH 工作树、分支与远端。若本地仍在早期提交，只在干净且本地为远端祖先时快进。执行 python Tools/R4Interaction/check.py 并查看 jaw interruptions 两行。后续可验证在取消至真正夹住之间连续保存、写盘失败再重试时，原始快照是否保留各自当步的持有和反馈状态。

## 2026-12-28 06:12:04 北京时间 · 复夹过程连续快照写盘重试 · 检查点 092e858

执行器恢复。两树干净，核实远端和指定基线。交互树从 f21b3b1 仅快进到 092e858，恢复上三轮已发布内容。复用现有写盘故障夹具，增加 128 组连续保存。在取消和重新闭合期间检查物体持有人，夹住当步检查工具关系、模拟反馈停止前后边界，以及重复点击产生的相同快照能否独立恢复。未发现需要修改队列的错误。
独立自检通过，纯 C# 1036665 个断言。640 份延迟快照和 128 份终止归档均与即时导出逐字节一致。两份原始合成 CSV 与 83fa742 和 c6fec2c 的版本一致。仓库 pytest 282 项及 181 个子测试通过，anyio 弃用警告 1 条。种子 2806 三类压力输入各 50000 组，共 1920 万步通过。Unity 和真机按用户要求暂缓。
恢复先检查工作树和远端，运行 python Tools/R4Interaction/check.py 并查找 queued jaw snapshots。下一步核实提交后离线工作流与复测证据。

## 2026-12-28 06:14:06 北京时间 · 复夹快照重试的提交后复核 · 检查点 1d41812

已核验远端代码 1d41812，GitHub 工作流 52179337212 成功。提交后完整离线复跑通过。640 份重试快照和 128 份归档与即时结果一致。夹具短暂接手、缺测恢复两份 CSV 均与提交前及历史文件一致。仅验证同一进程内的错误恢复。Unity 和真机按用户要求暂缓。
恢复先核对两棵工作树与远端。运行 python Tools/R4Interaction/check.py 并查看 queued jaw snapshots。下一步可在部分重试成功后继续新增快照和试次，检查当步反馈停止、重试通知与同名冲突是否相互影响。

## 2026-12-28 07:11:45 北京时间 · 复夹试次中分批恢复快照 · 检查点 7b925fc

已核实两棵工作树、远端与基线，启动时均干净。复查短暂接手、360 ms 夹头缺测和取消后复夹。在写盘成功通知里再次重试，旧版 ExportQueue.Flush 发生 ArgumentOutOfRangeException，外层循环继续使用了内层删除前的下标。现在先完成本批写盘和队列更新，再依次通知。保留首个试次的同名冲突，分 64 次恢复快照目录，每次在反馈停止后同一步继续保存，后续试次继续入队。
纯 C# 1036729 个断言通过。640 份重试快照与 128 份终止归档逐字节匹配即时结果。1152 行接手和 640 行夹头恢复 CSV 与历史文件一致。种子 2807 三类压力各 50000 组，共 1920 万步通过。仓库 pytest 282 项及 181 个子测试通过，anyio 弃用警告 1 条。仅测进程内同步保存，Unity 和真机按用户要求暂缓。
恢复先核对两树及远端，运行 python Tools/R4Interaction/check.py 并查看 partial retries、queued jaw snapshots。下一步复跑提交版本，核实远端离线工作流。

## 2026-12-28 07:13:46 北京时间 · 重试与同一步保存复核 · 检查点 23f14b7

已核对代码远端 SHA，GitHub 离线检查 52186287966 成功。提交后复跑 1036729 个断言和归档审计通过。两份合成 CSV 与提交前及历史结果一致。未验证进程中断恢复，Unity 和真机按用户要求暂缓。
恢复先核对工作树、基线与远端，再运行 python Tools/R4Interaction/check.py。下一步可检查恢复后同一步立即成功的快照和仍在排队的旧快照交错时，按事件时间重建的顺序及去重。

## 2026-12-28 08:06:56 北京时间 · 延后写盘与同一步新增快照 · 检查点 0cce46b

两树启动时干净，已核对远端、基线、进度及失败记录。扩展 128 个夹具复夹试次。在其中 64 个试次中，模拟停止反馈后直接保存，早先的四份快照仍然在队列中，随后再让同一步另一份保存进入重试。新增 report.py --snapshots，一次审计归档后逐份验证两条事件流的前缀，按步和共享序号排列，重复路径去重，同一采集点保留独立目录份数。未改变训练评分或原始记录格式。
离线自检通过，独立 C# 1036793 个断言。704 份快照对应 576 个采集时点，128 份正式归档与即时导出一致。拒绝跨试次记录及 24 组同一步落稳读数冲突。1152 组松夹短暂接手和 640 组跨冷却恢复的 CSV 与历史结果一致。种子 2808 普通、隐藏争抢、快速操作各 50000 组，1920 万步通过。pytest 282 项及 181 个子测试通过，anyio 弃用警告 1 条。Unity 和真机按用户要求暂缓。
恢复先核对两树和远端，运行 python Tools/R4Interaction/check.py，查看 immediate saves 和 contradictory same-step。下一步检查远端离线工作流及提交后复测。

## 2026-12-28 08:08:42 北京时间 · 时间线提交后复核 · 检查点 14ea7ea

已核对远端 14ea7ea 和 GitHub 离线工作流 52192506804，状态成功。复跑 1036793 个断言及全部审计通过，704 份快照、576 个采集时点和 24 组矛盾反例结果一致。两份 CSV 与提交前及历史版本一致。未推断相同采集点的点击顺序。Unity 和真机按用户要求暂缓。
恢复先核对两树及远端，运行 python Tools/R4Interaction/check.py。下一步可检查同一试次多个中间快照之间累计穿入读数是否倒退，以及长时间没有新事件时跨步保存的区分。

## 2026-12-28 09:05:21 北京时间 · 穿入读数的跨步一致性 · 检查点 c07e3c4

启动时核对两棵工作树、指定基线、远端、进度和失败记录，均无并发修改。原版时间线只检查单份快照与归档，同一试次的 36 组跨步矛盾全部漏检。现将快照帧与正式归档中的物体事件按物理步对照，分别检查每个物体的峰值、最长连续穿入步数、缺测回退及增长上限。报告按采集点输出 penetration。旧记录缺少帧数据时保持缺测。
独立 C# 1037033 个断言通过。两种种子、三种布局的 54 个无新增事件的采集点均保留。36 组矛盾和 24 组释放后不可能的步数增长全部拒绝。704 份复夹快照复核通过。1152 组短暂接手、640 组跨冷却缺测恢复的 CSV 与历史版本一致。种子 2809 三类压力测试共 1920 万步通过。pytest 282 项及 181 个子测试通过，anyio 弃用警告 1 条。仅审计传入的合成记录，Unity 和真机按用户要求暂缓。
恢复先核对两树与远端，运行 python Tools/R4Interaction/check.py，检查 quiet depth 和 impossible penetration。下一步确认提交后复测和 GitHub 离线工作流。

## 2026-12-28 09:07:32 北京时间 · 穿入审计提交后复核 · 检查点 71321b9

已核实远端代码 71321b9 和 GitHub 工作流 52199624161，状态成功。提交后本地复跑 1037033 个断言和归档审计通过。命令行追加核对所有 6 组无新增事件试次，重复路径不增加份数。不能据此推断缺测期间的实际接触轨迹。Unity 和真机按用户要求暂缓。
恢复先核对两树与远端，运行 python Tools/R4Interaction/check.py。下一步可检查在明确丢步或连续缺测后，最长连续穿入段能否错误地跨过已知中断，并比较不同手侧和目标的计数隔离。

## 2026-12-28 10:11:24 北京时间 · 已知中断前后的最长连续穿入段

从 e6a8f48 继续。旧版在两次快照之间用经过的步数限制最长段增长，允许将掉帧期间计入连续穿入。用同一批合成数据对比，旧版接受了 48 组矛盾时间线。现在按物体分别维护历史最长段和当前段的上界，先处理同一步的持有中断和离手丢步，再核对事件和快照。40 组正常双物体试次通过，48 组矛盾全部拒绝。仅有累计值时无法确定缺测发生的确切时间。
离线检查通过 1039449 个纯 C# 断言，.NET Standard 2.1 选定逻辑编译通过。1152 组夹具释放及短暂接手、640 组错开恢复的 CSV 与历史基准逐字节一致。种子 2810 三类压力测试各 640 万步通过。pytest 282 项、181 个子测试通过，anyio 弃用警告 1 条。Unity 和真机按用户要求暂缓。
恢复先核对工作树、分支与远端，运行 python Tools/R4Interaction/check.py，检查 depth gaps 与 quiet depth。下一步复测提交版本并核对远端离线工作流。

## 2026-12-28 10:13:25 北京时间 · 双物体丢步复核 · 检查点 07c7ade

远端代码和 GitHub 离线工作流 52207619857 已核实，状态成功。提交后复跑 1039449 个断言和归档检查通过。命令行另外核对 40 组试次的 200 个时点，重复路径未增加份数。现有归档缺少中间深度时仍只能验证已知上界。Unity 和真机按用户要求暂缓。
恢复先核对两树、远端和本目录测试报告，运行 python Tools/R4Interaction/check.py。下一步可核对仅有最终归档、缺少快照的丢步验证，以及恢复当步换手和另一物体同时离手的计数隔离。
