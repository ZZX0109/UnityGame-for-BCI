# W02 单次观察与工位复核

限工程人员在批准的 W02 倒奶场景使用。新增开关默认关闭。它会在异常时结束当前虚拟任务，不会发硬件指令。真实使用前须由现场人员核对工作区、设备中止机制和任务安排。一次观察只使用冻结计划中的单次时限、休息和标定条件，不会自动执行 AB/BA，也不能作为评测完成证明。

## 现场准备

1. 先做无设备的检查。Python 3.12 在本目录执行 `python -B -m unittest -v test_station`。另用安装了 .NET 8 的环境设置 `DOTNET_ROOT`，运行 `bash check-session.sh` 核查同一套 C# 时钟、文件、范围、异常与重启逻辑。
2. 在本机打开 [designer.html](designer.html)，勾选「记录桌高与五指指腹半径」。选择倒奶，记录单侧掌宽、臂长、指腹半径、桌面离地高和工作区，单位 mm。工作区只约束**选定侧的手腕中心**。原点是虚拟桌面前缘中心，X 向右、Y 向上、Z 向桌深处。实测桌高和指腹半径用于复核，不会移动桌面或自动修改碰撞体。请先验证实际桌面与虚拟桌面对齐。两只手分开建档，重戴或重新定位需新建配置。旧版配置仍能用于离线计划。
3. 构建号填与该运行版本完全一致的 `Application.version + "-" + Application.buildGUID`，可从该版本既有的手帧记录核实。会话号要在同一应用数据目录唯一。帧龄上限使用 Unity 收到 XR 动态样本后的时长，上限 150 ms，也限制逻辑更新的最大间隔。工作区、时限与阈值须预先评审。桌面端和头显时钟应校准。
4. 将配置另存为 session.json。在批准的私有目录生成计划、运行时配置及其校验文件。输出都用新路径。

```sh
python -B protocol.py --config session.json --out frozen
python -B station.py --config session.json --locked frozen/plan.json --out observation.json
```

只将 `observation.json` 和 `observation.json.sha256` 原样放入播放器 `Application.persistentDataPath/W02/`。不要把任何现场数据放在 Assets、Git 或共享压缩包。摘要只检查传输完整性，无法鉴别身份。现场须核对人、设备、佩戴和批准配置，独立保管冻结文件。程序没有权限确认身体状况或实际物理边界。

## 开启、休息及中止

- 在已绑定双手与桌面的 BareHandContactCheck 场景，打开 Inspector 的 `requireObservation`，桌面可用 `-nlObserveW02`，Android 可在启动 Intent 使用布尔字段 `observeW02`。首次稳定定位后自动尝试加载一次。缺文件、校验失败、旧会话号、构建冲突、过期或休息中均不开局。看到空桌面时看现场日志中的 W02 和 ObservationStatus。请先用测试操作员复核，避免误认成普通自由训练。
- F6 或操作员 UI 调用 `AbortObservation()` 主动中止。应用暂停、失焦、退出、换题、原点变化、重连、手部失追、过期、时钟倒退、帧龄超限、手腕越界和超时均中止。双手都须连续有效，故这个模式比普通练习严格。停止后销毁当前虚拟任务、清除持有，不继续手帧导出。非观察模式原有行为不变。
- 每轮完成或中止后执行休息。再开需要新的配置和会话号，休息结束后按 F5、由操作员界面调用 `RequestObservation()`，或重新启动。没有内置 PICO 物理按键映射。不要将虚拟暂停用作实际设备的急停。
- 本地 W02/session-编号.ndjson 的开始行默认为未完成。休息记录为 W02/rest-until.txt。强制关机、写入中断等可能留下 open 或无效记录，必须停止、保留文件并在获准环境独立核查后由负责人恢复。不得用重新命名或重复原会话绕过。真实中止、重新佩戴与重连需设备复验。

## 本地回放

在同一接触文件中，`w02-desk/1` 包含实际参数、原点、方向、手部记录会话键和本次计划。结束行是 `w02-desk-end/1`。保留原始 contact-check-*.ndjson 和对应 W02 日记。按独立观察明确四种姿势的闭区间帧号，实际缺失的可省略。以下帧号仅作格式示例。

```json
{"neutral":[120,180],"cross":[220,300],"reach":[330,390],"turn":[430,500]}
```

```sh
python -B station.py --config session.json --locked frozen/plan.json --log contact-check-example.ndjson --journal W02/session-71.ndjson --poses poses.json --out station-review.json
```

- 导出手腕和五指尖的同帧追踪与模型端点、可用时的追踪半径、两者位置差、工作区越界与姿势缺项。距离差仅是模型偏差，不能直接解释成实际网格穿入深度。未标注的帧不推断姿势。重复序列、过时样本、缺测、隐藏和越界单列，不把缺失填成零。为保护数据，复核报告只在授权环境保留。
- 程序按记录中的标定期核对旧计划，无需重新设置有效期。起始参数不符、时钟回退、跨版本、跨手部会话或坐标变化会拒绝配对。仅成功标记、零有效帧或缺少对应日记均不会标为完整。即使 complete 为真，它也只表示成功结束、日记匹配且存在有效帧。请继续检查 missingPoses、exclusions 和物体搬运证据。deviceAccepted 始终为假。
- 用 `protocol.py --config 新配置.json --previous 旧配置.json --out redon` 比较重新佩戴前后的尺寸、工作区、桌高与五指半径。用 [双手穿入复核](../GripReview/cross_palm.md) 比较模型显示修正，握持时序仍按 [取放记录](../GripReview/transfer.md) 复核。
