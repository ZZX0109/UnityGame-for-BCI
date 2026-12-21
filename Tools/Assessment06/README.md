# Neuralife 06 · 桌面功能任务 / 06.1

本地研究、开发人员演示原型。没有临床分数、疗效判断、实体驱动或真人采集授权。试次均保留输入来源、提示条件和质量标记。

## 打开

Unity 2022.3.62f3c1 打开本分支。使用工程既有 Packages/manifest.json（XR Hands 1.4.0、OpenXR 1.11.0、PICO OpenXR 3aa3e62b）。打开 Assets/VirtualHand/Experiments/PhysicalGrasp/PhysicalGraspLab.unity，Play 后在右上 ADL 窗点「功能评估 / 06」。可拖动窗口，建议最大化 Game 视图。先选择任务、手别和模式，再开始。三个单手任务分别启动，共用已有桌面、骨骼和接触执行器。原 Free cup、倒奶、桌面训练和回放入口保留。

- 左面板切对应手，按 X/Y/Z 移腕，可切换侧视检查高度。到达附近再切小步长。抓握时选物体和手型，用「预弯」「合拢」或独立关节控制。右面板勾选该手抓握只提交意图，双侧接触和物权仍由 Host 与物理约束决定。取消勾选并张手为主动松开。手腕固定角度可能不可达，搬运时配合腕旋转和上肢关节调整。测试里的自动输入脚本不接入操作界面。
- 练习、无辅助、注视高亮独立建组。软件输入统一标 Simulation，指标为 Derived，提示参数为预设。即使画面收到现场眼动，也不能把软件手当作个人动作。桌面勾选「鼠标模拟视线」才能预览鼠标高亮。OpenXR 眼动用既有 GazeSensor。头向不替代眼动，缺失时继续手动，首次正确注视留空。既有 F8 记录运行时先手动结束以免双重提示。试次内隔离 F8/F9 录制及高亮，结束恢复。EEG / HOI 回放单独从原演示入口进入，控制权变化中断评估，不并入成绩。
- 返回可换任务；中断会保留试次，重试生成新 trial。下一次到下个槽位。每只手独立做一轮。自动写入 Application.persistentDataPath/Assessment06/<匿名会话>/events.ndjson 和 attempts.csv。右上「导出报告」会刷新结果并显示目录。双手倒奶由原判据结束；方块等满时限。每次导出一行一个已结束的尝试，未封账记录由复算列为 Incomplete。未测留空。

## 参数（开发用，需团队复核）

1. 触碰以固定坐姿稳定 35 个物理步后的食指位置为起点。设置个人舒适伸距 8–25 cm，左中右 ±32°、近 58% 与远 100%，循环三组，每手 18 次。移出 12 mm 后，食指实际表面至固定目标为 −2 至 +1 mm，脱离并回到起点 9 mm 内完成，30 秒超时。无参考量时不要做人体解释。只有触点是静态标志。
2. 方块每手先做 15 秒练习。正式 60 秒。每侧六个 36 mm 方块，从起始侧单手夹起、越过 55 mm 隔板、落于框内并稳定 180 ms。按试次和物体 ID 去重，同一轮最多六个。记录越界、错手、空抓、多物体、脱手及掉落。实体 BBT 用 150 块，实体计数也有独立的落地及多块规则。本原型使用虚拟刚体、握持约束、完整越障和终点稳定检查，不等价于 BBT，不比较常模。参考 [原始说明](https://www.sralab.org/sites/default/files/2017-06/Box%20and%20Blocks%20Test%20Instructions.pdf)。
3. 圆柱直径 40、60、80 mm 每档五次，每手 15 次，统一高 100 mm、35 g、静/动摩擦 0.6/0.4。相对桌前缘，起点横向 ±140 mm、前伸 240 mm，终点同侧 ±43 mm、前伸 102 mm。按原 Host 持有与至少两指支持 120 ms、底端抬高 25 mm、平移至少 65 mm、物体进入框内、近桌主动松开、放稳判定。逐步记录交出/接入物权与两手求解前后最小间隙。负间隙与物权分开，完成不保证零穿入。
4. 取杯使用原 Free cup 物理杯与两个真实碰撞干扰物，浅蓝杯为目标。双手倒奶保持现有正式物理判定，左手持杯，右手持壶，入杯 200–300 mL、洒出不超过原场景限值（默认 30 mL）、双手有效支撑且壶回正到 45° 内。原任务一旦判定支撑中断，重新支撑不能抹去中断。记录入杯量、洒出量、支撑时间、回正和受阻/恢复。高亮只改渲染属性，不改变腕部、接触、计时或得分。

## 复核

Python 3 标准库。运行 python Tools/Assessment06/review06.py "<会话>/events.ndjson" > review.json。可附加 --glove-result "<手套会话>/result.json" 单列现有 PracticeLog.Summary 的次数、中断和独立性标签。没有同步时钟和身份凭据，不能把两条记录合并计分。汇总按任务、手别、来源、模式、提示实际送达情况分组。深度单位 mm，持续时长使用物理 dt，断步切分连续区间。其余时间为 Unity 单调实时时钟秒。无个人主动成绩，autonomousScore 恒为空。脱敏前勿提交原始事件或视频。

Unity 命令行以本工程为 projectPath，参数 -batchmode -runTests -testPlatform PlayMode -testFilter "FunctionalAssessmentTests;ProductionScene_ManualLargerCylinder;SimultaneousCupAndJug;AssessmentPourManual;AssessmentPourCued" -testResults <绝对路径.xml> -logFile <绝对路径.log>。可将 NL06_EVIDENCE 指向已存在的本地安全目录，保存相机帧。Python 单测在 Tools/Assessment06 执行 python -B -m unittest test_review06。分支基线 12e0ee67。回退时关闭该独立工程，重开保留的 r2/desktop-tasks 工作树，勿重置其他人的分支。
