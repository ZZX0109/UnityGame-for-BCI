# 研发记录

时间为云端 UTC。按阶段写入进度，持续运行跨两小时再补记。恢复时切到 `r4/bci-motor-control-lab`，用 `git log --oneline 71560545..HEAD` 对照本文件和工作树。只在本分支继续。

## 01 工程核对
2026-12-26 16:28:38 · 初始工作树干净，远端基线 715605452859f6e0b42edceff029552aadd85297。六个分支均可读，未发现项目 AGENTS.md。新分支从此 SHA 创建。

- `r3/b-hands-1710` 的 HandSyncTrial 在 History 路径提前返回，HandSyncLab 又仅渲染相机 0。原入口及 R2 结果保留。共 13 个原 Python 测试文件，InspireG2 已有两套 Unity 测试程序集。
- `r3/b-eeg-1710` aa6f04bc 有 signal_connector、mi_validation、ofner、ofner_gdf、r2_stream。采用异步采样时钟，保留 M1 基线。预定动作与真实预测分离。
- `codex/eeg-signal-simulator` 883b2378 的合成器为 32 路 250 Hz，不能补成 Ofner 61 路 512 Hz。限定为合成域。
- `r3/a-analysis-20261221-1709` 05d69211 的 R3A/fusion.py 提供眼动驻留、新鲜度和仅预览约束。
- `sdk04` 01cc9e92 的本地 SDK 已随工程打包。复用 Wire 和 LocalLab。检查 `r3/b-glove-1710` d75ab368 的 GloveIntentGate，保留本工程已有的只读手套帧、显示绑定及 R2GloveBench，避免引入训练控制器或设备依赖。
- Unity 2022.3.62f3c1，Test Framework 1.1.33，SDK 1.0.0 和 glTFast 6.13.1 本地包，PICO OpenXR 为固定 Git 依赖。云端无 Editor，另配 Python 3.12 虚拟环境和 .NET 8 作独立验证。下一步实现信号接口。

## 02 输入层 · 2026-12-26 16:30:53

重用合成器、Ofner 格式与训练窗口。CSV、NPZ、JSONL、EDF 及只读输入校验测试 11 项通过。未取得本地授权 GDF。下一步接入解码器和意图协议。

## 03 解码与传输 · 2026-12-26 16:33:02

实现 M1 与 tangent 的训练和因果解码、合成域独立分类、本机 UDP 只读接口及 JSONL。19 项 Python 测试通过，含随机信号上分窗与原批处理的一致性，未用真实数据推断效果。恢复时运行 python -m pytest -q Tools/BCIMotorLab，再接入三手控制。

## 04 三手控制 · 2026-12-26 16:37:57

MotorSession 分离文件、SDK、只读本机和故障脚本。原历史按钮未改。复用 25 ms 时钟、三段姿态解算及独立接触反馈。python Tools/BCIMotorLab/run_csharp.py 完成 24 个检查。Unity 参考库兼容性编译完成，尚需 Editor。下一步开发数据记录和独立面板。

## 05 评估与导出 · 2026-12-26 16:40:22

独立记录反馈向量、事件与各路响应。支持只读评估侧车及 CSV、JSON、离线 HTML。纯 C# 检查 28 项通过，含构造的成功和掉落轨迹以及三格式读回。下一步在 HandSyncLab 面板接入任务和结果导出。

## 06 实验面板 · 2026-12-26 16:42:22

复用 HandSyncLab 相机和渲染目标。增加中文独立模式、信号显示、分源时间线、辅助选择、故障及融合预览。兼容性编译零错误，未进行界面或物理运行验收。下一步补全 Unity 测试及跨语言回归。

## 07 回归测试 · 2026-12-26 16:48:15

全套 Python 191 通过、1 Windows 专项跳过。历史包用明确标记且禁止导入 Unity 的临时测试替身。C# 32 项检查通过，包括本机 UDP 抢占、SDK 和三种导出。新增 Unity 两套源码已做替身编译，未运行 Editor。下一步审查指标口径和交付文档。

## 08 配对验证 · 2026-12-26 16:49:38

辅助对照仅配对完整且逐帧输入一致的两轮离线试次，两个新增匹配与拒配用例使纯 C# 合计 34 项通过。重复替身编译零错误。恢复时对照 LOCAL_VALIDATION.md 执行本地验证。

## 09 交付包 · 2026-12-26 16:54:05

六份文档、相对链接、Unity 新脚本的 meta 及 Git 变更路径已核查。合成及外部输入示例已实际执行。未满两小时，采用逐阶段记录。交付时以 git rev-parse HEAD 和 git ls-remote origin refs/heads/r4/bci-motor-control-lab 核对，后续本地验收从 LOCAL_VALIDATION.md 开始。

## 2026-12-27 11:37:02 北京时间 · clear predictions on signal loss and align external frames with the Unity gate · 检查点 c0df6f2

恢复时本地和远端均为 c0df6f2，工作树干净。原流程在合成信号第 26 块模拟断流后返回 STOP，但携带上一决策的 REST 和 0.7748886241338859。现在无效信号和恒值通道的 STOP 都清空预测和分数。外部文件拒绝布尔序号与分数、空名、流参数切换、无新决策标记的动作切换及 25 ms 同周期重复动作，保留 STOP 优先。
python -m pytest -q Tools/BCIMotorLab 通过 32 项，1 条 anyio 弃用警告。无 Unity，真机用户暂缓。恢复后复测独立 C#、加入决策后评价、拒判阈值对照及眼动目标预览。

## 2026-12-27 11:39:15 北京时间 · compare rejection and calibration offline with causal gaze dwell previews · 检查点 b59df43

R4.5 使用原 sim32、M1、tangent 输出的独立决策，校验身份、版本、采样域、时间及停止优先级。拒判比较阈值 0.5 至 0.9，原算法仍为 0.6。目标只在解码后读入，眼动只产生预览事件。可选等序回归只拟合另一会话的预测正确率，不回写控制。合成演示种子 42 与 43，均在训练种子范围外。
python -m pytest -q Tools/BCIMotorLab 通过 43 项，检查改标签不改预览、不计心跳、会话复用、缺测、重复、断流、过期眼动和连续确认。未使用受试者数据及实体设备。恢复执行 regression.py 和 run_csharp.py，见 LOCAL_VALIDATION.md。

## 2026-12-27 11:42:51 北京时间 · document offline evaluation, independent calibration and regression results · 检查点 6443b34

补充五份说明并核对变更路径。常规 98 项与 6 组旧脚本合计 211 项通过，另有 20 个子测试。Windows 文件锁用例在 Linux 跳过。独立 C# 34 项通过。新示例只使用合成输入，176 次独立决策，原阈值接受 157 次、拒判 19 次，4 次眼动预览。Unity 未运行，真机用户暂缓。下一步从此分支执行 LOCAL_VALIDATION.md 离线入口，复核标签末端覆盖和跨会话隔离，禁止把合成结果视为临床表现。

## 2026-12-27 12:14:10 北京时间 · isolate calibration replays and session-bound labels with explicit gaps · 检查点 5b84784

北京时间 12:06:18 核对基线与 HEAD，起点 5b84784 与远端一致。12:11 复现截短并改名的评价流能用于校准 126 个决策，且无法标出目标有效期结束。5 项新增测试先失败。现在连续 20 次带变化分数的决策与评价集完全相同即拒绝校准，标签表可明确结束有效期，目标、校准与眼动 CSV 逐行核对可选会话号。回归新增 CLI 交叉会话拒绝且不产生输出文件。
pytest 专项 49 项通过。regression.py --urdf /workspace/scratch/right.urdf 共 217 项通过、1 项 Windows 锁跳过，20 个子测试另列。run_csharp.py 34 项通过。未改变原解码或控制，合成演示除两个新增覆盖字段外与上次逐项相同。未运行 Unity，真机用户暂缓。恢复先复跑离线示例与专项测试，再核查文档和文件范围。

