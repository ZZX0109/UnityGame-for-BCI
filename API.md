# Neuralife Local SDK · API 1.0.0

`Neuralife.Sdk` 是独立的 C# 程序集和命名空间。构建 `sdk04-1.0.0` 使用 `neuralife/1`。先按[一页接入指南](Package/README.md)安装、跑场景。完整接口在 [Protocol.cs](Package/Runtime/Protocol.cs)。默认环境是一个 Unity 主线程和可选的本机 Python 客户端。

## 会话与调用顺序

1. 创建 `ILocalLab sdk = new LocalLab()`。在 `Received` 上注册回调，调用 `sdk.Start("trial-1")`。重复启动返回 `already_started`。标识符非空，最长 96 个字符，允许字母、数字和 `._-:/+`。不用姓名或病历号。
2. 选择仿真或回放之一。观测可与任一方式并存。回放需在每个 Update 调用 `Advance()`。所有字符串返回值中，空串表示成功，其他值由调用方记录。失败帧不会更新最近成功的值或发出成功事件。
3. 正常结束调用 `Stop()`，掉线调用 `Disconnect()`，二者都撤销当前动作、队列、时钟和观测。宿主需检测底层断连并主动通知 SDK。重新开始后重建适配器和时间锚点，旧会话的请求被拒绝。场景释放时解除订阅。

| 方法或事件 | 结果和约束 |
| --- | --- |
| `Capabilities()` | 任何时刻可查。每项含 device、operations、hardwareWrite、observed。全部 hardwareWrite 为 false。observed 仅表示本次会话有该类观测，不能证明设备在线。 |
| `ReadState()` | 返回副本。phase 为 ready、simulation、replay 或 stopped。observations 是按流保留的最后有效帧，intent 是最后仿真或回放意图，simulatedClosed 仅表示软件闭合。停止后 intent 和闭合值缺失。error 表示会话终止原因，单次入参拒绝从方法返回值读取。 |
| `Read(device, hand, out frame)` | 只查观测。缺测返回 missing_device 和 null，已停止返回 stopped。手套输入与执行反馈并存时选接收时间最新的一项，要精确选择请在 observations 中按 layer 筛选。快照无后台过期计时，使用方须查看采样时间和宿主连接状态。 |
| `NewFrame(seq, hand)` | 创建会话头。未开始或时钟无效时抛出 InvalidOperationException。用 Adapters.Original 添加原始来源与时钟，再用对应的设备方法建立观测。 |
| `Observe(frame)` | 只接受 readOnly 观测，验证后存储并广播。不会修改意图、发指令、分配物权或计分。 |
| `Submit(Simulation(seq, hand, command))` | 仅允许 virtualHand 的 simulated、preset、assisted=false 仿真意图。每个会话仅一个意图流和一只手。CLOSE、HOLD 为闭合，REST、OPEN、REJECT 为非闭合。HOLD 需要已有闭合。STOP 清空后广播末事件。 |
| `LoadReplay(csv, hand)` | 全量校验，任何一行错误均拒绝整段。与仿真互斥。Advance 顺序发出所有已到期行。切换前调用 Stop 并重新 Start。 |
| `Received += handler` | 同步发送独立副本。回调异常由 LocalLab.SubscriberErrors 累计，其他订阅者仍可接收。回调期间提交、加载、推进或重新启动返回 busy。可在回调中停止并撤销后续动作。主动 Stop 可重复，不合成 STOP 命令，不清除订阅。 |

## 帧协议

使用 `Wire.Encode(frame)` 和 `Wire.Decode<Frame>(json)`，JSON 为 UTF-8。解码输入上限 262144 字节。缺少必需字段会触发反序列化异常，解码成功仍需通过 Submit 或 Observe 校验。可选值未提供时省略，明确的 false 和 0 保留。参见[仿真](Examples/simulation.json)、[手套](Examples/glove.json)、[实测回放响应](Evidence/release-python.json)。静态样例使用占位会话，禁止拿旧报文直接重发。

| 字段 | 约定 |
| --- | --- |
| schemaVersion、sessionId、trialId、seq | 必填。会话标识由 Start 随机生成。seq 为非负 Int64，每个流严格递增，普通帧允许跳号。观测按 device、hand 和 layer 分流，双手抓握协调器共用一条流。回放另要求从 0 连续。 |
| device、deviceVersion、buildVersion、layer、hand | 必填。设备版本由宿主提供，SDK 构建可用 Wire.Build。手侧为 left、right 或适用场合的 none。input、execution、grasp 为只读，intent 为仿真或回放。无评分写入接口。 |
| source、mode、nature、assisted | 前三项必填。来源 simulated / history / live，工作模式 readOnly / simulation / replay，数值性质 measured / estimated / preset。assisted 为可选布尔值，缺失表示未知。模拟数据不能标为测量。 |
| clockId、sampleTime、decisionTime、receivedTime | 前两项必填。单调会话秒，起点是 Start，默认使用 Stopwatch。sampleTime 非递减，不超前，入站年龄最多 250 ms。可选 decisionTime 位于采样与接收之间。receivedTime 由 SDK 接受后写入，外部不可填。 |
| rawClock、rawTime、rawUnit、rawSeq、epoch、rawReceived | 设备观测必须有原始时钟、时间和单位 s / ms / us。有源序号时严格递增，原始时间不得回退。无源序号时原始时间严格递增。epoch 为来源校准代次，rawReceived 保存手套原始接收秒。来源、时基、设备版本、性质、代次变化需新会话。 |
| validity、error、units | 必填。成功为 valid、空串和约定单位。无效观测在入口拒绝。诊断应记录调用返回码、匿名会话头及构建号，避免收集原始生理数据。 |
| channels、values、space、profile | 向量必须提供有序通道名、有限数值和坐标系。profile 按设备表示观测方式、反馈种类、事件类型或录制来源。其余按需使用 command、task、objectId、hasOwner、classId、mirrored 和 headTracked。 |

