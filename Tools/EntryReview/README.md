# 七入口离线核对

Python 3.10+，标准库。外部验收表和日志放在仓库外。不会写回宿主、更新验收状态或重新打包。

```sh
python -B -m unittest -v
python -B entry.py --matrix /path/V5_ACCEPTANCE.csv --revision <40位提交号> --out review.json
python -B entry.py --trace /path/one-round.json --out round.json
```

入口表校验 61 个唯一编号、模块和既有通过凭证引用。revision 是调用人核实的外部文件版本，sha256 针对实际输入字节。历史状态、待测 P0 与本轮证据分开。不能靠旧路径给当前构建签字。

每个 host-trace/1 文件只放一个回合。输入范例见 test_entry.py 的 trace 和 event 函数。source 用 fixture（合成）或 export（已核实来源的导出），seed 为原种子。ms 是同一单调时钟，input 是 mouse、keyboard、host、bci 或 system。host 不默认为脑控。菜单选择不计入操作渠道，游戏中的接管归 mixed。只有正常结束、无异常、仅脑控操作的导出才标记 eligible_bci，仍需复核原日志。暂停冻结有效时间，失焦清除方向。

- pointer 只允许鼠标选模式，分别检查 aim 的 shot 和 pursuit 的 sample。按屏幕物理像素减窗口原点后除以缩放，核对同帧逻辑坐标。坐标对齐不代表击中靶心。
- rhythm 计算去掉暂停的按住时长。traffic 依据已记录的同车道投影区间重算碰撞采样数、停止延迟和终点采样数。不是重建交通引擎。头向不补眼动，末尾未停的危险保留 open_hazard。
- claw 检查提前泄露、确认与取消。其余三类按前后状态摘要检查非法推进、撤销及重装。legal 由独立规则或人工复核提供，此工具不证明关卡几何可行。

尚需真实宿主日志映射、每关回归、DPI/输入链和发布回退实测。任一 issues、未结束、未解决危险均须回查该行，不能作为宿主通过证据。

## 逐事件复算与证据边界

`python3 -B -m unittest -v` 执行纯合成回归。每个入口都只检查已有记录，不能改变应用行为。保留原始文件及其版本到授权的本地目录，不提交真实记录。示例字段和可直接运行的合成记录见 [test_replay.py](test_replay.py)。外部应用的私有映射应单独保管。

### 输入来源、暂停与停步

`entry.py` 的 `host-trace/1` 支持下列补充字段。

- G02 用 declared_input 指明本局预期渠道，实际渠道按每次操作的 input 分段。channels.spans 包含首末样本有效毫秒与样本数，暂停切段。unknown 表示无从判断，host 仅表示宿主转发。预期脑控而样本均为鼠标也列为 mixed。系统生成的位置采样不充当输入。跨段空白不补时，不能据此推算连续脑控的占空比。
- G03 菜单仅允许鼠标启动，失焦时中止坐标检查，resume 后用当帧 origin_px、scale、draw_frame、input_frame 重新核对。测试覆盖 3 种缩放的九点、负坐标窗口原点和失焦跨屏恢复。正式多屏、真实点击及同帧证据仍需另采。
- G04 默认 pause_policy 为 freeze，剔除暂停时长后续算。若宿主在暂停时释放按键，明确设置 release，恢复后必须重新按下，孤立抬键计作 orphan_release。island_enter 与 island_exit 标记进入安全岛及恢复方向后离开。碰撞采样数不能直接当作独立碰撞次数。
- G16 timeline 使用去暂停的活动毫秒，依次核对 hazard、withdraw 和首次零位移 position，退键后仍移动会报告异常。少一环时不补停步时间。invalid_gaze_ms 汇总显式无效区间，未测得有效眼动时 eye_hits 为空。

### 独立的行为记录

在仓库外新建独立目录，放入 UTF-8 的 events.json，运行 `python3 -B replay.py /path/to/evidence`。schema 填 replay/1，source 为 fixture 或 export，game 与 events 的约定见下表。各事件均需 event 和不倒退的整数毫秒 ms。输入渠道不可按文件名、设备标签或预定实验分组补写。测试例均为自造。

| game | 所需事件与字段 | 核对结果 |
| --- | --- | --- |
| pointer | start 带 mode 与 input，可选 declared。pursuit 的 sample 记 error，aim 的 shot 记 trial、distance、radius、blocked、hit。以 finish 或 cancel 收尾 | 两模式独立。追踪仅给采样点平均误差，打靶按距圆心距离和遮挡重算。重复试次或异常命中不计分 |
| sokoban | level 后按方向 action 配对 request、result。outcome 取 push、walk、blocked_push、wall，另记 undo、complete | 首次决策延迟、推箱与无效推动、撞墙、撤销和完成数。缺失的首次决策保持空值 |
| claw | trial、confirm、result 用 id 关联。confirm 记录 input，result 记录 hit 及 success、near 或 miss。preview 只传已向玩家显示的字段。末尾 finish 或 cancel | 逐次确认来源与三类结局。未确认、提前泄露、异常、取消或未结束不给成绩。界面可见性需核对画面 |
| traffic | level 提供 seed 和 finish。motion 给 position，collision 给同一时点的 position、half_width、half_depth、lane 区间、vehicle_length 和 vehicle_offset。goal 取最后一次位置 | 按已有几何样本核查碰撞和越过终点。采样间漏碰与车辆生成过程需单独复测 |
| towers | preview 的 goal 与 level 的 initial、goal、capacities、game、level 核对。place 或 reject 记录 from、to、piece，complete 附 level、moves、illegal | 顺序重放三关汉诺塔和两关伦敦塔，复查非法推进与到达目标 |
| lock | level 含 level 和 pieces，partial、extract 记录 piece 和三轴 before、after，另记 undo、reset、complete | 复算位移连续性、撤销栈和独立抽出数量。目标图、误点、双通道与独立许可状态图另见 [Acceptance.md](Acceptance.md) |