## 2026-12-27 12:14:49 北京时间 · document annotation intervals, replay checks and session evidence · 检查点 c27f536

更新会话列格式、空标签结束行示例和复测边界。git diff --check 通过。恢复按 LOCAL_VALIDATION 的离线阈值和融合预览操作，下一轮补查心跳与异常终止。Unity 未执行，真机暂缓。

## 2026-12-27 12:17:46 北京时间 · link offline regression evidence to published GitHub commits · 检查点 fc17b82

原生 Git 短暂无法认证，已通过同一仓库的 GitHub 连接器以预期父提交逐阶段发布，未强推。恢复后 git fetch 和 git cherry 证实两次等价提交，c27f536 对应 f5f4707，69c0036 对应 fc17b82。两对 tree SHA 分别为 50ca5a6dae72dd66d4c0de5b8d934b34f543f823、4a6d734ade189d950678a0a911b8cdef7f5a194f。保留本地备份后工作树已与远端一致。仅更新证据定位，不变更算法。恢复先检查 git status 和远端提交，再按 LOCAL_VALIDATION 复跑。Unity 未执行，真机暂缓。

## 2026-12-27 12:29:58 北京时间 · verify decoder heartbeats, dropout timing and unambiguous JSONL · 检查点 ed1fd65

北京时间 12:23:21 检查 ed1fd65 和远端一致，基线未变。合成流首次运行新测试 29 项失败、1 项通过，其中包含新增终止摘要尚不存在。修复评分或预测改写、预热与拒判原因冲突、停止仍携带旧值、结束时刻不落在采样时钟及重复 JSON 字段。保留明确的未标注区间及有效前缀。外部简略心跳可省略重复字段，补回时与上次有效决策对照。
python -m pytest -q Tools/BCIMotorLab 82 项通过，1 条 anyio 弃用警告。两个原 512 Hz 分类器使用随机夹具互检。纯 C# 新增检查在第 1 个心跳未能拒绝注入分数，恢复后先修接收逻辑并执行 run_csharp.py。未启动 Unity，不做真机测试。

## 2026-12-27 12:32:16 北京时间 · latch inconsistent heartbeats and prevent interrupted assistance pairs · 检查点 85cbf5e

独立 C# 首个反例为第 1 个心跳中伪添分数。随后发现两轮都把末帧质量标错为 lost，仍可形成开关辅助对照。接收端现在停止并锁定冲突字段，文件预检拒绝异常 STOP、重复指令字段，真实断流前的有效决策仍保留。两个质量失效的末帧不能配对。原 history 与 preset 的时序保留。
run_csharp.py 49 项通过，仅独立 .NET 和本机模拟环回。regression.py --urdf /workspace/scratch/right.urdf 合计 250 项通过，另有 20 个子测试，1 项 Windows 专属跳过及 1 条 anyio 弃用警告。合成示例原字段逐项相同，增加终止摘要。恢复复核协议文档和远端提交。Unity 与真机暂缓。

## 2026-12-27 12:34:36 北京时间 · document heartbeat validation and abnormal stop results · 检查点 e093a26

代码 e093a26 在独立脑电分支推送并核实，更新协议、复测方法、测试报告和交接。后续优先用独立随机样本补查 512 Hz 中途断流及非整块收尾，检查旧档案的兼容边界。本轮未运行 Unity，全部真机测试用户暂缓。

## 2026-12-27 13:11:22 北京时间 · validate absolute sample times and heartbeat scopes across Python and C# · 检查点 905c0e4

修复前在 512 Hz 第 96 个采样处的 188 ms 被 Python 与 C# 拒绝。正常结束和信号丢失均受影响。还复现空流结束、残缺波形或无效功率可被离线评价接受。现按绝对采样时钟校验，保留 STOP 优先级，校验三路波形与频谱。反例只测试半毫秒向另一侧的错误取整，邻近毫秒有时对应相邻有效采样。
384 条随机预热短流通过 Python 与 SDK 文件预检，6 个错误取整均拒绝。M1 和 tangent 对随机输入的 2188 ms 终止保留首个决策，篡改 2125 ms 心跳被拒。90 项专项在 258 项全量 Python 回归内，另有 20 个子测试，1 项 Windows 专属跳过及 1 条 anyio 警告。独立 C# 53 项通过。本机模拟回环无设备，合成示例与上轮完全相同。Unity 和真机按用户要求暂缓。恢复从 test_integrity.py、test_decoder.py 和 run_csharp.py 复测，下一步核查接近时限的短块与异常停止。

## 2026-12-27 13:12:30 北京时间 · record sample-clock boundaries and offline replay evidence · 检查点 2579dc7

已推送并核验脑电代码 2579dc7。更新协议、测试报告、离线复现与交接。暂未收到 GitHub 远端工作流结果。Unity 与所有真机测试由用户暂缓。恢复后先核实远端及工作树，按 LOCAL_VALIDATION 的离线命令检查完整采样块与首个无效采样。

## 2026-12-27 13:21:46 北京时间 · prioritize final EEG signal faults over the session deadline · 检查点 1a55c6f

修复前 250 Hz 和 512 Hz 的最后一秒刚好恒值时均返回 duration。先修正 Python 后，C# 旧接收器以 invalid_stop 拒绝该文件。现按无效采样、完整恒值窗、时限的顺序终止，均不再产生决策。两种采样率各跑完整 600 秒的随机输入，覆盖正常时限、恒值与末样本同时无效。独立 C# 经 SDK 文件、25 ms 仿真时钟与报告检查，确认末帧丢失和旧包锁止。
专项 92 项计入全量 Python 的 260 项通过，另有 20 个子测试、1 项 Windows 文件锁跳过与 1 条 anyio 弃用警告。独立 C# 71 项通过，含本地模拟回环。Unity 与所有真机按用户要求暂缓。恢复先运行 test_integrity.py -k deadline 和 run_csharp.py，再复核远端与交接文档。

## 2026-12-27 13:24:04 北京时间 · document offline deadline precedence and final-window checks · 检查点 4086257

代码 4086257 已推送并核验，更新协议、专项复现与测试报告。36 秒合成演示逐字段不变。GitHub 暂无该提交工作流结果。未运行 Unity 或真机。恢复后先比较远端与 HEAD，再按 LOCAL_VALIDATION 的时限专项复测，后续检查末块跨输入分片的停止边界。

## 2026-12-27 13:39:02 北京时间 · check the final partial EEG window across transport fragments · 检查点 0df7c10

250 Hz 和 512 Hz 的末尾短块均复现最后一秒恒值仍报 end。将最后一段有效采样加入同单位的一秒质量窗，流结束时检查，不补点、不重复分类。Python 更正后旧 C# 会以 invalid_stop 拒读，现两端均只接受采样时钟对齐且已有整秒证据的恒值停止。每种尾长都比较整段输入、跨末块切分、尾部逐点输入，合计 87 种尾长、4 种输入状态、1044 条流。
专项 94 项计入全量 262 项 Python 通过，另有 20 个子测试、1 项 Windows 文件锁跳过和 1 条 anyio 弃用警告。79 项独立 C# 检查通过，含 8 条末尾文件回放和本机模拟回环。36 秒示例逐字段一致。Unity 与真机暂缓。恢复按 test_integrity.py -k fragmented_terminal 和 run_csharp.py 复核。

