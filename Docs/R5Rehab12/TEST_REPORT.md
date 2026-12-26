# R5 云端测试报告

代码检验点 `abdafcb`，模型配置补充 `c92a715`，在干净检出 `2a811c6` 完整复跑。基线 `6ffc1f05`。在 Linux 使用 .NET SDK 8.0.428、Unity 2022.3.62f3c1 托管程序集、Python 3.12、Blender 4.3.2 和 CPython 3.11 的 PyBullet 3.2.7。仅限合成输入、软件回放和独立编译。没有真人、在线解码或硬件回传证据。

## 实际执行

| 命令或入口 | 退出码与结果 | 证据 |
|---|---|---|
| `python -B Tools/R5Rehab12/cloud_check.py --no-restore --scope --report ../scratch/verified.html` | 0，编译零警告。12 模块共 833 个断言，正反例各重放三次，固定序列、配对 CSV 与 2,188 个夹爪采样一致。另有 14 个导入用例和 5 个 XML 解析器用例 | [终端摘要](Evidence/cloud.log.txt) · [固定事件](../../Tools/R5Rehab12/Expected) |
| `python -B -m unittest discover -s Tools/Assessment06`、同命令换为 `Tools/EyeTracking`、`Tools` | 均为 0，分别 14、30、21 个测试，共 65 个，未跳过。原工具测试第一次从 Tools 目录运行缺包路径，已改为仓库根目录 | [终端摘要](Evidence/cloud.log.txt) |
| `python Tools/R5Rehab12/motor.py ../scratch/protocol-review` | 0，原版 R4 门控通过 3 类合成格式的正常夹放，重复序号在输出前被拒，同 tick STOP 抑制闭合 | [原文件门控](../../Tools/R5Rehab12/motor.py) |
| `python Tools/R5Rehab12/compile_unity.py "$U" ../scratch/nunit/package/net35/unity-custom/nunit.framework.dll` | 0，Linux 与 Windows 宏、Editor 运行时、菜单、EditMode 及 PlayMode 测试共 6 组独立编译 | [编译入口](../../Tools/R5Rehab12/compile_unity.py) |
| `python Tools/R5Rehab12/compile_eye.py . "$U" ../scratch/eye-build` | 0，13 个真实依赖及应用程序集，0 错误。上游 Input System 有 6 条 CS0169、XR Management 有 4 条 CS0649 | [完整编译依赖](../../Tools/R5Rehab12/compile_eye.py) |
| `python Tools/R5Rehab12/test_replay.py ../R5-Replay.html /usr/bin/chromium ../scratch` | 0，1280×940 与 390×844 各遍历 62 个场景、459 步，检查时间轴、播放、暂停、横向溢出和外部请求 | [回放工具](../../Tools/R5Rehab12/replay.py) |
| Blender 后台建模与 verify_face_model.py | 均为 0，7,434 顶点、14,724 三角面、32 个权重角点、9 个中间姿态、FBX 回读、3 个故障注入 | [模型报告](M10/M10Face.json) · [渲染对照](M10/M10Face.png) · [命令](../../Tools/R5Rehab12/Model/FACE_MODEL.md) |
| m08_physics.py 旧输入、修复输入及错误对照 | 旧轨迹原测退出 1，预期碰撞模式退出 0，修复后 5/5 符合预期。两组各复跑三次，JSON 一致 | [复现说明](../../Tools/R5Rehab12/Physics/PHYSICS.md) · [旧](M08/before.json) · [新](M08/fixed.json) |
| `python -B Tools/R5Rehab12/check_profiles.py ../scratch/protocol-review` | 0，101 档开度，Elena 20 通道和 RH5 13 驱动，1,818 个连杆限位检查 | [模型范围](M11/TEST_REPORT.md) |
| 实际 Unity 启动、ADB 枚举 | Unity 退出 1，无有效许可证。ADB 退出 0，设备数 0。Editor 用例、构建与现场验证均未执行 | [验收步骤](../../LOCAL_VALIDATION.md) · [启动状态](Evidence/editor-attempt.json) |

`$U` 指向含 Editor 子目录的官方 Linux 安装根，本次为 `/workspace/scratch/unity-2022.3.62f3c1`。Linux 包 SHA-256 为 `ee060f7d5f4753db2154eccb549ef283a08bfa36069178274165074d333f47c1`。Unity 引用编译只覆盖所列源文件及其编译符号。正式包、主线程与渲染 P50/P95、GC、丢帧、端到端时延均为 NA。Chromium 本机策略不允许 file URL，自动化以 page.set_content 注入完整离线文件内容，未绕过策略打开本地文件 URI。

## 配对结果与失败样本

固定偏移来自 [Paired.cs](../../Tools/R5Rehab12/Paired.cs)。S01–S04 用于开发，S05–S20 留出。偏移以毫米计，全部为工程夹具。两种输入和三种辅助策略的阈值是模型假设。没有临床样本量或效果含义。

| 模块 | 条件 | 全组 | 留出 |
|---|---|---:|---:|
| M02 | 直通相对镜像目标的平均误差 | 13.50 mm | 14.00 mm |
| M02 | 反射输出相对同一数学目标 | 0.00 mm | 0.00 mm |
| M12 | 关闭辅助，完成放置 | 7/20 | 5/16 |
| M12 | 固定 50% 辅助 | 15/20 | 12/16 |
| M08 | 手动 | 7/20 | 5/16 |
| M08 | 固定辅助 | 13/20 | 10/16 |
| M08 | 自适应辅助 | 20/20 | 16/16 |

各配对条件均启动 20 次且 20 次有效，因此两种分母相同。镜像算法零误差仅说明与构造目标一致。M12 每档休息累计 4,000 ms，独立误启均为 0 次。权重影响合成偏移，预测流保持相同。没有授权真实标签，混淆矩阵和准确率不具备数据来源。M08 配对集每档错抓与碰撞均为 0，障碍、取消和拒判在独立反例中。全表、失败 ID 与原因见 [配对 CSV](paired.csv) 和 [指标摘要](Evidence/summary.json)。

独立刚体复测发现简化几何正例漏掉了被夹物体的体积。原高度 135 mm 时 A 越过 B 的过程中在 9,338 ms 碰撞，B 最大位移 118.1851 mm。改为 180 mm 并加入持杯路径检查，旧路径保留为反例。两次正常抓放由 1/2 改为 2/2，另三个故障或取消对照均达预期。使用接触后的有限力固定约束，不能推断纯摩擦夹持能力。

[62 组回放记录](Evidence/trials.csv) 的 completed 表示到达流程终点，搜索结束可以仍有遗漏，观察结束可以没有运动。首要结果按任务指标读取。M04 的 [逐目标记录](Evidence/search.csv) 单列遮挡与可见未选。M05 四个有效构造样例的误差中位数和中位绝对偏差均约 5 mm，另有一例丢失未纳入位置统计。各模块的正反例操作见 [索引](README.md)。
