# 鹅湾收纳社 · Unity 独立实验

**早餐配单**　打开 `Assets/GooseCove/Generated/Breakfast.unity`，或选择 **Tools → Goose Cove → Create Breakfast Scene**，再按 Play。详见[操作卡、规则与构建](Breakfast.md)。经典场景仍可独立运行。

基线为 `r3/b-wrist-1710` 的 `4b69a062`。目标 Unity 2022.3.62f3c1，沿用现有内置渲染管线、XR Hands 1.4.3、XR Management 4.4.1 和旧输入兼容模式。第二阶段从 `bf76770` 继续，主程序位于 `Assets/GooseCove`，分析在 `Tools/GooseCove`。BareHandFreedom 程序集增加独立球体适配器、EditMode 测试及几何专用构造函数。原训练场景、包清单、全局设置和持有逻辑保持原状。

## 本地开玩

1. 在完整检出的 Unity 工程中选择 **Tools → Goose Cove → Create Playable Scene**。按提示保存当前场景。新场景保存在 Assets/GooseCove 下，重名时自动生成新文件名。也可以在独立空场景创建单位缩放、零旋转的空根节点并挂载 GooseTable。
2. 在 Inspector 选择初始输入、鹅大小、间距、坐姿前伸距离和桌面高度。固定种子用于同布局复测，0 每轮重新打乱。按 Play 后生成桌面。默认鼠标点选，启用 XR 时可自动切到手柄射线。存在外部相机时务必绑定 Rig Camera 和 Tracking Origin，避免重复相机。
3. 点同款三只即可消除，无需相邻。七格满时可撤回尚未消除的最后一只。默认经典模式有六种各三只，清空后通关。一次只允许持有一只，可以指定训练手。提示优先凑齐已有两只的组。六种各占一格时先撤回。
4. U 撤回，H 提示，R 重开，M 循环鼠标、手柄和捏取练习，C 重新定位。桌上按钮为 UNDO / HINT / NEW / MODE / CENTER。手柄用扳机上升沿。没有手柄时将头向准星对准按钮，在目标之外捏合。头向仅用于按钮。切模式会结束本轮，进入新记录。
5. 独立场景不会自动加入项目 Build Settings。导出头显安装包时用测试副本选该场景，沿用已配好的 XR Loader 和权限。核查 XR 手追踪、控制器指向及实际桌高。与正式训练包使用不同的测试安装标识，避免覆盖。

| 入口 | 规则和限制 |
|---|---|
| Mouse | 左键点中鹅的主体球体才计入托盘。帽饰和尾翅没有判定体。 |
| ControllerRay | 读取 XR 控制器位置、旋转、追踪状态与扳机边沿。射线仅用于选择。 |
| PinchPractice | XR Hands 的 Dynamic 输入。指尖先分开至 45 mm，再在主体球体附近捏到 22 mm 以内，允许 8 mm 练习容差。捏持中点移动带动玩具，张开释放。此辅助练习只反映手势与任务表现。 |
| ExternalHold | 勾选 Use W02 时由内置桥接器读取实时 XR Hands，复用原 W02 接触与所有权算法。关闭时供已有的自定义持有源接入。 |

捏取及外部搬运都先在托盘外抬高物体，再以持续持有进入篮区，最后在篮内主动松手。默认升高 25 mm 仅供游戏。用主体球体底部相对起始高度计量，保持直立。检查篮区时使用物体中心。改模式、失追、支持丢失、超时、位置无效或提前松手都会取消并返回原位。已入篮的模型缩小展示，处于收纳状态的物体不再参与抓取。练习辅助、点选和外部抓取分开看。

## 练习和无辅助评测

GooseTable 的 Purpose 默认为 Practice。每次开局固定本局设置，修改 Inspector 后用 NEW 开新局。桌面标记 PRAC 或 TEST。