## 2026-12-27 13:44:07 北京时间 · document fragmented EEG termination and offline replay checks · 检查点 89e0d5c

已核验远端代码 89e0d5c，补充末块质量窗、对照条件及 8 组 SDK 文件回放的时间预期。1044 条离线流的分片对照和完整回归结果见 TEST_REPORT。未收到该提交的 GitHub 工作流记录。Unity 与真机均按用户要求暂缓。
恢复时先核对分支与远端，按 LOCAL_VALIDATION 的 fragmented_terminal、deadline 和 run_csharp.py 复跑，下一步复查尾部分片元数据错误与信号异常同现的处理。

## 2026-12-27 13:55:50 北京时间 · reject malformed raw EEG fragments before interpreting invalid samples · 检查点 680eb5b

从 680eb5b 恢复。初次 61 例中 25 项失败。JSON 序号 true 被加一后等于第二片内部序号，终端误报 invalid_signal 并写出文件。其他畸形头部会触发非预期的类型或属性异常。现先核实原始会话、序号、起点和采样率，再读取矩阵。元数据或结构错误拒绝该片，不为不可信时钟编造停止时间。合法分片在首个无效点停止，后续损坏行不会覆盖它。
99 条新增测试计入实验台 193 项及完整回归 361 项通过，另 20 个子测试、1 个平台跳过和 1 条 anyio 弃用警告。独立 C# 79 项通过。36 秒合成演示评价与上次逐字段一致。未使用个人数据或设备，按用户要求暂缓 Unity 和真机。
恢复时运行 python -m pytest -q Tools/BCIMotorLab/test_fragment_faults.py 及 regression.py，后续复查有效终止后的截断和多种文件分块读取的一致性。

## 2026-12-27 13:56:45 北京时间 · document fragment precedence and rejection evidence · 检查点 df13b52

远端已核验 df13b52。归档 25 项初始失败、99 项最终专项和完整离线回归。明确区分分片被拒、合法点失效与停止后不再取下一片。GitHub 暂未返回该提交的工作流记录。Unity 和真机仍按用户要求暂缓。
恢复时检查分支与工作树，按 LOCAL_VALIDATION 复跑 test_fragment_faults.py 和 test_integrity.py。后续检查 CSV 预读与逐行分片的异常边界。

## 2026-12-27 14:12:56 北京时间 · stop reading raw CSV and JSONL at the confirmed EEG fault · 检查点 ce5cd92

从 ce5cd92 恢复。初测 32 项有 15 项失败。CSV 整文件预读时，停止后的坏行会覆盖信号失效，未闭合的引号还会被误读。现按解码块或首个无效点交付 CSV。先检查本行时钟、宽度、掩码与数字，再判信号质量。CSV 和 JSONL 都在消费当前行时严格检查 UTF-8，后续损坏字节不再抢先报错。CSV 直接读取仍可验证余下行，解码器在 STOP 后不再取行。
新增 40 项通过，计入实验台 233 项及完整 Python 回归 401 项。另有 20 个子测试，1 项 Windows 共享锁跳过及 1 条 anyio 弃用警告。独立 C# 79 项通过。36 秒合成示例评价不变，命令行复现有效失效在 1120 ms 停止，错误时钟不写文件。未启动 Unity 或接触真机。
恢复时核对分支后运行 test_csv_boundaries.py、test_fragment_faults.py 和 regression.py。后续复查异常数字与单位换算边界。

## 2026-12-27 14:14:17 北京时间 · document CSV stop ordering and offline test evidence · 检查点 4801a49

已核验远端代码 4801a49。架构与本地复测说明已区分 CSV 逐行校验、JSONL 分片校验、STOP 终止与继续读取整份文件的用途。归档 40 项专项、401 项 Python 通过、79 项 C# 通过及平台跳过项。GitHub 未返回对应工作流。Unity 与真机按用户要求暂缓。
恢复时核对当前分支与远端，复测 test_csv_boundaries.py 和 test_fragment_faults.py。下一步关注极端数值在单位换算和显示阶段的处理。

## 2026-12-27 15:13:57 北京时间 · stop on out-of-range EEG samples and spectra before inference · 检查点 d53971f

首轮边界专项 63 项中有 40 项失败。修正后加测发现两种采样率的末段功率谱超界仍按 end 结束。已统一输入、显示和评价的协议数值上限，先按源单位检查每个通道及有效位，再换算。合规分片中首个异常点立即终止，CSV 不再为此读取后续坏行。完整窗及收尾短块都按恒值、频谱顺序复核，关闭显示时也生效。此上限只用于数据传输。
83 项合成边界测试通过，计入 484 项 Python 离线回归，另 20 个子测试通过，Windows 共享锁一项跳过，anyio 弃用警告一条。独立 C# 83 项通过，含已作出一次决策并重复一次心跳后的四组新增回放。按用户要求暂缓 Unity 和真机。
恢复时核对分支和远端，复跑 test_numeric_limits.py、run_csharp.py 和 regression.py。下一步补充停止顺序和本地复测说明。

## 2026-12-27 15:16:12 北京时间 · document sample and spectrum stop ordering across fragment boundaries · 检查点 b4ff72f

已核实代码 b4ff72f 与远端一致，补齐本地复测、接口、测试和交接说明。独立复跑实验台 316 项及 36 秒合成评价，前后 JSON 一致。GitHub 未返回对应推送工作流。Unity 与真机按用户要求暂缓。
恢复先核对工作树与远端，再跑分片故障专项。下一步复查原始 JSONL 数值类型和异常终止顺序。

## 2026-12-27 15:19:04 北京时间 · reject malformed raw JSONL cells before missing-sample handling · 检查点 b06ec9b

在缺测点前后放置布尔值和带引号的数字，新增 24 项中 20 项原先错误地生成信号丢失。现在先对整片数值类型及行宽做检查，合法数值与 null 仍按最早异常时钟处理。分片专项 123 项通过。命令行验证同片布尔值、字符串拒绝写文件，合法片内缺测在 1116 ms 终止且不读下一坏行。
全量回归 Python 508 项通过、20 个子测试通过、Windows 共享锁 1 项跳过、anyio 警告 1 条。独立 C# 83 项通过。未运行 Unity 或真机。恢复先核对分支与远端，复跑 test_fragment_faults.py 和 run_csharp.py。下一步核实推送与更新验收记录。

## 2026-12-27 15:19:27 北京时间 · record raw JSONL type validation and final offline regression · 检查点 0e9ea81

已核实远端代码 0e9ea81。架构和本地复测文档列出合法 JSON 单元格及格式错误优先级，报告已补齐命令行对照和 508 项 Python、83 项独立 C# 的结果。GitHub 未返回该提交对应的推送工作流。Unity 和真机继续按用户要求暂缓。
恢复先核对两树 HEAD 和工作区，复跑 test_fragment_faults.py 和 test_numeric_limits.py。下一步用离线内存替身检查不同输入路径对有效掩码类型的处理。

## 2026-12-27 16:03:07 北京时间 · preserve masked EEG samples and reject malformed array flags before decoding · 检查点 6c78a8e

15:59 核对远端、两分支基线和工作树，起点 6c78a8e。新增 80 项，初测 56 项失败。NumPy 转换会读取被遮蔽电极的底层数值，掩码中的缺测或复数、时间间隔类型可误作二元标记。按块保留遮蔽信息，将缺测电极视为无效采样，先拒绝当前块中缺失或类型非法的有效性标记。保留布尔、整数、实数 0 和 1 兼容性。
新 80 项及原输入 11 项通过。完整 Python 回归 588 项与 20 个子测试通过，Windows 共享锁 1 项跳过，anyio 弃用警告 1 条。独立 C# 83 项通过。只读流使用内存替身。Unity 和真机按用户要求暂缓。
恢复时核对远端和分支，运行 test_array_validity.py、test_fragment_faults.py 及 regression.py。下一步补齐契约、报告和验收说明。

