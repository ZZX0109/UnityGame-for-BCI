# 第 06 批 · 功能任务本地交付（2026-12-21）

仅限桌面仿真、离线复核。未发布。仓库 ZZX0109/UnityGame-for-BCI，独立分支 feature/rehab06-assessment，基线 12e0ee67，手动阶段 9cdaac84，整合版本 91e96b3e，事件格式 assessment/06.1。WindowsEditor 1.0 / Unity 2022.3.62f3c1，编辑器 buildGUID 全零，版本以 Git 提交为准。

## 范围与复现

启动前核对的远端分支均与任务书一致。r2/desktop-tasks 12e0ee67 提供手物物理和 ADL，codex/neuralife-eye-lab-20261214 da3d22f8 与 r2/pico-tasks a9814bb9 用于核对输入边界，r2/glove d75ab368 的 PracticeLog 可单列复核。另核对 r2/glove-vr b2babbf6、r2/eeg-intent 113958c1、r2/rh5 29f4d3bc。保留原工作树与本地修改，无跨工程整树合并，无 Game01–03 改动。仅桌面工程运行。

- 开始前，现有圆柱和倒奶能运行，但没有这三种共用计时、错误口径和逐次导出的评估流程。原版同输入回归用 ProductionScene_ManualLargerCylinder 和 SimultaneousCupAndJug，wBase06Play.xml 2/2。原入口同两个测试在 wFull06Play.xml 也通过。
- 打开与参数、测试命令、BBT 差异、回退见同目录 README.md。测试环境曾临时用本地 PICO OpenXR 包副本解析依赖，测试后已移出并还原 Unity 自动改写的配置。新环境须能解析原 manifest 锁定的依赖。Unity 中国云配置 CDN 在测试中出现 TLS 连接错误，测试进程均以 XML 判定，最终三个进程退出码 0。
- 变更集中在 Assets/VirtualHand/Experiments/PhysicalGrasp 下的 FunctionalAssessment、AssessmentTrial、AssessmentTransfer、AssessmentDesk、AssessmentObservers、BilateralTaskMenu、BilateralTaskSuite、ManualGraspDesk 和 PhysicalGraspLabDriver。Tests/PlayMode 下改 FunctionalAssessmentTests、HoiAdlInputTests 与 R19/PhysicalGraspLabScenePlayModeTests。离线工具在 Tools/Assessment06。精确列表用 git diff --name-status 12e0ee67 HEAD。
- 先按 README 主过滤器运行。历史验收时新增用例单独用了过滤器 "AssessmentCupManual;AssessmentCupCued;GraspOnAssessmentDesk" 和 "RightTouchMustReturn"。最终版 README 主过滤器包含全部 18 个不同用例，直接跑一次即可。手动基线指使用手动控制通道，测试输入由 PlayMode 脚本生成，未做用户手测。辅助对照输入相同，注入模拟视线命中，未测试真人持续注视。失追恢复、看对未握住、穿隔板、空抓、多抓及错手等反例包含状态机注入，不能当作真机复现。

## 结果与本地证据

证据目录为本机桌面 Brain-computer Rehabilitation/Batch06/evidence，下列文件名均相对该目录。原始事件在 Application.persistentDataPath/Assessment06/<session>/events.ndjson，使用 attempts-all.csv 的完整 session、trial 与原始记录关联，逐会话执行 README 中的 review06.py 命令。个人轨迹与调试录制未提交 Git。