- **Practice** 保留提示、撤销和自动返回。Near Retry 单独控制是否把掉落的目标移近。捏取练习仅由内置 XR Hands 适配器写入，外部脚本的公开持有接口只在未绑定 W02 的 ExternalHold 下接收数据。
- **Assessment** 要求 Policy 设为 Fixed，Side 选择 Left 或 Right，输入选择 ControllerRay 或 ExternalHold。测 W02 裸手时需额外勾选 Use W02。无效组合阻止开局。MODE 只在两种入口间切换，切换后另起一局。未勾选 Use W02 的 ExternalHold 须另接自己的输入源。
- TEST 隐藏提示和撤销按钮，也拒绝快捷键和内部辅助调用。不显示抓持步骤或进篮变色，不调整难度，不移动出生格。桌上的固定落点仍标出任务区域。失败后自动回原位，旧票据不得补分。托盘装满且无法消除时以 `tray_full` 结束，最后一格能消除则正常继续。
- TEST 中失焦、暂停、禁用或已有操作后重新定位会结束本局，恢复后用 NEW 重开。单次失追会撤销本次搬运并要求新票据，保留失追记录。请在本地核对焦点恢复、按键、实际头显视野内的文字和手侧。

## 三档训练和单侧设置

在 Inspector 设置 Policy、First Level、Side 和可达范围，然后进入 Play。经典模式保留初版 18 只布局，不应用训练范围。训练时选 Fixed 固定复测或 Adaptive 自适应，两者都使用下列关卡。每级只启用对应数量的模型，七格托盘、撤销和同款三只消除规则保持一致。

| Level | 布局 | 训练目标 |
|---|---|---|
| 1 | 3 列 × 2 行，2 组 | 桌面短距离取放 |
| 2 | 4 列 × 3 行，4 组 | 增加侧向和远近变化，每排升高 12 mm |
| 3 | 6 列 × 3 行，6 组 | 更宽取放范围，每排升高 24 mm |

- Side 为 Left 或 Right 时，整组目标和落篮区向指定侧偏 40 mm，另一只手不能选中或取得物体。鼠标无法证明侧别，单侧模式下请用 MODE 切换到手柄或手追踪。Either 才允许任意侧操作。使用头向菜单不计物体移动。
- 以定位时双眼下方桌面上的点为参考，身体正前方向量水平投影为纵向。Lateral Limit 是左右各自上限，Near / Far Limit 是近远距离，Height Limit 为桌面以上高度，均以米为单位。约束对象为玩具主体球心。开始时检查所有目标、抬升余量和落篮中心附近的区域。超范围会隐藏目标并记录 `setup_blocked`，途中超范围会取消并送回。左/右单侧操作与双侧需各自复测。边界只能限制游戏任务，不保证人体姿态安全，不能代替实际测量。
- Adaptive 只在 NEW 或 R 时调整一档。无中断、提示和撤销完成后尝试升级，超过设定范围时保留原级并记录 `level_capped`。至少尝试 3 次且中断达三分之一，或提示与撤销合计至少 3 次时降级。已记录的持有期间失追、超时、暂停和输入异常会冻结本轮调整。门槛为游戏示例，不能解释为个体功能分级。关卡和范围不在搬运中变更。
- 进度板显示关卡、手侧、组数与输入。抬起后看浅绿色落点，入篮时边缘变亮。未抬起、失追或越界会显示对应反馈。最终显示尝试次数。

## W02 裸手模式

1. 在独立场景选择 Initial Input = ExternalHold，勾选 Use W02，XR Hands 启用后开始。MODE 循环也会加入此入口。嵌入已有相机时指定单位缩放的 Tracking Origin 和 Rig Camera。先在工程人员可达范围内使用小关卡。橙点表示左手拇指和食指，绿色点表示右手。没有可用输入时不计分。
2. 手指先在玩具主体球面两侧张开，从外靠近再轻合，外侧候选带为 19 mm。首次出现在球内需张开重新接近。候选仅选定目标，真正持有由 [W02SphereGrip](../../Assets/VirtualHand/Experiments/BareHandFreedom/W02SphereGrip.cs) 使用 [TrackedDesk.Contact](../../Assets/VirtualHand/Experiments/BareHandFreedom/TrackedDesk.cs) 的指垫、指节、对向支撑、连续确认和所有权判定。手宽采用当前帧食指至小指近端距离，尚未与用户手模标定对照。
3. 通过所有权后驱动一个独立的 35 g 直立刚体，用物理解算后的刚体位置驱动画面。仅有一个动态代理，球体用于 W02 几何与弹簧跟随，不启用场景刚体碰撞，不模拟玩具之间的堆叠。控制器和本游戏的捏取辅助路径不能代替 W02 持有。进入恢复期、穿越、跟随发散、源切换或支持丢失时本次搬运取消。只有原状态机明确记录 opened 且同手连续持有到篮内才得分。
4. [GooseW02](../../Assets/GooseCove/Runtime/GooseW02.cs) 按 FixedUpdate 读取 Dynamic 帧，仅允许 45 ms 内的新鲜输入。复用帧只维持弹簧，不产生新的持有、入篮或释放事件。重置、失焦和失追使旧票据失效。本模式禁止外部脚本再调用公开持有接口计分。需在 PICO 复测手宽、遮挡、接触距离、自然张开、快速移动和不同帧率。未接入原训练场景计分，也未部署到原安装包。