## 2026-12-27 16:08:28 北京时间 · verify masked tail ordering at heartbeat and deadline boundaries · 检查点 5064f2d

已核对远端代码 5064f2d。将遮蔽电极与未知有效性标记同现的测试延伸到一次决策和心跳之后。250 和 512 Hz 在同片内拒绝结构错误，分开到下一片则分别保留 1128、2158 ms 停止。末点恰为 600000 ms 的遮蔽电极优先于恒值和到期。
数组专项 82 项计入 Python 全量 590 项，另 20 个子测试通过，1 项 Windows 锁测试跳过和 1 条 anyio 警告。独立 C# 回放 85 项通过，含 14 个跨片组合。按用户要求未运行 Unity 与真机。
恢复核对工作树和远端，复跑 test_array_validity.py、test_integrity.py -k deadline 和 run_csharp.py。下一步归档本轮结果。

## 2026-12-27 16:09:21 北京时间 · document masked EEG inputs and terminal replay checks · 检查点 4dc9f4b

已核实 5064f2d 和 4dc9f4b 的远端提交。架构、复测与交接说明已补全，另用两种采样率和无符号整数、有符号整数、浮点三种输入做了 6 组对照，原数组和遮蔽位置未改写。两次 GitHub 查询均未返回对应推送工作流。Unity 与真机按用户要求暂缓。
恢复时先核对两树远端与 HEAD，再按 LOCAL_VALIDATION.md 跑有效性、时限与回放专项。下一步以离线替身复核采样时钟漂移和缺测同时出现的处理顺序。

## 2026-12-27 17:03:00 北京时间 · reject overlapping live EEG blocks before interpreting signal loss · 检查点 e5abd6d

16:58 核对远端和两基线，起点 e5abd6d。初测 90 项中 65 项失败，修正测试漏算的起始包后复现 64 项。原检查只比较起点，能漏掉相邻片重合与超过一采样周期的跳变。新增相邻片校验，整数计算避免超大时间戳浮点溢出。损坏分片先拒绝，合法分片才报告缺测。
时钟、遮蔽与分片专项共 295 项通过，计入 680 项 Python 全量回归，另 20 个子测试通过，1 项 Windows 锁测试跳过和 1 条 anyio 弃用警告。独立 C# 85 项通过。新增只读输入及发布测试使用内存替身，没有连接设备。Unity 与真机按用户要求暂缓。
恢复先核对分支与远端，复跑 test_live_clock.py、regression.py 和 run_csharp.py。下一步更新契约及验收报告。

## 2026-12-27 17:07:40 北京时间 · document adjacent sampling clock limits and offline fault ordering · 检查点 bebab12

已核验远端代码 bebab12。补充相邻片与全程时钟误差的边界、故障时已生成前缀的含义和 90 项专项复测说明。GitHub 未返回对应推送工作流。只运行离线逻辑和模拟回放。Unity 与真机均暂缓。
恢复先核实两树远端和 HEAD，按 LOCAL_VALIDATION.md 运行时钟专项。后续在内存中检查新鲜度阈值和末段时钟异常的处理顺序。

## 2026-12-27 18:10:57 北京时间 · Recheck live step age after encoding without discarding a validated STOP · 检查点 234fe60

从 234fe60 恢复，本地与远端一致，已核对基线。首轮新鲜度测试中，负分片参数构成意外超时的输入，修正夹具后 90 项中仍有 24 项失败。旧发布路径会给过期决策和心跳加上新的发送时间。修复后检查每个解码步首个新增采样的单调时间，保留跨分片、片内偏移及计时抖动。时钟或整片新鲜度非法先拒绝，合法末片的无效采样产生一次无估计 STOP。
新增离线专项 93 项通过，发布时钟和传输均用内存替身。全量 Python 660 + 14 + 20 + 33 + 32 + 12 + 2 = 773 项通过，另有 20 个子测试通过、1 项 Windows 共享锁跳过，anyio 弃用警告 1 条。独立 C# 85 项通过。未运行 Unity 或真机，用户暂缓。
恢复先看本分支状态，在仓库根运行 python -m pytest -q Tools/BCIMotorLab/test_live_freshness.py。随后核对发布边界、接收端超时和文档。

## 2026-12-27 18:14:02 北京时间 · Document live freshness boundaries and offline terminal ordering · 检查点 1931830

已核验远端代码 1931830。更新架构、复测说明、验证报告和交接。发送前检查新增样本，接收端仍需独立检查 sentMs 和断流。两处检查均为 250 ms，尚无端到端时延保证。仅离线测试，未启动 Unity，真机按用户要求暂缓。
恢复时先核对工作树和远端版本，按 LOCAL_VALIDATION.md 复跑时钟与时效专项。下一轮用内存替身检查同一输入片连续产出多个解码步及接收端超时后的旧会话处理。

## 2026-12-27 18:44:14 北京时间 · Reject clock reversals across live burst writes and arrivals · 检查点 054b109

从 054b109 恢复，已核对基线、工作树和远端。用合成 61 路 512 Hz 信号让末片连续产出 2000 ms 决策和 2125 ms 心跳。旧发布器 44 项中 12 项失败，未发现两次写入之间或下一片到达时的单调时钟回退，也可能发出比上一个包更早的 UTC 毫秒。现同时检查相邻到达和写入，非停止包的 sentMs 须非递减。两步仍各按新增样本计时，已生成的 STOP 保持优先。
时钟、时效、多步发布专项 227 项通过，均使用内存替身。全量 Python 704 + 14 + 20 + 33 + 32 + 12 + 2 = 817 项通过，另 20 个子测试通过、Windows 共享锁跳过 1 项及 anyio 警告 1 条。独立 C# 89 项通过，含同毫秒心跳、250/251 ms 时效与超时后禁止恢复。Unity 和真机按用户要求暂缓。
恢复先核对远端和工作树，再运行 python -m pytest -q Tools/BCIMotorLab/test_live_bursts.py 和 python Tools/BCIMotorLab/run_csharp.py。下一步更新边界说明和验收记录。

## 2026-12-27 18:45:44 北京时间 · Record multi-step freshness and receiver timeout results · 检查点 9436977

已核验远端代码 9436977。架构、交接和复测记录已补充单片连续解码时的 250 ms 边界、单调时钟倒退、相同发送毫秒及超时恢复规则。未查询到 GitHub 推送工作流。未运行 Unity 或真机，未验证端到端时延。
恢复先核实分支与远端，再按 LOCAL_VALIDATION.md 执行多步专项和独立 C#。下一轮继续核对过期决策与后续分片错误交错时的顺序。

## 2026-12-27 19:05:00 北京时间 · Validate queued live decisions before attributing a preemptive STOP · 检查点 fb11588