- PASS · wFull06Play.xml 15/15，wCup06Play.xml 3/3，wRight06Play.xml 1/1，其中圆柱实操回归重复一次。Python 3/3。汇总 summary.json、attempts-all.csv 逐条对齐。最终三个运行共 11 会话、19 次写入，任务条件满足 9 次，预期失败 2 次，场景检查主动中断 8 次，内含 1 次重试。11 次视线缺失，8 次鼠标模拟，19 次均无实测首次注视，全部 autonomous=false。单测夹具和研发中间版本不混入该分母。
- 触碰 · 左、右中近各完成一次，舒适伸距 12 cm，接触 0.981 / 0.980 s，返回 1.860 / 1.860 s。右手重试 0.983 s 接触后停留，30.014 s 超时，有效数 0。touch.mp4、rightReturn.mp4、rightStay.mp4。相机帧单独复看，起始帧 000 指尖离球，013 到球边，返回组 024 回到初位，停留组 029 和末帧 044 仍贴球，和自动结果一致。失败录像前段每 4 物理步、后段每 100 步采样，按步长保帧，不能用来标注精确接触时刻。尚无独立人工盲评。
- 方块 · 左手练习 15.007 s 空操作计 0，正式 60.016 s 计 1。采集见 wFull06Play.log、block-contact.png、block.mp4 和 block-release.png。手指支撑掩码 3，跨过隔板后主动松开，有效数没有重复增加。
- 圆柱 · 40/60/80 mm 三档均核对场景几何，desk0.png、desk5.png、desk10.png。80 mm 左手两次完成，cylinder.mp4、cylinder-release.png。持有中求解前后最大穿入 1.022 / 1.201 mm，复跑 0.980 / 1.118 mm，两次求解后最长连续 0.10 s。物权交出那一步求解后分别达到 1.595 和 1.461 mm。见 Full06d8a41eb3.json、Cup061257cbb1.json。Incoming / Outgoing 是取放物权转换，并非完成了双手交接实验。方块与圆柱视频为搬运片段，非完整等时录像。
- 取杯 · 两个干扰物，无辅助与模拟高亮均在约 13.95 s 放稳，见 CupUnassisted.png、CupHighlight.png、cupUnassisted-release.png、cupHighlight-release.png。双手倒奶 · 无辅助与模拟高亮均入杯 290.4001 mL，洒出 0 mL，累计双手支撑 14.191 / 14.191 s，均回正。原 ADL 界面双手 1.3 s 是倒液阶段指标，与全试次累计范围不同。见 PourUnassisted.png、PourHighlight.png 和 HOI 下的观测记录。
- 性能抽样 · HOI 的 step_cost.manualMs 中位数 / P95，原入口改前 pour-021451 为 4.543 / 5.543 ms，改后 pour-024802 为 4.353 / 5.596 ms。评估无辅助 pour-024726 为 3.952 / 5.337 ms，高亮 pour-024650 为 3.980 / 5.485 ms。单次采样，尾部略升，不能解释为总帧时或真机性能。

## 失败及边界

- FAIL · 仍有上列毫米级圆柱穿入。固定腕角直线搬运曾受 IK 可达范围限制，wPlace06Play、wCarry06Play、wRefine06Play 保留失败，配合转腕才完成，未放宽 IK 与抓握授权阈值。右腕及小直径完整取放不能由这两次成功推定。
- 已修复的研发反例 · wTip06Play、wTouchFixed06Play 中静态触点在执行器注册时被重置，改为注册后固定该标志，wTouchAnchor06Play 3/3。wAdl06Play 的在写日志读取冲突改为非深度事件缓存导出。wExport06Play 圆柱起点不可达，改为固定沿用原杯区。wBlock06Play、wGrip06Play 指尖尚有间隙，独立调整 36 mm 方块的手型提示后 wCross06Play 1/1。未关闭道具重力和碰撞。
- BLOCKED · 没有本轮授权的现场眼动、真实手套、真人或临床复核。手套只支持单列原摘要，未同步采集。未控制实际设备，EEG 回放保持独立。
- NOT RUN · 全部 18 次/手、方块两侧完整重复、三直径各 5 次/侧和人员盲评、独立播放器与 PICO 真机回归。需要复核伸距、时限、接触与稳定阈值、人体可及性及干扰物难度。当前不能推断辅助改善或任何临床结论。
