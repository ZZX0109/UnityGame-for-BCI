# FreeHandSandbox · 桌面交互与整理任务

此实验从 GooseCove 分支的 `05fb72e` 继续，在独立空场景运行。原 W02 训练包的任务选择、所有权和评分不变。已有 G05、V12 的实测前置仍待复核。这里的合成过关仅表示规则与轨迹一致，不提供个人功能分级。

## 在 Unity 中使用

1. 在目标工程使用 **Tools → Goose Cove → Create Free Hand Sandbox**。保存当前场景后，菜单会创建独立测试场景，不改 Build Settings。场景对象应保持单位缩放。
2. 默认 Demonstration。选择 Task，勾选 Alternate Layout 或 Swap Demo Hands 可以变换布局和手侧。进入 Play。按 N 切换任务，R 复位，空格暂停，句号逐帧。Ticks Per Replay Frame 只改变播放速度。橙、绿、黄分别对应球、盒、柱，持有时目标变浅绿色，粉色和绿色点是左右手的拇、食指。
3. W02 输入需要配置 XR Hands。使用自己的 Rig 时同时提供 Rig Camera 和 Tracking Origin。桌面随首次稳定的头部水平朝向放置，距双眼水平 0.45 m，下移 0.31 m。按 C 重新定位。先核查可达范围和真实桌面净空。载入独立测试包，不覆盖现有训练包。
4. 仅在获准的本地环境开启 Record Local，每次重开生成独立的 `Application.persistentDataPath/sandbox-*.txt`。文件含手指轨迹，不得上传。将合成日志作为 TextAsset 赋给 Replay，选择 Replay 输入。只在获准的隔离工程内导入实际记录，禁止进入版本控制。回放重新运行相同的规则，遇到事件、角色或工具位置差异会暂停。混合来源、版本不符、跳步或混合设置拒绝载入。
5. Unity Test Runner → PlayMode → GoosePlayTests 包含场景复位、双布局整理和近处重试。还需在支持 XR Hands 的 PICO 实际核验两侧的捏持、交接、失追、重定位、角色互换、释放、工具方向以及启用或停用期间的复位。

## 规则与边界

| 编号与入口 | 操作 | 判据与反例 |
|---|---|---|
| G06 Free | 单指推滑，拇指与食指从两侧接触同一物体后抓放，R 重置 | 球、轴对齐盒和直立圆柱分别求有符号间隙。单指与同侧触碰不取得持有。切换布局会清除绑定。 |
| G13 Free / Lid / Peg | 一手持有，另一手先接稳，然后原手张开。可逆向移交，或交换底座与操作手 | 交接前一帧必须已有 receiver_ready。接手失稳记 receiver_unstable，原手过早放开记 owner_released_early。handover 不额外增加抓取及放置次数。 |
| G14 Door / Drawer / Dial / Press | 沿铰链转动把手，拉滑轨，绕轴拧旋钮，食指压按钮 | 两套起点。按压独立，不能由按压产生抓握。反向、越界和跳变分列。 |
| G15 Lid / Peg | 一手固定蓝色底座，另一手拧盖后抬起，或沿指定轴插销 | 对比两手的相对转角和位移。整瓶同转没有拧盖进度。未解锁上提、侧向偏移、角度不合格拒绝推进。更换上盖半径和插销朝向可复测。 |
| G20 Sort | 拉开抽屉，逐个取出物体并抬起至少 25 mm，在对应颜色区域上方停留一帧，再松手放回，最后推回抽屉 | 顺序、手侧可变。口袋半径 43 mm，中心离桌高度不超过物体半径加 55 mm。错误落点、无抬起、提前放开不计。中断清除待确认分类，已完成物体保留且不可重计。 |

在 W02 模式下可使用 Override Tool 设置轴 X/Y/Z、方向 ±1、初始值、终值和手柄半径。门与旋钮用度，滑轨、按键和插销用米。盖子解锁角用度，解锁后还需沿轴移动 25 mm。合成演示始终采用预设配置。建议先用预设验证。工程测试值只供规则复现。

桌面输入复用现有 W02 帧有效性、掌宽映射和指垫中心。两个指垫需要满足对向法线条件，再送入工程的 FingerContactStateMachine 和 BimanualGraspCoordinator。进入间隙上限 0.8 mm、退出间隙 2.5 mm、进入连续两帧、退出一帧。45 ms 新鲜度门限，单帧位移超过 40 mm 或失追时取消。单指推动按法向位移在桌面内投影。工具和物体是受约束的几何代理，松手后的下降为限速回桌。未计算手部软组织、物体互撞、摩擦、关节力矩或真实握力。按键与工具使用合成参考物体，需结合真实设备重新验证容差。

一行 `free-hand/1` 是一次输入采样。含来源、任务、变体、配置、代次、序号、相对单调时钟、左右指垫与掌面角度。actions 按顺序列出事件名、物体号、手侧，物体 0–2 为自由物件，3 为操作件，4 为固定端。手侧 0 左、1 右、−1 无。operatorHand、baseHand、relativeDegrees、axialM、lateralM 分别记录双手角色、相对角度、轴向和侧向移动。

## 云端回归

在 Tools/GooseCove 下，使用 .NET 8 SDK 和 Bash。测试脚本从当前检出读取项目原有的 FingerContactEvent、FingerContactStateMachine 和 BimanualGraspCoordinator。稀疏检出时从 HEAD 补读。离线只用三个浮点字段替代 Unity Vector3 数据容器。原始状态机和协调器源码直接参与编译。

```sh
export DOTNET_ROOT=/path/to/dotnet-sdk
bash tests/check-workshop.sh --trace
bash tests/check-core.sh
python3 -B -m unittest discover -s tests -v
node --test tests/*.test.mjs
python3 pack_models.py
```

`--trace` 按步骤、手侧、物件和动作输出可复算序列。32 组覆盖 8 个任务、2 个布局、2 种手侧。另检验接手未稳、提前释放、同侧接触、重复帧、失追、旧会话、同转、未解锁上提、反向、越限、未参与预设调试的横向插销、错误放回和断点恢复。G21 仅在 G20 离线回归通过后运行 `tests/InterlockStudy.cs` 的虚拟双滑块拼装研究，覆盖三轴、两顺序及单手和双手条件的 12 组组合。没有加入正式场景，G20 目标环境验证与后续立项待定。

## D06 无声按键回放

```sh
python3 -B finger_feedback.py --fixture > synthetic-keys.json
python3 -B finger_feedback.py synthetic-keys.json
python3 -B finger_feedback.py synthetic-keys.json --visual --haptic
```

只接受 `finger-keys/1` 合成输入。单位毫秒。每只手的 0–4 号为拇指至小指。按同手同指的目标窗口配对 down/up，包含短触、长按和连续两次快速点击。窗口内达成所需持续时间才命中。延迟取成功按下到目标开始的差值。相邻键、其他错误键、重触、短按、漏触分别计数。取消和缺少松开证据单列 unknown。反馈只生成视觉提示和触觉请求事件清单，不播放声音、不驱动设备。合成夹具有 40 个目标，预期 38 命中、2 漏触、1 重触、1 相邻误触和 1 次短按，短按同时是漏触原因。四种反馈组合的 decision 应完全一致。V21 跨日复测、视觉显示与真实触觉执行效果尚未验证。