## 接自定义抓取输入

关闭 Use W02 并选择 ExternalHold。

在 Unity 主线程按下述顺序调用。建议从对应的持有状态机读出每个物体的所有权变化。原系统负责判定接触与支撑，游戏只接收事件。不可同时运行两个物体写入器。不要将旧单杯或训练模式的阈值直接套到游戏上。

- 用 `game.NearestBody(worldPoint, 0f)` 定位目标，或沿用自己的 ID 映射。负值表示无目标。`game.Anchor(id)` 为直立玩具脚底原点的世界坐标，单位米。外部系统必须传入物体锚点，避免手掌或指尖位置代替物体位置。
- 在 `ExternalHold` 模式取得有效持有时锁存 `game.Epoch`、正的递增 ticket、id、hand（左 0，右 1），调用 `game.BeginHold(epoch, ticket, id, hand, fresh, confirmed)`。只有返回 true 才继续。会话变化后丢弃旧票据。
- 每个真实输入样本调用 `game.Observe(epoch, ticket, id, hand, anchor, fresh, supported)`。禁止逐帧重发旧测量。来源应按采样时间判新鲜度，拒绝重排或旧样本，游戏另以单调接收时间检查最大 150 ms 间隔。支持丢失和失追立即提交 false。返回 false 时结束该次尝试。
- 首次解绑的那一步直接调用 `game.Release(epoch, ticket, id, hand, anchor, fresh, explicitOpen)`，同一步不要先提交 unsupported。只有明确张开且持续托盘内才允许得分，缺失原因传 false。首次拒绝也消耗票据，后续重复回调无成绩。
- 通过 `Changed` 接收离散结果，通过 `Recorded` 接收事件。只有物体和手的真实关联才可称为外部持有。练习中点自动跟随不能当作独立支撑或握力证据。

## 行为记录和对照

默认不写盘。开启 Record Events 后，文件仅写入本地 Application.persistentDataPath 下的 goose-*.ndjson，控制台提示路径。新日志 `goose-cove/2` 按匿名轮次记录输入、种子、参数、时间、手侧、物体、成功收纳、消除、提示、撤销、中断和送回。负值手侧或物体 ID 表示该事件未指定。耗时为单调墙钟时间，含暂停。跟踪故障与用户松手保留不同原因。

每行保存 purpose、serial、epoch、ticket、buildGuid 和 endReason。搬运票据还附已接受的观测数 observations、篮外相对起点最大抬升 peakRise（米）与最大有效接收间隙 largestGap（秒）。最大间隙包含成功松手，失败时只描述此前接受的样本。事件按顺序复查同一物体和手侧从 held、lift、tray_enter 到 opening_observed 和收纳的完整链。离篮后必须再次入篮。重放托盘检查重复物体、消除和撤销。摘要不能替代逐帧物理记录、传感器独立标注或真实抓力。

在 Tools/GooseCove 运行 `python3 report.py path/to/record.ndjson > rounds.csv`。每轮一行。记录首次有效选择或取得持有的秒数、完成或最后观察的时间、完成状态、尝试和重试信息。未通关时保留 reset、unfinished 或 blocked。原列顺序保留，另有 level、side、goal、policy、source、left_stores 与 right_stores。成功收纳次数含随后撤回的动作。鼠标与旧日志无可靠手侧时相应列留空。源数据须用获授权的脱敏工程样本。CSV 仅按轮汇总，不推断临床指标。

