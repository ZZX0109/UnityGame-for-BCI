# 复核路径

以 START_HERE.md 的发布 SHA 为准。Unity 2022.3.62f3c1，Windows x64，Android 需对应 SDK、NDK、JDK、PICO 缓存和项目包。新检出先确认 Resources/BWearRig.asset 指向项目角色，H39Fit 与 H39L0、L1、L2 齐全。没有材料时保留资源异常，不拼装替代数据。

## 实验室与数字桥

1. 取项目根下 Tools/BiomechanicsLab，在隔离 Python 3.12 环境安装 requirements-physics.txt。执行 `python -B -m unittest -v`。用开发包 inputs 下的 profile.json 和 right、left、zero 三条 trial 分别运行 `python -B arm_lab.py --profile profile.json --trial right.json --out right --physics`。不复用输出目录。基准的原始 CLI 结果在 Python/。preview 只能用于内置计划轨迹。
2. Unity Test Runner 设 B_WEAR_OUT 为新目录，ARM7_RESULTS 为上一步包含三条 Python 结果子目录的路径。执行 Arm7Tests。L3 只读取 Resources/Arm7 的四个输入。L1 读取 Python 运行结果。两条各自完成后，用 Kit/arm7_check.py --self-test，再逐例 `python -B arm7_check.py --case right --actual solver-right.ndjson`。L1 换为 l1-right.ndjson。参照值仅供测试进程在 Unity 导出后比较。
3. 在 Unity 负荷页点本机导出。结果只写入用户的 Arm7 子目录。进入该时间戳目录并指定 Tools/Arm7/validated_return.py 的绝对路径执行 `python -B validated_return.py . returned`。把 returned/results.json 路径粘贴到负荷页下方并点导入。原始记录不能重写。Tools/Arm7/roundtrip.py 使用本交付目录的 Dynamics、Reimport、Back 三阶段证据重新核对 603 帧和拒绝用例。
4. 使用 Tools/Arm7/cup_segment.py 输入 QA/case1-policy2.ndjson 和空的新目录，需 SciPy。用同一 profile 运行其 trial.json。原始输入是 BCup 腕平移，另设固定肩、手端质量和支撑，取桌面共同承重之外的连续区段。估计腕中心、固定腕关节与旋前、限位和肘分支由源脚本记录。速度及加速度为后向差分，前两帧预热。未将手端目标当成腕目标，未恢复真人姿态。

## 回归与出包

- B_WEAR_OUT 设为独立目录。单跑 BStudyTests 保存旧表。Arm7Freeze 生成 Frozen 原始命令，核对 manifest.csv 的 SHA-256 以及每个输入的摘要。设置 ARM7_HOME 为 Frozen 的父目录、ARM7_SCORE=1，再跑 ArmCompareTests、ArmAidTests、ArmCapacityTests、Arm7ProtectionTests。不得据已打开的留出结果继续调参后重复宣称独立。参数后续如改，另冻结新样本。
- 启用 ARM7_MESH=1 运行 Arm7FitTests 生成实际几何，Tools/Hand39/contacts.py 以 python-fcl 复核网格。Tools/Arm7/assembly.py 由 Blender 批处理读 Unity 世界网格，输出可编辑集合。Tools/Arm7/media.py 通过 imageio-ffmpeg 编码真实渲染帧。视频为离线抽帧，不能据其帧速判断设备表现。
- 独立 Windows 检出设置 NEURALIFE_UNIFIED_EXE 为全新绝对目标，执行 UnifiedBuild.Windows。独立 Android 检出设置 NEURALIFE_BARE_HAND_APK_PATH，执行 H39Build.Android。后者生成临时 Assets/B39Preview.unity，不在工作树原始场景上保存。两个构建都在隔离副本执行，留存 command.txt、trees.txt、unity.log 和设置差异。若 GitHub 下载锁定包不可用，核验本地相同版本的 SDK 缓存，不能把缺失 SDK 的结果报成功。

QA 合跑时 BWearPreviewTests 写入旧版 joints.csv。复现五指请使用后续仅改测试的版本，详表在 Gauges/arm7-joints.csv。QA/results.xml 及 RunPlay/results.xml 为两个完整套件，side.xml、causality.xml 与 lifecycle.xml 是对应原 XML 副本，不能重复累计。窗口启动命令 Launch-Arm7.cmd 不加参数，自动检查会保护现有 FinalSmoke 目录，重跑请在独立副本中执行。导出用户目录和第三方 SDK 缓存不在交付件内。

## 本轮复测

以 093912c3 或后续交付检出运行。独立的合成导出通过 validated_return.py 约束单臂、固定肩和已知承重。请不要直接给它输入原生真人采样。它先验证再调用固定版本实验室。返回目录必须是新路径。三组 Validated/{right,left,zero}/results.json 的字节与原始 Reimport 三组相同。正式执行结果由用户设备生成，本文只使用内置轨迹。

完整复核顺序为 Python/ 下运行实验室、生成 Frozen、运行 QA、提取 Cup、再运行扩展 EditMode 和 PlayMode。Unity 的 -testFilter、平台与方法名逐字保存在 Certification/command.txt、RunPlay/command.txt。换成本地项目路径与全新输出目录，设 B_WEAR_OUT、ARM7_HOME、ARM7_RESULTS、ARM7_SCORE=1、B_WEAR_DRAW_ALL=1。ARM7_MESH=1 额外写 .geo，建议分开执行。QA 的基础套件 75 项，Certification 的 80 项包括前者、两项轴向及导入检查、两项额外尺码和一项杯段测试，请勿重复加总。Python 依赖同 versions.txt。Tools/Arm7 的离线工具还需要 SciPy、python-fcl、Pillow 与 imageio-ffmpeg。

生成录像应使用桌面可执行文件加 -arm7 -arm7Film 和一个新的绝对目录，窗口 1280 × 800。生成完成后检查日志中 [Arm7] film complete。命令 python -B Tools/Arm7/media.py <交付根目录> Render QA 要求 Render 为上述原帧且 QA 已含检查图。旧的黑帧试验不参与本轮输出。截帧按动作采样，不用于估计刷新率。