从 fb11588 恢复，基线、两树远端和工作树一致。原 Poll 遇到 STOP 直接使用结束原因，跳过队列及停止包校验。26 组合成本机回环中 22 组原因错误、4 组合法终止缺少时间与质量证据。修复后在独立的门控副本按序核对未执行的输入，保留首个异常，合法终止保留来源序号、时间和质量。立即停止，未执行排队 CLOSE，提前收到停止时不记录负延迟。
独立 C# 95 项通过，含 26 组回环组合和 5 项排队心跳。新增 Python 48 项检查过期写入不得预读坏片、时钟与缺测优先级。只读流相关 275 项通过。Python 全量 752 + 14 + 20 + 33 + 32 + 12 + 2 = 865 项通过，另 20 个子测试通过、Windows 共享锁跳过 1 项、anyio 弃用警告 1 条。仅合成、内存及本机回环。Unity 和真机暂缓。
恢复核对分支，运行 python Tools/BCIMotorLab/run_csharp.py 与 python -m pytest -q Tools/BCIMotorLab/test_live_bursts.py。下一步更新 STOP 优先级和兼容性说明。

## 2026-12-27 19:06:20 北京时间 · Document terminal attribution and expired burst regressions · 检查点 faf079b

远端代码 faf079b 已核验，未查询到 GitHub 推送工作流。补充排队停止归因、无原因旧 STOP 兼容条件、独立 C# 与 Python 复现步骤。未启动 Unity 或真机，端到端链路仍未验证。
恢复时先核实两树及基线，按 LOCAL_VALIDATION.md 复测。下一步在内存中检查多条排队心跳和首次 REST 与停止同批到达。

## 2026-12-27 19:23:44 北京时间 · Keep the first queued heartbeat failure when rejecting live datagrams · 检查点 281f6fe

核实两个分支的工作树、远端和基础提交。从 281f6fe 继续。初版 150 组只读本机回环中，48 组较晚的入口拒绝掩盖了前序心跳问题，30 组编码或格式异常抛出到会话上层。入口拒绝和 STOP 现在都先在门控副本核对前序包。空数据报可被识别并锁止，不会挡住后续 STOP。保持既有的 250 ms 窗口与排队上限，未执行队列动作。
复测新增空包并将跳号与超前时钟分开，165 组全部通过，原 26 组排队停止通过。独立 C# 共 96 项通过。Python 回归 865 项、另 20 个子测试通过，Windows 共享锁 1 项跳过，anyio 弃用警告 1 条。历史打包使用临时测试替身。未启动 Unity，未连接设备。
恢复先核实本分支与远端，再运行 python Tools/BCIMotorLab/run_csharp.py 和 regression.py。下一步补充协议说明、异常复现与待测边界。

## 2026-12-27 19:26:05 北京时间 · Record multi-heartbeat STOP ordering and offline acceptance checks · 检查点 1a45751

已核实代码 1a45751 与远端一致，未查询到本次推送的 GitHub 工作流。已在协议、验证和交接文档记录前序心跳校验、空数据报、解码失败和停止后旧包处理。仅离线及本机回环，Unity 与真机仍暂缓。
恢复时核对本分支和远端，按 LOCAL_VALIDATION.md 检查 165 组、26 组与 5 项心跳对照。下一步检查跨 250 ms 边界的积压停止和结果来源时间。

## 2026-12-27 20:02:54 北京时间 · Validate queued heartbeats and watchdog before dispatch at the 250 ms boundary · 检查点 01f3135

从 01f3135 恢复。已核对基线、远端、两树和上一轮失败记录。内存时钟下 216 组 249、250、251 ms 对照在旧逻辑中有 40 组停止原因错误、12 组动作和来源不符。412 处延迟不符包含预热和终止两次检查。入队及派发前均按序核对已收到的包，重查上一包的断流时限。心跳、等待和停止步不显示派发延迟。
修复后 216 组四类偏差均为 0。另 10 组 UTC 到达和派发边界、原有 165 组多心跳及 26 组排队停止通过。独立 C# 107 项通过。Python 回归 865 项通过，另 20 个子测试通过，Windows 共享锁跳过 1 项，anyio 弃用警告 1 条。新增用例只用合成输入、内存时钟，既有用例使用本机回环和临时历史测试替身。Unity 和真机均暂缓。
恢复先核对本分支和远端，运行 python Tools/BCIMotorLab/run_csharp.py 与 regression.py。下一步补齐排队时效协议、复现说明与剩余边界。

## 2026-12-27 20:05:41 北京时间 · Document queue timing, source attribution and dispatch checks · 检查点 739cee6

远端代码 739cee6 已核验。补充 216 组来源时钟与包龄交叉检查、10 组 UTC 入队与派发检查、失败记录和延迟字段定义。GitHub 未返回代码提交的推送工作流。Unity 和真机继续暂缓，无设备或场景验证结论。
恢复核实本分支与远端，按 LOCAL_VALIDATION.md 复跑内存和回环测试。下一步核实手动停止与时钟回退重合时的来源时间、终止帧和界面数据源。

## 2026-12-27 21:07:05 北京时间 · Latch the first live stop and isolate clock rollback from terminal evidence · 检查点 1b3e31e

从 1b3e31e 恢复，核对了远端与两树。新增 96 组内存时钟、心跳与停止顺序对照。旧版有 24 组原因不符、48 组活动状态残留、16 组来源不符、48 组字段残留、96 组可重复写终止帧和 8 组时间倒退，各项可重叠。
入队与派发检查 UTC 回退，轮询前检查会话时钟回退。首个停止原因保留，终止帧不复用分数、眼动和关节数据。被拒绝的会话时间单列 rejectedMs。96 组偏差清零，复核 CSV、JSON 和 HTML。独立 C# 108 项通过。Python 865 项和 20 个子测试通过，Windows 共享锁跳过 1 项，anyio 弃用警告 1 条。界面及试次接线仅源码检查，Unity 与真机均按要求暂缓。
恢复时核对远端与分支，在项目根目录运行 python Tools/BCIMotorLab/run_csharp.py 和 regression.py。下一步补齐停止顺序、文件字段和重放说明。

## 2026-12-27 21:10:42 北京时间 · Document stop ordering, rollback timestamps and export verification · 检查点 601dd37

代码 601dd37 已推送并核验。记录会话步、本机 UTC 与发送时钟的判定顺序，补充 96 组复现与回读结果。GitHub 未返回对应的推送工作流。Unity 与真机仍暂缓，界面及宿主显示尚未实测。
恢复时先核对分支和远端，再按 LOCAL_VALIDATION.md 复跑独立逻辑。下一步检查同毫秒重复轮询、空队列等待和新旧会话切换。

## 2026-12-27 22:07:50 北京时间 · Check UTC on idle live polls and isolate report callbacks by run · 检查点 fd8ff46

从 fd8ff46 恢复，已核对远端、基线、两树、进度与失败记录。192 组空轮询、心跳及停止组合中，旧版有 64 组未识别时钟回退，32 组来源或动作不符，16 组停止后续读检查未通过。主动注入上轮停止回调时，192 组新报告均被提前封闭。各类相互重叠。
收到首包后，空队列轮询也记录接收机 UTC，不能刷新来源时钟或生成决策。报告仅接受本地试次 ID 相符的回调。上述四项差异归零。同一文件重播隔离及 250、251 ms 断流边界通过。独立 C# 112 项通过。Python 865 项及 20 个子测试通过，Windows 共享锁跳过 1 项，anyio 弃用警告 1 条。合成输入、内存时钟、临时历史替身和本机回环，按要求暂缓 Unity 与真机测试。
恢复时核对本分支与远端，按 LOCAL_VALIDATION.md 复跑 run_csharp.py 和 regression.py。下一步更新同毫秒复轮询、报告会话判定及复测记录。

## 2026-12-27 22:09:18 北京时间 · Document idle polling, replay isolation and the 250 ms checks · 检查点 d49858f

