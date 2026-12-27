# 自动化验证记录

云端 Linux，2026-12-26 UTC。基线 `715605452859f6e0b42edceff029552aadd85297`。Python 回归对应 `a15d6be` 的 Python 源码。当天的纯 C# 测试和兼容编译对应 `8911cc7` 的运行时代码。工程使用 Unity 2022.3.62f3c1，云端无该 Editor。

## 2026-12-27 13:48 北京时间离线复查

代码 `df13b520c73af66c90dd5d6854b554a191484387`。从 `680eb5b` 恢复。首轮 61 项中 25 项失败，其中 5 项未能拒绝布尔序号，20 项因字段类型错误抛出未预期异常。已更正分片读取顺序并扩充边界条件。

| 范围 | 离线结果 |
| --- | --- |
| 结构与质量同现 | 21 种结构变体 × 2 种采样异常 × 2 种采样率，共 84 例均拒绝。先前合法的决策与心跳保持，拒绝片不发出 STOP，不以截短前缀计分 |
| 顺序与输出 | 4 例合法分片在首个无效点停止，不读取后续截断行。起点偏移优先于数组转换错误 4 例，非法首片不创建会话 6 例，命令行不写出错误文件 1 例。合计 99 项 |
| 回归 | 实验台 193 项通过，计入 `python Tools/BCIMotorLab/regression.py --urdf /workspace/scratch/right.urdf`。常规 248 项及旧脚本 14、20、33、32、12、2 项，共 361 项通过。另有 20 个子测试、1 项 Windows 共享锁跳过和 1 条 anyio 弃用警告。历史打包用临时替身 |
| 兼容性 | `python Tools/BCIMotorLab/run_csharp.py` 79 项独立检查通过，含本机模拟回环。原 36 秒演示离线评价 JSON 逐字段一致 |

仅使用合成数据及随机生成的 61 路记录格式样本。未执行 Unity 或真机测试。GitHub 未返回该代码提交的工作流记录。

## 2026-12-27 13:33 北京时间离线复查

代码 `89e0d5c1773696b77b7312cac361ae2aa466d956`。从 `0df7c10` 恢复。两种采样率的非整块末窗刚好恒值一秒时，修复前均误报 `end`。修复解码器后旧 C# 又报 `invalid_stop`。现解码、离线评价与独立 C# 均保留 `flat_channel` 和原始采样时间。

| 范围 | 实测结果 |
| --- | --- |
| 分片对照 | 87 种尾长 × 4 种状态 × 3 种切分，共 1044 条合成流。逐包核对决策、心跳、波形、频谱和 STOP。整秒恒值、差一点才够一秒、末点无效、中途 NaN 四种结果均符合预期。无额外决策 |
| Python | `python -m pytest -q Tools/BCIMotorLab` 94 项计入完整回归。`python Tools/BCIMotorLab/regression.py --urdf /workspace/scratch/right.urdf` 常规 149 项及旧脚本 14、20、33、32、12、2 项，共 262 项通过，另有 20 个子测试。Windows 文件锁跳过 1 项，anyio 弃用警告 1 条。历史打包使用临时测试替身 |
| 独立 C# | `python Tools/BCIMotorLab/run_csharp.py` 79 项通过，含本机模拟回环。新增 8 次文件回放，按 25 ms 推进，检查源时钟、状态、无残留预测、融合关闭和停止锁定 |
| 原示例 | 36 秒合成演示的评价 JSON 逐字段一致，176 次决策，157 次接受，19 次拒判 |

使用 32 路合成信号与随机生成的 61 路测试数据，不衡量真实解码性能。没有启动 Unity 或连接设备。GitHub 未返回该代码提交的工作流记录。

## 2026-12-27 13:17 北京时间离线复查

代码 `40862573dcc96213809fba72725c22edc0c6f13b`。从 `1a55c6f` 恢复。修复前 250 Hz 和 512 Hz 两个专项均失败，解码器在最后一秒刚好成为恒值时仍输出正常到期。更正 Python 后，旧 C# 读取该文件报 `invalid_stop`。两端均已修复。

