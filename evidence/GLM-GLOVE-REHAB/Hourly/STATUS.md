# G1 接续进度 · 2026-12-15

仓库 UnityGame-for-BCI，分支 codex/glove-firstpass-20261215。产品代码 f8ae3628，详情见 [首轮报告](../FirstPass/FINAL.md)。历史记录保留在上一级 PROGRESS.md 和 FINAL-REPORT.md。没有启动自动化。下表文件名以 Assets/VirtualHand/Experiments/RehabGlove/ 和 evidence/GLM-GLOVE-REHAB/FirstPass/ 为基准。已验收仅指桌面软件范围。

| 项 | 状态 | 交付行为 | 证据 | 未解决与下一步 |
|---|---|---|---|---|
| G01 | 已验收 | 三入口共用开始、暂停、继续、重置、单次结算，失焦清输入 | endPlay.xml 的 GloveExperienceTests，Demo720/open.png | 未由初次使用的同事独立操作。GloveHud.cs 复核鼠标移出与空格组合 |
| G02 | 已验收 | 新鲜样本计时，握放各 1 秒，默认 3 轮 | finalEdit.xml 的 StandardCycles，Samples/success | 自由波形不保证达标。SimulatedGloveSource.cs 保持多速率回归 |
| G03 | 已验收 | 分离观测、估算、镜像、设备许可，断线保持作废 | Demo720/Neuralife-Exports、IndependentClocksAndStaleHold、ReadOnlyContract | 尚无真实重连数据。GloveSignals.cs 核对设备时钟与序号回绕 |
| G04 | 已验收 | Elena 左右手、三视角、轮廓、球形变及近表面提示 | before.png、after-same-camera.png、Demo720/side.png、run.txt | 任意混合指型未穷举。PracticeStage.cs 扩展非对称轨迹采样 |
| G05 | 已验收 | 中文自适应准备、训练、结算与标定 | Demo720、Demo1080 | 其他比例及系统字体缺失环境未验。GloveHud.Layout.cs 检查 16:10 |
| G06 | 已验收 | 分流记录、事件、两种导出位置、历史及原时轴复算 | Samples、stress.txt、exports.txt | 30 分钟为加速测试，尚缺实时时长掉电试验。PracticeLog.cs 增补半写恢复 |
| G07 | 已验收 | Windows 独立包、全新解压、按钮验收 | build-final.txt、run.txt、Demo720/result.png | 尚未在第二台机验证。Editor/GloveDelivery.cs 保留样例及署名 |
| G08 | 已验收 | 双侧五指稳定采集、重载、分段映射、诊断曲线 | fit-Left.json、fit-Right.json、mapping.csv、DemoTasks/calibration.png | 缺关节真值。GloveSignals.cs 补个体独立外测与对照 |
| G09 | 已验收 | 修正零方差与采样率偏差、有效指对、基线排除和对比 | comparison.csv、DemoTasks/comparison.png、finalEdit.xml | 仅软件指标。GlovePerformanceAnalyzer.cs 加入带噪隔离标注 |
| G10 单指 | 已验收 | 指定单指、显示跟随、按顺序释放计次 | Samples/finger、DemoTasks/task1.png、run.txt | 无分指设备时不可测。ExerciseSession.cs 继续测左右非目标指 |
| G10 拇食指 | 已验收 | 只记拇食指协同，显示虚拟间距 | Samples/coordination、DemoTasks/task2.png、endPlay.xml 的 MeshProbe | 无空间测量，不开放真实捏取。PracticeStage.cs 与 Host 先标定坐标 |
| G10 杯 | 已验收 | 固定持杯、有宽限的握持与释放 | Samples/cup、DemoTasks/task3.png、CupGrace | 无动态搬杯。ExerciseSession.cs 等待腕位姿与物权 |
| G10 双侧 | 已验收 | 双侧独立输入、误差显示与镜像拒绝 | Samples/pair、DemoTasks/task4.png、IndependentClocksAndStaleHold | 尚缺双设备同录。ExerciseSession.cs 实测时钟漂移 |
| G11 | 外部阻塞 | 已实现归一化五指只读接口及注入、断线、拒收测试 | endPlay.xml、ReadOnlySource、FINAL.md 接入边界 | 需厂家资料和授权脱敏帧。先在 GloveSignals.cs 外做文件解码与单位校对，禁止猜测指令 |
| G12 | 外部阻塞 | 软件演示与 CSV 已验，重复、超时、撤销、回执无运动 | timeline.csv、sync-demo.csv、DemoTasks/events.png | 缺真实 BCI / EMG 同步文件。ObservationTimeline.cs 核对时钟偏移及漂移 |
| G13 | 待验证 | 已验证桌面腕源隔离、皮肤距离、第三方手模型、帧时 | endPlay.xml、run.txt、Demo720/first.png | PICO 设备及 Android XR 配置未就绪。先核对 Assets/XR/XRGeneralSettingsPerBuildTarget.asset 与 XRHandsPoseProvider |
| G14 | 待验证 | 完成代码、本机集成回归、独立包复跑、文档及录屏 | FINAL.md、finalEdit.xml、endPlay.xml、build-final.txt | 待同事盲测完整流程及外设。先按 FINAL.md 在另一台中文 Windows 复测，失败时连同会话目录保留 |

下次仅在明确授权下启动后续工作。建议先从厂家确认的只读记录做导入和时钟对照，不将五指量解释成独立关节测量。