追加列 purpose 是 Practice、Assessment 或旧日志 Legacy。end_reason 区分通关、满槽失败和重开等关闭方式。兼容旧表时满槽失败对应 outcome=reset 且 end_reason=tray_full。新日志只要缺少 round_end，即使末行有 Won 也保留为 unfinished。配置被阻止时单列 blocked。build_guid 来自 Unity Application.buildGUID，编辑器运行时可能为空或全零。

### 两轮游戏内对照

```sh
python3 pairs.py before.ndjson ROUND_BEFORE after.ndjson ROUND_AFTER
```

从 CSV 选择两个不同的轮次号。新记录要求同一构建 GUID 的两轮 Assessment，历史记录只能与历史记录比较。要求固定模式、相同手侧、输入源、布局种子和几何设置，且两轮均已完成，未使用提示，未检测到追踪中断或暂停。输出两轮数据和后减前差值。未完成或被排除的轮次保留在原 CSV，不能据此忽略失败样本，更不能据此推断其他任务已改善。

### 无提示独立取杯前后对照

新版本中间训练局必须是已通关的 Practice，保留其辅助、重试及失追记录。不得以 Assessment 充当练习。旧记录明确标为 Legacy，其练习条件需人工核查。

使用 Python 3.10+ 运行 `python3 cup_transfer.py manifest.json`。先在获批的本地测试环境固定任务版本、侧别、坐姿、相机、杯子、标定和相等的观察步数。独立标注两次取杯均无提示且无辅助。中间的训练轮次须来自同侧 W02 游戏。按以下格式填写清单。所有文件放在清单所在目录或其子目录，SHA-256 由文件原始字节计算，build 为实际取杯程序的 40 位 Git 提交。不同文件的时序、同一测试对象、真实安装包和辅助条件仍须现场核实。

```json
{
  "schema": "goose-cup-pair/1",
  "before": {"file":"cup-before.ndjson","sha256":"REPLACE","protocol":"cup601-v1","build":"REPLACE","setup":"A","calibration":"C1","side":"Left","source":"XRHands/inferred","physics_dt_s":0.02,"first_step":51,"last_step":550,"prompted":false,"assisted":false},
  "training": {"file":"goose.ndjson","sha256":"REPLACE","round":"REPLACE"},
  "after":  {"file":"cup-after.ndjson","sha256":"REPLACE","protocol":"cup601-v1","build":"REPLACE","setup":"A","calibration":"C1","side":"Left","source":"XRHands/inferred","physics_dt_s":0.02,"first_step":51,"last_step":550,"prompted":false,"assisted":false}
}
```

取杯窗口从可核验的 `bare-check/2` 同侧 FixedUpdate 有效帧和 `cup-motion/1` 自由状态开始。逐步核对所有权、拇食指掩码、抬高 10 mm、水平运动 50 mm 和原系统状态。重复物理步的帧龄按固定步长估算。输出首次持有、抬升和运送用时，完整窗口未实现运送记为 not_transported，缺帧、失追、换手、起点不明等记为 unassessable。只有两次都达到 transported 才计算用时差。运送判据不包含稳定放置，结果只描述这两次工程试次。实测日志和报告不得上传。

## 模型及回归

六个原创模型由配套 GooseCove/models 中的 GLB 转换。无需运行时 glTF 导入。类型依次为草莓、青蛙、皇冠、水手、熊猫、蝴蝶结。每种三只，Unity 物体编号为类型乘三加副本编号。格子只改变出生位置。网页原型按位置索引，在向量测试中按类型和副本映射。

运行 `python3 pack_models.py --models <原型的models路径>` 可以重新生成资源。GCV1 为 gzip 压缩的小端流，四字节签名后顺序存放六个模型。每个模型先写 uint16 顶点数和索引数，每顶点使用三个 int16 坐标（除以 30000）与三个 uint8 预光照颜色。随后为 uint16 三角形索引。转换时翻转 Z 并反转面顺序。验证器检查拓扑范围、脚底高度及有向体积。

在 Tools/GooseCove 目录运行下列命令。各项不依赖 Unity 编辑器。