`Adapters.ToSessionSeconds(raw, unit, rawAnchor, sessionAnchor)` 使用同一时刻的两个已知锚点。换算为 `sessionAnchor + (raw - rawAnchor) × 单位秒数`。缺少可信时间映射时保留数据待离线处理。不要直接把接收时间当成采样时间。非法映射抛出 ArgumentException。会话时钟倒退或非有限时清空会话。

## 只读对接

[HostBindings.cs](Examples/HostBindings.cs) 放在原宿主有权限引用相应程序集的目录，引用 Neuralife.Sdk，只定义所需的条件符号。空工程无需此文件。每个源建立一个绑定，传入已启动的 LocalLab、来源、原始时钟名、原始秒锚点和会话秒锚点。绑定固定当前会话，切换后返回 old_session。宿主管理设备、授权、连接和时间校准。

| 上游和接入符号 | 投影与边界 |
| --- | --- |
| `IGloveDataSource.TryReadFrame`，SDK04_GLOVE | 调用 Poll。检查连接、手侧、Sane、Role 和五指掩码 31。拇指起依次 thumb、index、middle、ring、little，空间 anatomical，输入 normalized ∈ [0,1]，保留镜像、代次、序号和来源。Assisted 单列，原数值性质取 Origin。 |
| `GazeFrame`，SDK04_GAZE | ObserveGaze 读取 Time、Ray、Source 和跟踪质量。空间 unity-world，originX/Y/Z 为米，dirX/Y/Z 无量纲，方向向量模长平方与 1 之差最多 0.01。手侧 none。OpenXREye 为测量，HeadDirection 为推算，SimulatedMouse 为预设。Head pose、InputTime 和原始轨迹仍由宿主管理。 |
| `IntentPacket`，SDK04_EEG | ObserveEeg 检查 ValidateSchema 和 EEG 标签。MI / ME / MA / AO 保留 classId、校准代次和解码器版本，仅投影 decoder 空间的 confidence，单位 probability ∈ [0,1]。不读取原始信号，不将解码观测自动提交为动作。 |
| `BimanualGraspCoordinator.TransitionEmitted`，SDK04_GRASP | Subscribe 返回退订委托。保留转移序号、objectId、hasOwner 和持有手。无持有者为 none。支持 GraspAcquired、GraspMaintained、GraspReleased、GraspCancelled、HandoverPending、HandoverCompleted、HandoverAborted。 |
| `Tools/R2/feedback.py` 已解码行，默认可用 | Feedback 只接收确认独立的接收侧数据。调用方验证设备身份和来源，提供同一 clock、rx 秒、seq、unit、measured 和 kind。拒绝回送、目标值冒充的非独立反馈及混用时钟。FIXTURE 为预设，MEASURED 要求测量，CANDIDATE 需明确性质。手套执行层为 bend01。RH5 为 rh5-absolute 空间的 13 个 deg 值。无总线、设备驱动或运动指令。 |

RH5 逻辑通道顺序为 `littleMcp, ringMcp, middleMcp, middleSpread, indexMcp, indexSpread, littlePip, ringPip, middlePip, indexPip, thumbSpread, thumbMcp, thumbDip`。范围按已有离线解码器的候选限制检查，见 [Adapters.cs](Package/Runtime/Adapters.cs)。实际设备方向、通道及独立性仍需真机核对。SDK 无法从一组数字推断真实来源。

## 历史录制与本机 Python

支持 [R2_INTENT 子集](Examples/intent.csv)。首行依次是 R2_INTENT、任务号 0–4 和 SIM / FAULT / CUE / PRED。后续是 `seq,毫秒偏移,命令`，首行为 `0,0,REST`，最后且仅最后为 STOP。行间隔 1–200 ms，总时长至多 600000 ms，不允许内部空行。C# 限 128000 字符，Python 限 128000 UTF-8 字节。回放保留 rawTime 和 rawSeq，source 固定 history。PRED 标为 estimated，其余为 preset。调度中断超过 250 ms 时以 replay_gap 撤销，不能借重连继续旧队列。

1. Unity 创建 `LocalExchange`，每帧 Pump，释放时 Dispose。场景按钮 **Receive Python** 生成新的本机私有子目录。其中 ready.json 包含 header、capabilities、timeoutSeconds。
2. Python 在 30 秒内原样回传 header 和 csv **内容**。通过独占 client.lock 和临时文件原子改名发布 request.json。每个目录只接收一次。客户端超时后请停止旧会话，创建新目录。
3. 读取 response.json 的 schemaVersion、error、events、simulatedClosed、state。末条 STOP 对应 null，代表会话已清空。文件接口只提供本地回放，其他操作使用 C#。无端口、无远程认证，使用受控本机目录。结束后按本地留存要求清理交换文件。

```python
from pathlib import Path
from Examples.replay import replay

def send_recording(folder):
    csv = Path("Examples/intent.csv").read_text(encoding="utf-8")
    reply = replay(folder, csv, timeout=35)
    return [event["command"] for event in reply["events"]], reply["state"]
```

常用错误包括 bad_version、old_session、wrong_clock、bad_seq、bad_time、expired、bad_decision、reserved_time、bad_origin_order、restart_required、invalid_sample、wrong_units、bad_channels、out_of_range、simulation_only 和 replay_active。文件通道还可能返回 bad_json、wrong_ticket、bad_size、file_unavailable 或 cancelled。拒绝时保留调用结果，不重发旧帧。