### 直接读取 Unity 三维过街 JSONL

按公开项目 [StreetEventLog](https://github.com/ZZX0109/UnityGame-for-BCI/blob/5d2b2351070974c0c87d73927c36bc864b46ad8e/Assets/StreetCrossing/Scripts/Save/StreetEventLog.cs) 和 [StreetResearchLog](https://github.com/ZZX0109/UnityGame-for-BCI/blob/5d2b2351070974c0c87d73927c36bc864b46ad8e/Assets/StreetCrossing/Scripts/Save/StreetResearchLog.cs) 的原生行结构分别运行。文件名以实际导出为准。

```sh
python3 -B street.py /path/to/local-copy Logs/attempt.jsonl
python3 -B street.py /path/to/local-copy Research/channels.jsonl
```

两流分别生成会话标识。工具逐文件核查，拒绝跨会话、场景、记录类型拼接。在同次尝试中按 simulationSeconds 转毫秒。NearMiss、VehicleConflictAtEntry、Collision、CrossingEnd 为原始预警、接触或结束记录，无法确认首次可见危险、退键和实际停步。只有额外埋点 HazardOnset、InputWithdrawn、MotionStopped 按顺序齐备才计算耗时，旧版缺项留空。眼动注册行、相机方向和 measured=false 均不计眼动样本。没有独立目标区域时 eye_hits 始终为空。缺测区间终点 null 表示该流内未观测到恢复。

目前 3D 导入回归使用合成行，正式 Unity 和设备记录仍需实测。终端结果中的 device_acceptance 固定为 NOT_TESTED。

使用 `python -B probe_writers.py` 可在装有 .NET 8 SDK 且 Git 中已有上述提交的环境复查实际写入字段。程序先核对两个历史 C# 写入器的源码摘要，在临时目录编译原文件。存储路径、向量、警告和 JSON 序列化由 [小型测试替身](writer_probe/Probe.cs) 提供。测试对照三份合成输出，检查近失误不推算停步、两种文件的会话独立、未接设备的相机不算眼动、注册行与单次模拟眼动分开、无效脑电值不写入。没有运行 Unity 的 JsonUtility、实际车流、渲染或设备。

### G16 跨文件对时与停步记录

可选 [街道接入补丁](street-instrumentation.patch) 只针对上述 `5d2b2351070974c0c87d73927c36bc864b46ad8e` 的独立测试副本。此分支没有替换原场景。先运行 `python -B probe_street_pair.py`，脚本核对历史五个文件的摘要，在临时副本验证补丁，再用 .NET 8 和模拟存储、JSON、位移输入运行两种 C# 写入器与停步探针。独立复核通过后才考虑在旧版测试副本用 `git apply --check` 检查补丁。旧版 Unity 全工程编译、真实更新顺序、控制器和头显须另验。

- 每次场景重建生成随机 runId，两类日志保留各自 sessionId。研究日志在采样前采用游戏的实际 attempt，避免把关卡号或难度变体当成试次。新工具按 runId、scenarioId 与 attempt 匹配。旧文件仍用 street.py 单独查看。
- 桌面和 VR 均在 CharacterController.Move 前后检查角色水平位移。已观察到移动时，输入向量长度回落至 0.0001 以内记 InputWithdrawn，后续首个水平位移不超过 0.00001 米的更新记 MotionStopped，可在同一帧发生。位置变化由角色控制器给出，仅代表游戏角色。跳帧、重新给方向、提前被阻挡等使连续证据中断。按游戏仿真时钟量化到毫秒，同一仿真步不能确定更细的先后。阈值仅供工程调试。
- `python -B street_pair.py /path/to/copy Logs/events.jsonl Research/signals.jsonl` 导出原始撤销与停步时间。无标注时危险至停步耗时为空。可追加 `--marks annotations.jsonl`，每行填独立标注的 `runId`、`scenarioId`、整数 `attempt`、同一仿真时钟的整数 `onsetMs` 及证据文件的 64 位小写十六进制 `evidenceSha256`。现场另验录像摘要、对时和标注独立性。只在标注位于连续移动开始至退键之前、且同一段仅有一个标注时给出耗时。近失误、碰撞和警告不会被自动当成首次可见危险。相机方向不能填补眼动，注视命中仍留空。
