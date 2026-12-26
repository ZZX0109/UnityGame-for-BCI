# 鹅湾收纳社 · Unity 独立实验

基线为 `r3/b-wrist-1710` 的 `4b69a062`。目标 Unity 2022.3.62f3c1，沿用现有内置渲染管线、XR Hands 1.4.3、XR Management 4.4.1 和旧输入兼容模式。新增内容限于 `Assets/GooseCove` 与 `Tools/GooseCove`。原训练场景、包清单、全局设置和持有逻辑保持原状。

## 本地开玩

1. 在完整检出的 Unity 工程中选择 **Tools → Goose Cove → Create Playable Scene**。按提示保存当前场景。新场景保存在 Assets/GooseCove 下，重名时自动生成新文件名。也可以在独立空场景创建单位缩放、零旋转的空根节点并挂载 GooseTable。
2. 在 Inspector 选择初始输入、鹅大小、间距、坐姿前伸距离和桌面高度。固定种子用于同布局复测，0 每轮重新打乱。按 Play 后生成桌面。默认鼠标点选，启用 XR 时可自动切到手柄射线。存在外部相机时务必绑定 Rig Camera 和 Tracking Origin，避免重复相机。
3. 点同款三只即可消除，无需相邻。七格满时可撤回尚未消除的最后一只。六种各三只全部清空后通关。一次只允许持有一只，左手或右手均可。提示优先凑齐已有两只的组。六种各占一格时先撤回。
4. U 撤回，H 提示，R 重开，M 循环鼠标、手柄和捏取练习，C 重新定位。桌上按钮为 UNDO / HINT / NEW / MODE / CENTER。手柄用扳机上升沿。没有手柄时将头向准星对准按钮，在目标之外捏合。头向仅用于按钮。切模式会结束本轮，进入新记录。
5. 独立场景不会自动加入项目 Build Settings。导出头显安装包时用测试副本选该场景，沿用已配好的 XR Loader 和权限。核查 XR 手追踪、控制器指向及实际桌高。与正式训练包使用不同的测试安装标识，避免覆盖。

| 入口 | 规则和限制 |
|---|---|
| Mouse | 左键点中鹅的主体球体才计入托盘。帽饰和尾翅没有判定体。 |
| ControllerRay | 读取 XR 控制器位置、旋转、追踪状态与扳机边沿。射线仅用于选择。 |
| PinchPractice | XR Hands 的 Dynamic 输入。指尖先分开至 45 mm，再在主体球体附近捏到 22 mm 以内，允许 8 mm 练习容差。捏持中点移动带动玩具，张开释放。此辅助练习只反映手势与任务表现。 |
| ExternalHold | 由外部持有系统提供同手稳定支撑、实际模型位置和首次解绑证据。须主动绑定适配器，并在 Inspector 或 StartRound 中启用。未与现有 W02 场景自动接线。 |

捏取及外部搬运都先在托盘外抬高物体，再以持续持有进入篮区，最后在篮内主动松手。默认升高 25 mm 仅供游戏。用主体球体底部相对起始高度计量，保持直立。检查篮区时使用物体中心。改模式、失追、支持丢失、超时、位置无效或提前松手都会取消并返回原位。已入篮的模型缩小展示，处于收纳状态的物体不再参与抓取。练习辅助、点选和外部抓取分开看。

## 接真实抓取输入

在 Unity 主线程按下述顺序调用。建议从对应的持有状态机读出每个物体的所有权变化。原系统负责判定接触与支撑，游戏只接收事件。不可同时运行两个物体写入器。不要将旧单杯或训练模式的阈值直接套到游戏上。

- 用 `game.NearestBody(worldPoint, 0f)` 定位目标，或沿用自己的 ID 映射。负值表示无目标。`game.Anchor(id)` 为直立玩具脚底原点的世界坐标，单位米。外部系统必须传入物体锚点，避免手掌或指尖位置代替物体位置。
- 在 `ExternalHold` 模式取得有效持有时锁存 `game.Epoch`、正的递增 ticket、id、hand（左 0，右 1），调用 `game.BeginHold(epoch, ticket, id, hand, fresh, confirmed)`。只有返回 true 才继续。会话变化后丢弃旧票据。
- 每个真实输入样本调用 `game.Observe(epoch, ticket, id, hand, anchor, fresh, supported)`。禁止逐帧重发旧测量。来源应按采样时间判新鲜度，拒绝重排或旧样本，游戏另以单调接收时间检查最大 150 ms 间隔。支持丢失和失追立即提交 false。返回 false 时结束该次尝试。
- 首次解绑的那一步直接调用 `game.Release(epoch, ticket, id, hand, anchor, fresh, explicitOpen)`，同一步不要先提交 unsupported。只有明确张开且持续托盘内才允许得分，缺失原因传 false。首次拒绝也消耗票据，后续重复回调无成绩。
- 通过 `Changed` 接收离散结果，通过 `Recorded` 接收事件。只有物体和手的真实关联才可称为外部持有。练习中点自动跟随不能当作独立支撑或握力证据。

## 行为记录和对照

默认不写盘。开启 Record Events 后，文件仅写入本地 Application.persistentDataPath 下的 goose-*.ndjson，控制台提示路径。goose-cove/1 按匿名轮次记录输入、种子、参数、时间、手侧、物体、成功收纳、消除、提示、撤销、中断和送回。负值手侧或物体 ID 表示该事件未指定。耗时为单调墙钟时间，含暂停。跟踪故障与用户松手保留不同原因。

在 Tools/GooseCove 运行 `python3 report.py path/to/record.ndjson > rounds.csv`。每轮一行。记录首次有效选择或取得持有的秒数、完成或最后观察的时间、完成状态、尝试和重试信息。未通关时保留 reset 或 unfinished。源数据须用获授权的脱敏工程样本。CSV 仅按轮汇总，不推断临床指标。G19 的无提示独立取杯前后对照仍需明确配对设计和复验。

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

如环境只有 .NET 8 SDK 且无法使用 NuGet，设置 DOTNET_ROOT 后运行 `bash tests/check-core.sh`。该路径调用 SDK 自带 Roslyn 直接编译相同 C# 代码和向量。云端已通过 5 个 Node 用例、3 个 Python 汇总用例、6 份模型的结构检查，以及独立 C# 的 35 步共用向量、128 个种子与 15 种搬运分支。运行时源码额外通过 Unity 2021.3.33 引用和 XR 接口签名替身的静态编译。以上检查没有执行 Unity Editor、渲染器或 PICO 实机。

## 待本地验收

- 在目标 Unity 版本运行 Test Runner → PlayMode → GoosePlayTests，确认脚本、模型、着色器、字体与事件一致，保留 XML。未运行项标记未测。
- 在独立场景测试左键、左右手射线、左右手捏取以及外部持有源。固定种子，分别保存设备、构建、输入、辅助和座位设置。每种模式保留一次通关或失败证据。
- 检查六款和十八只身份、提示可见性、撤销、满槽第七只成组、连续重开、低于抬高阈值、篮外松手、失追、遮挡、暂停、重新定位、重复回调和解绑后迟到样本。自动返回不得补分。
- 重点核对坐姿距离、目标遮挡、手柄方向、捏取门槛、帧率、发热与图形兼容性。确认日常取杯等原任务保持原有输入和计分。
- 回退时关闭独立场景并切回测试前分支。新生成的场景与设备日志单独保管。无需替换既有抓取系统。