```sh
node --test tests/*.test.mjs
python3 -B -m unittest discover -s tests -v
python3 pack_models.py
dotnet run --project tests/GooseChecks.csproj -- tests/vectors.tsv
```

如环境只有 .NET 8 SDK 且无法使用 NuGet，设置 DOTNET_ROOT 后运行 `bash tests/check-core.sh`。该路径调用 SDK 自带 Roslyn 直接编译相同 C# 代码和向量。云端已通过 5 个 Node 用例、11 个 Python 用例、6 份模型结构检查，以及独立 C# 的 35 步共用向量、128 个种子、15 种搬运分支、3,787 种托盘计数组合、1,152 个关卡配置组合及独立时序检查。运行时、W02 球体、编辑器和测试代码另用 Unity 2021.3 引用、XR 包类型及部分 UI、OpenXR、测试和编辑器签名替身静态编译。以上检查没有执行 Unity Editor、渲染器或 PICO 实机。

## 待本地验收

- 在目标 Unity 版本运行 Test Runner → EditMode → W02SphereGripTests，再运行 PlayMode → GoosePlayTests，确认脚本、模型、着色器、字体与事件一致，保留 XML。未运行项标记未测。
- 在独立场景测试左键、左右手射线、左右手捏取以及外部持有源。固定种子，分别保存设备、构建、输入、辅助和座位设置。每种模式保留一次通关或失败证据。
- 检查六款和十八只身份、提示可见性、撤销、满槽第七只成组、连续重开、低于抬高阈值、篮外松手、失追、遮挡、暂停、重新定位、重复回调和解绑后迟到样本。自动返回不得补分。
- 重点核对坐姿距离、目标遮挡、手柄方向、捏取门槛、帧率、发热与图形兼容性。确认日常取杯等原任务保持原有输入和计分。
- 回退时关闭独立场景并切回测试前分支。新生成的场景与设备日志单独保管。无需替换既有抓取系统。

## 第三阶段入口

[FreeHandSandbox 与无声按键回放](Workshop.md) 包含 G06、G13–G15、G20、G21 离线研究和 D06 复验。使用独立的 **Tools → Goose Cove → Create Free Hand Sandbox** 场景。

### G10 近处重试

原三消场景可在 Play 前开启 Near Retry，默认关闭。只适用于捏取或外部搬运。失追、支撑丢失或落点失败时，若有更近的合适出生格，目标与该格的物件交换出生位置，优先选择空格。没有更近的格子就回原位。绿色底圈提示新的恢复点。不会代替玩家入篮或增加分数。重新抓取需要新的持有票据。撤销仍恢复对应编号的物体。

`assisted_retry` 记录本轮是否启用该辅助，`near_retry` 记录实际交换次数。日志的 swapId 可复原交换。opening_observed 是程序识别的张开，support_lost 是支撑丢失，tracking_lost 是失追，auto_return 是系统恢复动作。不能直接用这些事件推断主观意图或真实误掉率。启用辅助的轮次不进入 pairs.py 的无辅助游戏对照。

### G11 头显复验索引

在本地按同一实际构建和头显条件准备一份清单，仅写设备型号，不写设备序列号。每项日志按原始字节计算 SHA-256。清单和数据仅保留在获批环境。

```json
{"schema":"goose-device/1","build":"REPLACE_WITH_40_HEX_COMMIT","buildGuid":"REPLACE_WITH_PLAYER_32_HEX_GUID","model":"REPLACE","firmware":"REPLACE","posture":"seated","logs":[{"file":"session.ndjson","sha256":"REPLACE"}]}
```

运行 `python3 device_trials.py manifest.json`。新日志要求与实际安装包一致的非零 buildGuid。输出 goose-trial-index/2 的 by_mode 将练习的射线、捏取、W02 和评测的射线、W02 分别按左右手列出。只有通关或明确满槽失败可填入，新开局、失焦中止和不完整日志仅保留在 rounds 中。旧版日志的通关记录另列在 matrix，不能填入新矩阵。每轮保留尝试次数、提示、恢复与失败原因。recorded 仅表示存在记录。真实构建、头显输入和成败仍需人工核验。G19 的跨任务前后对照继续使用 cup_transfer.py，真实迁移效果未验证。