| 范围 | 实测结果 |
| --- | --- |
| 时限碰撞 | 两种采样率各 3 条完整 600 秒离线随机输入。末点无效与整秒恒值同时发生时为 invalid_signal，只有恒值为 flat_channel，两者质量均为 lost。清洁输入为 duration、ok。未读取时限后的块。末包没有分数、预测与新决策 |
| Python | `python -m pytest -q Tools/BCIMotorLab` 92 项通过，包含在完整回归中。`python Tools/BCIMotorLab/regression.py --urdf /workspace/scratch/right.urdf` 常规 147 项及旧脚本 14、20、33、32、12、2 项，共 260 项通过，另计 20 个子测试。Windows 文件锁跳过 1 项，anyio 弃用警告 1 条。历史打包使用临时测试替身 |
| 独立 C# | `python Tools/BCIMotorLab/run_csharp.py` 71 项通过。SDK 预检、每 25 ms 会话推进和报告保留 lost 与 flat_channel。验证时限前最后可用采样 599996 和 599998 ms、到期原因冲突及停止后锁定。含本机模拟回环 |
| 原示例 | `python -m Tools.BCIMotorLab.evaluate --demo` 输出与之前的 36 秒合成示例逐字段一致。176 次决策，157 接受、19 拒判 |

使用合成域分类器和随机训练的 61 路 tangent 测试夹具，不评价受试者表现。未运行 Unity 或真机。GitHub 未返回该代码提交的工作流记录。

## 2026-12-27 13:03 北京时间离线复查

代码 `2579dc7b8f9ea110916af81b1192a6e9115ed1a5`。从 `905c0e4` 恢复。512 Hz 第 96 点对应 187.5 ms，解码器按绝对时间输出 188 ms。旧 Python 与 C# 校验按相对块时长取整，只接受 187 ms。正常结束与信号丢失均可复现。初版测试将前后各 1 ms 都视为非法，检查发现相邻样本可能正好落在其中一个时间点，已将反例限定为半毫秒时相反的舍入结果。两端在修复前都拒绝了正确的 188 ms。

| 范围 | 本轮结果 |
| --- | --- |
| 记录格式时钟 | 生成 1 至 192 点的随机 61 路输入，按 37 点分片，分别在末点结束或标记无效。384 份预热短流均通过 Python 与 C# 校验。以有理数结果核对原始时钟，6 份错误舍入均被拒绝。只有初始包的流不能在 1 ms 正常结束 |
| 分类后的心跳 | 以随机训练夹具运行 M1 和 tangent。2188 ms 正常结束和异常终止均保留 2000 ms 首个决策，2125 ms 心跳分数被改动后均拒绝。校验缺少通道、点数错误、非数值、无穷值和负谱功率 |
| `python -m pytest -q Tools/BCIMotorLab` | 90 项通过，已计入下行总数 |
| `python Tools/BCIMotorLab/regression.py --urdf /workspace/scratch/right.urdf` | 常规 145 项和旧脚本 14、20、33、32、12、2 项，共 258 项通过。另有 20 个子测试、1 项 Windows 文件锁跳过、1 条 anyio 弃用警告。历史打包使用临时替身 |
| `python Tools/BCIMotorLab/run_csharp.py` | 53 项独立检查通过，包含 SDK 文件读取、停止锁定、模拟本机回环。384 份文件合为一项检查 |
| `python -m Tools.BCIMotorLab.evaluate --demo` | 与上轮 JSON 内容逐项相同。176 次独立决策，157 次接受、19 次拒判，36001 ms 正常结束 |

仅离线规则与合成输入，未加载受限模型，未启动 Unity，未连接设备。结果不代表受试者准确率、真实时延或 Unity 物理效果。GitHub 未返回代码提交的工作流记录。

## 2026-12-27 12:23 北京时间离线复查

本轮代码 `e093a2612e75ea15b2541c8849d7ffdde8300edc`。Python 新增首批用例初跑 29 项失败、1 项通过，包含终止摘要缺失、重复字段与错误心跳未拒绝。独立 C# 先复现第一个心跳中能注入非空分数，随后复现末帧丢失的两轮仍能配对。修复后结果如下。

