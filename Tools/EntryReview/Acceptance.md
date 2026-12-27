# G17、G18 离线证据核对

在 Tools/EntryReview 目录使用 Python 3.10 或更高版本。验收工具只读取指定的外部证据副本，结果输出到标准输出。不会启动游戏、试听音频、部署或回退文件。请将副本放在仓库之外的本地独立目录中，检查时保持目录内容固定，不要使用活动安装目录。不同审查使用不同目录。

```sh
python3 -B -m unittest -v test_acceptance
python3 -B acceptance.py /path/to/puzzle-review
python3 -B acceptance.py /path/to/release-review
```

每个目录根部放置 UTF-8 编码的 audit.json。source 只能是 fixture 或 export，revision 填对应的 40 位小写提交号。路径只允许当前目录下以正斜线分隔的相对路径。绝对路径、上级跳转、空路径段、硬链接、符号链接和非常规文件均拒绝。测试中的临时文件完全合成。输入和结果均留在获授权环境。

**结果解释**　offline 为 CONSISTENT 表示提供的记录在当前规则下相符。ISSUES 列出失败的步骤、关卡或文件。INCOMPLETE 表示所需副本缺失。格式或路径不合法时退出报错。无论来源如何，device_acceptance 均保留 NOT_TESTED。仍需人工复核现场授权、目标图与原始画面、正式宿主输入上下文及安装操作凭证。

## G17 五关与双输入审查

参见 [test_acceptance.py](test_acceptance.py) 的 puzzle_case。schema 为 puzzle-review/1。先独立核定五关参考表和目标图，再整理各轮实际记录。不可直接由受测程序的 legal 标记生成参考规则。

- reference 含 hanoi、london、luban 三张表。联排五关请显式设置 layout 为 combined，汉诺塔 1–3 关接伦敦塔 4–5 关，按该顺序提交同一渠道的两轮，鲁班锁独立 1–5 关。兼容旧配置的 separate 模式默认每张表独立 1–5 关。每项包含 level、initial、goal、image 文件相对路径和 sha256。程序读取图像字节计算摘要，校验参考文件并与本关记录的 goal_sha256 比较。哈希只能验证文件映射，图像内容与目标状态的对应仍需人工确认。
- 汉诺塔和伦敦塔均按柱保存从底到顶的正整数编号数组，capacities 逐柱指定容量。每次只移动源柱顶端一件。汉诺塔中较大编号表示较大圆盘，不得压住小圆盘。伦敦塔按容量和目标排列检查。实际配置需与目标版本一致。
- 鲁班锁用独立审查后的状态编号和有向边 edges。每条为起点、动作、终点三个字符串。同一状态和动作只能指向一个结果。未定义的动作不能推进。这里核查许可状态转移，不验证几何碰撞，也不替代正式宿主的拆装测试。
- alternate 指定已允许的替代输入 keyboard、host 或 bci，alternate_authorized 必须为 true。runs 中每个游戏各有 mouse 与指定替代渠道的一轮，按 game、input 唯一定位。每轮 levels 按对应表的顺序记录。每关放入 level、goal_sha256 和 steps。
- 每步填写 input、event、before、after、complete。move 使用从 0 起算的 from、to 柱号，锁件则使用 action。非法移动、misclick 都要保持原状态。undo 恢复前一合法状态，reload 在本测试中指恢复已保存状态与撤销记录。若实际宿主的重装定义不同，先核对协议再适配。每关覆盖一次非法移动、一次误点和之后的合法恢复。锁件还需覆盖撤销和重装。失败项以关卡内从 1 开始的步骤序号列出。

## G18 七入口与回退核对

参见 [test_acceptance.py](test_acceptance.py) 的 release_case。schema 为 release-review/1。准备四个平行目录，均为现场保留的只读快照，确保文件清单覆盖范围完全相同。

| 目录 | 内容 | 核查 |
|---|---|---|
| baseline | 原安装副本 | 恢复参照 |
| candidate | 已展开的候选文件树 | 相对基线列出差异 |
| installed | 隔离测试安装后的副本 | 与候选文件树对照 |
| restored | 现场回退后的副本 | 与原安装文件树对照 |

按相对文件名和 SHA-256 比对新增、移除和内容改变的文件。空目录、权限、服务、注册表和运行时生成的外部文件不在比较范围内。不得将缺失或改变的文件视为回退成功。

events 按严格递增的整数毫秒 ms 排列。首项 install，末项 rollback。七入口沿用 entry.py 中的 pointer、rhythm、traffic、hanoi、claw、luban、sokoban，伦敦塔按汉诺塔入口内的子任务单独审查。每个入口的 game 对应完整的 load、pause、resume、stop、exit 顺序，入口不可重叠。每一步需有 ok，加载时还需 dependencies，鲁班锁加载记录另需 graphics 和 audio。这些字段来自现场确认，缺项不视为通过。G17、G03、G04、G12、G16 的正式验收与隔离环境恢复确认依旧待执行。