已推送并核验 d49858f。同步接收时钟采样点、试次回调隔离、断流边界、192 组失败记录和离线复验命令。GitHub 查询未返回本次脑电代码推送工作流。本地独立逻辑已验证，Unity 与真机均暂缓。
恢复时核对分支与远端，再按 LOCAL_VALIDATION.md 检查 idle polls、empty polls、same-file replay。后续可复查同一来源包在重复记录时是否影响决策计数、反应时间或停止记录。

## 2026-12-27 23:16:12 北京时间 · Deduplicate motor report callbacks and snapshot mutable lane buffers · 检查点 6f7f755

从 6f7f755 恢复，远端与本地、基线、历史失败记录均已核对。五类合成或替身输入各六种报告写入方式。旧版 30 组中有 20 组汇总、29 组帧、25 组事件、13 组终止一致性不符，各类可重叠。预设模式重复推进同一毫秒还会自产重复包，两个任务出现 4 处断言偏差。
报告按试次、当前仿真步和来源序号去重。保留同一包对应的后续运动步及同一毫秒的首次停止。保存独立帧和关节数组，重用缓冲区不会追改前帧。预设重复推进不再重复发包。复测 4151 帧和 90 对导出文件，偏差清零。独立 C# 114 项通过。Python 865 项和 20 个子测试通过，Windows 共享锁跳过 1 项，anyio 弃用警告 1 条。限内存、合成输入、临时历史替身及本机回环，未运行 Unity 或真机。
恢复先核对开发分支和远端，按 LOCAL_VALIDATION.md 运行 run_csharp.py 与 regression.py。下一步补充重复写入、报告时钟及离线验证范围。

## 2026-12-27 23:17:35 北京时间 · Record same-step report safeguards and bytewise export comparisons · 检查点 f890507

远端代码 f890507 已核验。文档记录活动帧、重复写入和同毫秒停止的优先级、旧版失败及 90 对文件的验证范围。GitHub 查询未返回本次代码推送工作流。Unity 与真机仍暂缓，未测场景内存开销。
恢复先核实分支和远端，再按 LOCAL_VALIDATION.md 检查 report writes 和 repeated preset steps。下一步可离线复查多轮抓放中 HOLD 与 CLOSE 的切换、缺测恢复和辅助配对。

## 2026-12-27 23:45:52 北京时间 · Preserve grasp evidence across HOLD and CLOSE and reject incomplete assistance pairs · 检查点 d2e358c

从 d2e358c 恢复，核对远端、基线和上轮记录。修正测试替身在 1300 ms 把 STOP 当作第三轮 CLOSE 的断言后，旧报告在 40 组双轮试次中有 32 组计次或成功率错误、34 组计时错误、32 组配对指标异常。配对失败残留旧汇总、JSON 和 HTML，7 组同步漏帧均误配。
连续 HOLD 与 CLOSE 沿用首个 CLOSE 的时钟、持有和失效记录，保留独立决策事件。圆柱抓握缺测时不用闭合度代替实际抓持。整轮未观测保留缺测，恢复后的不完整请求不能计成功。配对检查从零起的 25 ms 步进并清理旧结果。
48 组扩展试次及 7 组漏帧复测偏差均为零。纯 C# 118 项通过。Python 回归 865 项和 20 个子测试通过，Windows 共享锁跳过 1 项，anyio 警告 1 条。限模拟输入、临时历史替身与本机回环，Unity 和真机按要求暂缓。
恢复时先核实本分支和远端，再按 LOCAL_VALIDATION.md 复跑 run_csharp.py 与 regression.py。下一步同步计时、配对与缺测口径。

## 2026-12-27 23:50:28 北京时间 · Track drop samples independently from grip in assistance comparisons · 检查点 830db88

从 830db88 补查 24 组双轮抓握。旧逻辑全部偏差，包含脱落标志整轮缺失时填成零、仅脱落通道有效时漏计和两次真值之间缺测时重复计数。现在按独立的已观测脱落标记更新上升沿。未知不清除前一标记，无法证明全过程无脱落的请求不记成功。未修改输入、模型或控制路径。
复测 24 组偏差清零，48 组多轮对照继续通过。独立 C# 总计 119 项通过。Python 代码未改动，沿用同轮完整回归结果。Unity 和真机由用户暂缓。
恢复先核对远端分支，再运行 python Tools/BCIMotorLab/run_csharp.py。下一步同步多轮辅助配对规则、缺测项和复测记录。

## 2026-12-27 23:51:03 北京时间 · Document grasp timing, pairing eligibility and missing feedback tests · 检查点 f34db6c

代码 830db88 和 f34db6c 均已推送并核对远端。已记录连续闭合、首次响应、缺测规则、双向配对、漏帧拒绝以及前后对照。GitHub 未返回这两次推送的 CI 运行记录。独立测试未观测真实信号、物理抓握和干预效果。Unity 与真机继续暂缓。
恢复时核实分支和远端，按 LOCAL_VALIDATION.md 复跑 48 组加 24 组合成对照。下一步可查松开未完成即再次闭合、拒判后再闭合和同毫秒停止的配对边界。

## 2026-12-27 23:58:57 北京时间 · Require fresh support for regrasp and source completion for pairing · 检查点 c31d760

从 c31d760 恢复。已核对两树、基线、上轮报告及远端。48 组外部合成意图在未解除持有就再次闭合时，旧版全部误报完成和成功。20 组本地停止中，12 组借用了正常终止原因后误配。用每路上次已观测的抓持状态隔离旧持有，释放结算也要求当前已经松开。配对要核对输入源实际结束和末步时钟，不能仅靠结束文字。
复测 48 组无误计，24 对完整输入正确配对，20 对本地停止均拒绝。独立 C# 122 项通过。Python 主集 752 项、20 个子测试及附加 113 项通过。Windows 共享锁跳过 1 项，anyio 弃用警告 1 条。仅用合成信号、临时替身与本机回环。Unity 和真机按用户要求暂缓。
恢复时核实本地与远端分支，运行 python Tools/BCIMotorLab/run_csharp.py，检查 reclose 行。下一步补齐配对时钟与重新握持的离线验收记录。

## 2026-12-28 00:02:00 北京时间 · Document reclose, rejection recovery and source STOP validation · 检查点 9f10adc

代码 9f10adc 已推送并核对远端。更新未完成释放、拒判恢复、终止步与配对资格的复测步骤。该代码提交未查到 GitHub 推送工作流，测试结果来自本地独立逻辑，Unity 和真机暂缓。
恢复时先核对本地分支和远端，再按 LOCAL_VALIDATION.md 复跑 48 组重新抓握和 20 组本地停止。下一步可检查握持切换与缺测重叠、同一仿真步内来源终止相差 1 ms 及重复结束回调。

## 2026-12-28 00:08:29 北京时间 · Retain the SDK stop timestamp and tolerate an absent model lane on reclose · 检查点 920a677

从 920a677 恢复，已核对两树、基线、远端及上轮失败记录。SDK 自行消费 STOP，旧报告沿用上一指令的时间和序号。25 个末点均错，24 对相差 1 ms 的同一步输入和 24 对包数不同的输入均误配。另有 36 组单路观测缺失会抛出空引用异常。
报告现在记录 SDK 终止标记自身的序号和来源时间。单路缺测时保留该位置为空，不计算三手偏差，另外两路继续记录。面板读取增加空值保护，仅核查源码。独立 C# 125 项通过，含 6 组结果文件复读，25 对正常配对保留，异常配对全部拒绝。Python 共 865 项、20 个子测试通过，Windows 共享锁跳过 1 项，anyio 警告 1 条。仅合成回放、内存及本机回环。Unity 和真机按用户要求暂缓。
恢复先核实本地和远端，再运行 python Tools/BCIMotorLab/run_csharp.py 核对 history stops 行。下一步同步历史末点、缺测和导出口径。