| 命令或范围 | 实际结果 |
| --- | --- |
| `python -m pytest -q Tools/BCIMotorLab` | 82 项通过，包含在常规回归内。覆盖预热、分数漂移、重复 JSON 字段、短块、时限、截断、信号丢失与外部简略心跳 |
| `python Tools/BCIMotorLab/regression.py --urdf /workspace/scratch/right.urdf` | 常规 137 项通过，20 个子测试另列。旧脚本分别通过 14、20、33、32、12、2 项。合计 250 项通过，1 项 Windows 文件锁跳过，0 失败，1 条 anyio 弃用警告 |
| `python Tools/BCIMotorLab/run_csharp.py` | 49 项独立检查通过。包含 Python 输出转 SDK、错误末包、重复命令、停止锁定、简略心跳、末帧失效不配对和本机模拟回环 |
| `python -m Tools.BCIMotorLab.evaluate --demo` 加新输出路径 | 与上轮合成样例对比，原字段全部相同。新增 ended、36001 ms、ok 的终止摘要 |

本轮仅离线验证代码。未运行 Unity，未连接设备。不得据此推断真实信号准确率或物理延迟。

## 2026-12-27 12:14 北京时间离线复查

远端代码 `f5f47075a04bdf1cb51e4c3c63d7c045d4075b16`，与本地测试提交 `c27f536` 的文件树完全一致。基线未变。原实现接受改名并截短的同一合成流，校准误用了 126 次评价决策。5 项新增测试在修复前失败，修复后全部通过。另加命令行输入、失败不写文件与旧两列 CSV 兼容测试。

| 检查 | 本次结果 |
| --- | --- |
| `python -m pytest -q Tools/BCIMotorLab` | 49 通过，已计入常规套件 |
| `regression.py --urdf /workspace/scratch/right.urdf` | 常规 104 通过，20 个子测试另列，1 条 anyio 弃用警告。旧脚本 14、20、33、32、12、2 通过。合计 217 通过，1 个 Windows 文件锁用例跳过，0 失败 |
| `run_csharp.py` | 34 项独立逻辑检查通过 |
| 会话与标签 | 改名截短和错位拷贝均拒绝。176 个决策中明确标注 3 个，其余 173 个不参与对错评价，预览与去掉标签时相同。校准表标记到 20000 毫秒时只有 95 个有效拟合点 |
| 合成示例 | 与上次 36 秒合成输出逐字段比对，仅增加未标注数量与标签覆盖率。仍有 176 个决策，157 个接受、19 个拒判、4 个预览 |

使用合成决策和本地旧测试输入。没有执行 Unity。真机用户暂缓。当前重复片段规则无法证明训练、校准、评价来自独立受试者。

## 2026-12-27 离线复查

北京时间 11:39，代码 `6443b3489e2f700366655f1bb4db9c2cc588f6fc`。专项 pytest 43 项通过，已包含在下列常规测试内。原分类器与执行端保持不变。

| 范围 | 结果 |
| --- | --- |
| regression.py 常规 pytest | 98 项通过，另有 20 个子测试和 1 条 anyio 弃用警告 |
| 适应、搬运、序列、灵巧、严格和历史包脚本 | 14、20、33、32、12、2 项通过，历史包的 Windows 锁文件用例跳过。临时历史包仍是 test_only。右手 URDF 使用原校验值对应的工程外副本 |
| 合计 | 211 项通过，1 项跳过，0 失败。子测试另列 |
| run_csharp.py | 34 项独立逻辑检查通过，含进程内本机环回测试 |
| 合成示例 | 解码训练使用 1000 至 1011，校准种子 43，评价种子 42。36 秒合成评价流有 176 次独立决策。五个阈值依次接受 169、157、143、137、112 次。原阈值拒判 19 次，模拟眼动产生 4 次预览 |

复现并修复断流 STOP 携带旧 REST 分数的问题，测试覆盖恒值通道、原始决策与标签隔离、改写标签、重复校准流、旧凝视、时间倒退与目标切换。上述数量不代表受试者识别表现，未运行 Unity。全部真机项目由用户暂缓。

## 2026-12-26 执行结果