## 2026-12-28 00:10:56 北京时间 · Document exact history STOP evidence and incomplete model feedback · 检查点 eb96b51

代码 eb96b51 已推送并核对远端。记录 25 个终止相位、相差 1 ms 的配对和序号不符的配对，以及 36 组缺测和 6 组导出核验。未查到本次代码推送的工作流。仅独立 C#、Python 和面板源码校对，Unity 和真机继续暂缓。
恢复时核实工作树与远端，根据 LOCAL_VALIDATION.md 的 history stops 输出复跑。下一步可检查末次决策与 STOP 同一步、连续多步缺测和导出前手动停止。

## 2026-12-28 01:12:34 北京时间 · Compare inputs superseded by STOP before pairing assistance trials · 检查点 23767b8

从 23767b8 恢复，核对两树、基线和远端。复现两轮同一 25 ms 步内 STOP 前的输入不同仍误配。指令差异 69 对、时间差异 69 对、分数等字段差异 4 对，修复前均被接受。初版测试用带新分数的心跳被协议正确拒绝，改用合法的无估计 REST 心跳作决策位对照。
文件回放和 SDK 只在正常来源终止后复制末步被压制的输入标识供离线比较，保留先后顺序。停止优先，不回灌控制，不增预测、决策或拒判。修复后 142 对均拒绝，69 对相同输入均正常配对。独立 C# 127 项通过，含释放中再闭合、拒判恢复和末步缺测回归。Python 865 项和 20 个子测试通过，跳过 1 项 Windows 共享锁，anyio 弃用警告 1 条。使用合成数据、内存及本机回环，Unity 和真机按用户要求暂缓。
恢复先核实当前分支、HEAD、工作树和远端。运行 python Tools/BCIMotorLab/run_csharp.py 复查 masked stop 四个计数均为 0，下一步记录可比性范围及导出约束。

## 2026-12-28 01:13:53 北京时间 · Document same-step STOP controls and limits of assistance comparison · 检查点 d732231

代码 d732231 已推送并核对远端，未查到对应 GitHub 推送工作流。记录 69 对匹配对照、142 对不同输入、STOP 优先和复跑方式。末步输入标识仅用于内存中的配对，导出不含未执行决策，也不证明原始信号相同。
恢复先核对工作树与远端，再按 LOCAL_VALIDATION.md 核对 masked stop、history stops 和 reclose。下一步检查多步缺测与手动提前终止下的重复导出。Unity 和真机按用户要求暂缓。

## 2026-12-28 01:35:46 北京时间 · Keep missing model feedback explicit through interrupted exports · 检查点 77662e7

从 77662e7 起核对本地两树、基线、远端及上轮失败记录。84 组 SDK 合成回放叠加连续缺测和提前停止。空数组在计算极差时异常，只传前一或两路时访问越界。修复前 36 组异常。修复后按模型位置保留尾部空值，超出三路的活动帧在更改报告前拒绝。仅处理虚拟模型反馈，未改脑电通道或解码。
新增每路整帧缺测总步数和最长连续步数，跳步打断连续性，STOP 不参与计数。使用完整随机标识区分导出目录。84 组各执行 3 次导出，停止后重复导出的 CSV、JSON、HTML 逐字节一致。独立 C# 129 项通过。Python 865 项及 20 个子测试通过，跳过 1 项 Windows 共享锁，anyio 弃用警告 1 条。Unity 和真机按用户要求暂缓。
恢复先核对工作树和远端，运行 python Tools/BCIMotorLab/run_csharp.py 检查 interrupt exports 行，再补充字段口径和交接记录。

## 2026-12-28 01:38:28 北京时间 · Document model coverage and interrupted export regression · 检查点 8aa36b2

代码 8aa36b2 已推送且远端一致，未查到对应推送工作流。记录三路位置、尾部缺失、25 ms 连续判定和 STOP 的排除条件。84 组提前停止通过，导出前后共 252 份临时报告目录，不上传测试产物。Unity 和真机继续按用户要求暂缓。
恢复核对两树和远端后，按 LOCAL_VALIDATION.md 复跑 interrupt exports、masked stop 和 history stops。下一步检查多次闭合和辅助切换时，整路缺测与仅缺少抓持字段的对照。

## 2026-12-28 02:10:57 北京时间 · Preserve penetration peaks and distinguish grip gaps across assistance rounds · 检查点 27a86af

核对两工作树、远端及基线，从 27a86af 恢复。在两轮 CLOSE/HOLD 抓握中交替缺少整个模型和单个 grip 字段。原先只要抓持标记缺失，仍有数值的代理穿模深度就无法进入峰值，36 组合成试次全部低估。已将深度汇总与抓持判定分离。按模型分开统计整路与抓持缺测，配对时复制两项计数，配对失效即清除。仅影响虚拟反馈评价。
独立 C# 131 项通过。新增 36 组各导出两次，包括 24 组提前停止，另对 12 组完整试次撤销配对再导出。三种文件重复导出内容一致。Python 865 项及 20 个子测试通过，跳过 1 项 Windows 共享锁，anyio 弃用警告 1 条。使用 SDK SIM、离线替身及本机回环。Unity 与真机按用户要求暂缓。
恢复先核对工作树与远端，运行 python Tools/BCIMotorLab/run_csharp.py 校验 coverage rounds 和 interrupt exports。下一步记录缺测计数的分母和适用范围。

## 2026-12-28 02:12:08 北京时间 · Document missing grip coverage and paired export checks · 检查点 beb2388

代码 beb2388 已推送且远端一致，未查到该代码推送的 GitHub 工作流。记录 36 组双轮回放及 84 次临时导出的验证范围。抓持缺测只计模型反馈存在且任务需要抓握物体的帧。整路缺测单列。仅离线仿真数据，Unity 和真机继续按用户要求暂缓。
恢复先核对远端和工作树，按 LOCAL_VALIDATION.md 核对 coverage rounds 及 interrupt exports。下一步可复查缺测跨越动作切换时的首次响应时间和对照重选。

## 2026-12-28 06:10:34 北京时间 · 动作切换前的反馈缺测 · 检查点 ecb968d

执行器恢复后核实两棵工作树、远端及各自基线。指定脑电工作树无本地改动，仍为 ecb968d。在 SDK SIM 中用 504 组切换与停止对照复现旧参照问题。旧版 414 个模型帧过早给出响应，时序不符共 594 个模型帧，两项有重叠。仅当前一仿真步相隔 25 ms 且本模型有观测时，才把该闭合度用于新动作。否则以首个恢复样本建立参照，之后再确认响应。没有改动解码、意图输入或辅助配对。
复测两次，独立 C# 133 项通过。504 组时序、停止及重复导出错误均为 0，另核对边界行 CSV 和 JSON 的实测零与空值。Python 回归通过 865 项和 20 个子测试，跳过 Windows 共享锁 1 项，anyio 弃用警告 1 条。Unity 与真机按用户要求暂缓。
恢复核对分支和远端后运行 python Tools/BCIMotorLab/run_csharp.py，查看 gap response、coverage rounds 和 interrupt exports。下一步复测提交版本并校对时序文档。

## 2026-12-28 06:11:38 北京时间 · 提交后计时与导出复核 · 检查点 9b45f01

已推送并核验代码 9b45f01。独立 C# 提交后复跑 133 项通过。504 组重复导出均一致，覆盖 378 组提前停止。更新 ARCHITECTURE、LOCAL_VALIDATION 和 TEST_REPORT，明确前一帧可用条件与实测零值。Unity 和真机按用户要求暂缓。
恢复时先核对工作树、远端及基线。按本地验证复跑 gap response，下一步可检查源时间未对齐 25 ms 仿真步时的缺测与同一步多指令覆盖。