| 入口 | 通过 | 跳过 | 说明 |
| --- | ---: | ---: | --- |
| pytest 常规与 BCI 套件 | 78 | 0 | 55 个旧用例，23 个新用例。另有 20 个子测试通过，未重复计入 |
| test_adaptive.py | 14 | 0 | 临时解压 EvidenceR6/recordings.zip |
| test_carry.py | 20 | 0 | EvidenceR3/motion.csv |
| test_sequence.py | 33 | 0 | EvidenceR6/sequence.csv |
| test_dexterity.py | 32 | 0 | EvidenceR6/dexterity.csv |
| test_strict.py | 12 | 0 | EvidenceR2/ab.csv 加校验过的原版 right.urdf |
| test_stage_sdk_history.py | 2 | 1 | 临时打包替身。test_locked 需要 Windows 文件共享语义 |
| **Python 总计** | **191** | **1** | 最终运行零失败 |
| .NET 独立逻辑 | **34** | 0 | 32 项基础与 2 项辅助配对 |
| Unity EditMode | 未执行 | — | 新增 MotorGateTests 源码 |
| Unity PlayMode | 未执行 | — | 新增 MotorLabPlay 源码 |

工具版本为 Python 3.12.14、pytest 9.2.0、NumPy 2.5.5、SciPy 1.18.1、scikit-learn 1.8.0、MNE 1.13.2、pyedflib 0.1.42 和 .NET SDK 8.0.428。pytest 的 anyio 插件产生一条 CallSpec2 弃用警告。

### 可复现步骤

见 [LOCAL_VALIDATION](LOCAL_VALIDATION.md)。直接全库 pytest 会绕开旧脚本的命令行夹具设置。最初的基线收集出现 91 个设置错误、14 项失败，原因是 file、fixture、SOURCE 未赋值。最终使用 `python Tools/BCIMotorLab/regression.py --urdf <已验证的右手URDF>` 运行常规 pytest 及每个依赖参数的旧脚本。严格测试的 URDF 从原 fetch_model.py 固定的公开版本获取，在工程外核对 SHA-256 为 `26b8f5f1584bd626fee00d7420880f00a8348532b0c3278559d8ce61a2096805`，未随代码上传。

历史对账目录在云端缺失。回归入口构建 test_only 的临时打包输入，Unity 入口明确拒绝这类包。夹具曾在最后一次 REST 之后错误追加 OPEN，原时间线校验成功拦截。修正测试输入后复跑通过。没有使用真实人员的 GDF、历史对账结果或在线设备。

### 验证范围

- 使用临时构造的 GDF 2.10、EDF 文件及 CSV、NPZ、JSONL 执行真实解析。用随机信号跑 R01–06 训练接口，改写评估文件全部动作注释，输出保持一致。检验通道顺序、单位码、重复文件、无效采样、断流时刻和采样时钟。
- 在隔离夹具上执行 M1 及 tangent 的拟合和预测，对比批量与流式窗口的类别和分数，扰动后续样本验证前缀不变。模拟域另测不同分块产生相同输出。无真实分类准确率或临床推论。
- `python Tools/BCIMotorLab/run_csharp.py` 从已提交的 SDK 包解出 C# 源码，编译 MotorProtocol、MotorSession、SdkHistory、MotorReport 和 LogicTests。Unity JSON 解析以会抛错的接口替身隔离，未调用。验证生成的合成 JSONL 经 Wire 读取、SDK 模拟时间线、缺包、重复、乱序、错误手侧、错误动作、旧会话、手动接管、超时和本机 UDP STOP 优先。用构造的反馈检查计时、拒判去重、独立掉落、缺测、辅助配对与三种文件读回。
- 另用 C# 9、UnityEngine.Modules 2021.3.33 参考库及 NUnit 3.13.3 对选定 HandSyncLab 源码和新增测试做兼容编译。最终零错误、零警告。临时工程使用 HandInputRouter 空类型、EditorUtility、EditorSceneManager 和 TestTools 的签名替身，且只在临时副本中将旧版库缺少的 Mesh.bindposeCount 换为 bindposes.Length。未编译完整 Unity 工程，未运行 Unity 生命周期、真实相机、接触或界面。
- 复跑文档合成 20 秒和外部三报文示例，检查序号与 STOP。合成输出 202 包、96 个决策、191 段频谱。这些数字只反映输入时长与协议节拍。

本地仍需验收真实 R09/R10 双轮包、原始 EEG、Editor 测试、Player 构建和性能。测试替身及早期分支报告不可当作本轮真实实验结果。