## 2026-12-28 07:14:10 北京时间 · 指令落在两步之间且漏记首帧 · 检查点 d851f0f

核对两树、基线、远端及上次故障记录。SDK SIM 和外部合成文件在 301 至 324 ms 发起动作，351 ms 到达心跳。旧版 1152 组中，192 组时序偏差、336 组抓握统计偏差，两者可重叠。报告漏记 REJECT 和下一次 CLOSE 后，还会把新 HOLD 归入上一轮。现由已接受的输入保留本次动作的起始时刻，连续 CLOSE 和 HOLD 共用时钟。区分缺测模型、报告漏步及动作前缺口，缺少全程依据的抓握不计成功。未改变解码器、意图来源、标签隔离、协议或文件验收条件。
首轮修复后上述 1152 组错误均为零。加入仅动作前漏步的对照和 CSV、JSON 读回后，1440 组全部通过，包含 720 组提前停止。独立 C# 135 项、Python 865 项和 20 个子测试通过，Windows 共享锁 1 项跳过，anyio 弃用警告 1 条。Unity 和真机按用户要求暂缓。
恢复先核对两树和远端，运行 python Tools/BCIMotorLab/run_csharp.py 查看 off-grid response、gap response 和 interrupt exports。下一步核对提交后复测与导出说明。

## 2026-12-28 07:15:22 北京时间 · 漏步计时与重复导出复核 · 检查点 b01c6c1

已核对远端 b01c6c1，提交后独立 C# 复跑 135 项通过。1440 组的计时、抓握统计、来源记录、重复导出均无差异。补充 ARCHITECTURE、LOCAL_VALIDATION 和 TEST_REPORT。GitHub 未返回该脑电提交的推送工作流，结论来自本地离线验证。Unity 和真机按用户要求暂缓。
恢复先核对工作树、远端及基线，再运行 python Tools/BCIMotorLab/run_csharp.py。下一步可用内存时钟交叉模拟输入延迟和漏记回调，核对实际派发时刻与来源时间对抓握证据的影响。

## 2026-12-28 08:04:32 北京时间 · 延迟派发与连续缺测 · 检查点 dab7e28

启动时两树均干净，已核对基线、远端和上轮记录。用内存队列和合成时钟复现派发前连续漏掉两次报告回调，源时间比派发早 25 至 125 ms 时，10 组完整抓握被漏计。首次测试还把显式缺测误作没有报告回调。核对已有闭合度参照规则后更正测试预期，原版复测时钟偏差为零，仍漏计 10 组。现分开保留动作源时间和首次实际派发步，后续心跳不改变起点。计时仍用源时间，判定是否错过首帧只看实际派发步。
独立 C# 137 项通过。168 组延迟及停止对照全部符合预期，84 组提前停止。CSV、JSON、HTML 每组停止后各导出两次，逐字节一致。原有 1440 组非整步及 504 组缺测对照仍通过。Python 865 项及 20 个子测试通过，Windows 共享锁 1 项跳过，anyio 弃用警告 1 条。仅合成协议输入和离线验证。Unity 和真机按用户要求暂缓。
恢复先检查工作树、远端和基线，运行 python Tools/BCIMotorLab/run_csharp.py 并查找 dispatch gaps。下一步复跑提交版本并记录示例。

## 2026-12-28 08:06:05 北京时间 · 延迟派发复测 · 检查点 beeb977

已推送并核实远端代码 beeb977。提交后独立 C# 137 项通过。168 组派发对照无漏计、误计、时钟或重复导出差异。已更新架构、离线验证和测试报告。GitHub 未返回该脑电提交的推送工作流。Unity 与真机按用户要求暂缓。
恢复先核对两树与远端，运行 python Tools/BCIMotorLab/run_csharp.py。下一步可交叉检查延迟释放与刚好到期的下一次闭合，以及派发当步手动停止后的报告和旧回调。

## 2026-12-28 09:04:42 北京时间 · 延迟张手期间短暂恢复抓持 · 检查点 83b782c

已核对两树、指定基线、远端和上轮故障记录。使用合成指令和内存时钟测试 0、50、100、125 ms 派发延迟，交叉部分张开就再次闭合、第二轮连续缺测、末次释放确认缺失或明确为否，以及四种停止时点。旧版 128 组中有 72 组沿用重新抓持前的释放确认误计成功。现按模型在抓持恢复时撤销旧释放确认。保留单次正常释放及重新确认释放的成绩，未改运动控制、解码或辅助输入。
修复后 128 组误计、对照错误、停止记录和重复导出差异均为 0，包含 96 组提前停止。独立 C# 139 项通过，.NET Standard 2.1 选定逻辑兼容编译通过。Python 865 项及 20 个子测试通过，Windows 共享锁跳过 1 项，anyio 弃用警告 1 条。Unity 和真机按用户要求暂缓。
恢复先核对两树及远端，运行 python Tools/BCIMotorLab/run_csharp.py，检查 release overlap 和 dispatch gaps。下一步复跑提交版本，补充抓持恢复后的评分规则。

## 2026-12-28 09:06:14 北京时间 · 再次抓持与停止时序复核 · 检查点 001bafe

已核实远端 001bafe。提交后离线复跑 139 项通过，128 组释放重叠对照结果符合预期。GitHub 未返回该脑电提交的推送工作流。测试报告和本地验证已注明合成输入及同一步停止的判定。Unity 和真机按用户要求暂缓。
恢复先核对两树与远端，运行 python Tools/BCIMotorLab/run_csharp.py。下一步可检查释放确认、短暂重握与几何无效或掉落同时出现时的分路计分，以及提前停机后的辅助对照清空。

## 2026-12-28 10:10:25 北京时间 · 重握完成时刻和提前停止后的辅助对照

从 347b387 继续。三路轮流在 450 ms 重握时出现几何无效、脱落、二者同时出现、几何缺测或脱落缺测。旧版在 108 组中有 90 组提前记录完成，成功次数没有误增。物体任务现在只在已响应且有新抓持、几何有效和明确未脱落时记录闭合完成。稍后恢复可以取得完成时间，不能补回已失效的整轮成功。
修复后 108 组计时、计分、配对与导出差异均为 0。72 组提前停止覆盖即时停止和两步缺测后停止。独立 C# 141 项、.NET Standard 2.1 选定逻辑编译通过。Python 865 项与 20 个子测试通过，Windows 共享锁跳过 1 项，anyio 弃用警告 1 条。全部为离线合成输入。Unity 和真机按用户要求暂缓。
恢复先核对工作树和远端，运行 python Tools/BCIMotorLab/run_csharp.py，检查 regrip evidence、release overlap 和 dispatch gaps。下一步复测提交版本，记录完成与成功的判定差异。

## 2026-12-28 10:12:01 北京时间 · 重新抓持验证 · 检查点 6d5066e

远端代码 SHA 已核实。提交后独立 C# 复跑 141 项通过。108 组重握和 84 组中断导出的检查均无差异。新增重握使用 SDK SIM，Python 全量回归还读取既有离线夹具。GitHub 未返回本次脑电推送的工作流。Unity 与真机按用户要求暂缓。
恢复先核对两树、远端和本目录测试报告，运行 python Tools/BCIMotorLab/run_csharp.py。下一步可核对缺少分离证据时再次闭合，尤其是两个模型先后恢复反馈、另一模型保持支撑的计时与停止导出。
