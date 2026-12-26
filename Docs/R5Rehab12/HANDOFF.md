# R5 交接与隔离边界

先看 [本地验收](../../LOCAL_VALIDATION.md)、[状态表](STATUS.csv) 与 [实跑报告](TEST_REPORT.md)。本次只写 `ZZX0109/UnityGame-for-BCI` 的 `r5/rehab12`。上级 `BCI-Game` 的 Game04 指向此仓库，未改上级子模块指针。实际基线 `6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5`。原有 R3/R4 分支与 Game01–03 保持原状。

## 接入点

| 路径与核对来源 | 字段及当前行为 | 尚需核对 |
|---|---|---|
| VR08 `ea388f5e3987a3b3060b13d9daa783ed48b2bf03` 的 BareHandDualArmRig.WriteContactFrame | `read arms` 检查同帧左、右顺序、dynamicSequence、receivedTime 秒、valid、isRigidOrigin、trackingToWorld。读取 XR Hands 1.4 的 Wrist、ThumbTip、IndexTip，首对腕定身体中线。用指距估计开合，只输出汇总 | 目前仅消费严格同步片段；错序、失追、间隔超 150 ms 会拒绝，需要显式重新选中立片段。核实模型骨架 bind 轴及校准 |
| R4 `c0df6f24f4b0a9e9574c9973389dc5d15b23fec6` 的 InspireG2/Runtime/MotorProtocol.cs | `motor.py` 在临时目录直接编译原 MotorGate 与该提交 SDK Protocol.cs。先验证完整文件，再按 25 ms tick 分组。右手、停止、来源、质量、预测和决策独立。外部文件按 REST 至 STOP 校验 | 整合时从 MotorSession.Step 后读取 Gate.Last、Decision、AppliedMs、Stopped。STOP 先行，禁止接重复 CLOSE。保留 nl-lab/1 历史与三模型原入口。R4 真实记录、手部模型与 EEG 未运行 |
| Eye 01 `d5572b040a53f6d5877c1ba3de3bef95ad294543` 与当前基线 Assets/NeuralifeEyeTracking | 单独的 Neuralife.Rehab.Eye 程序集引用基线 GazeSensor。世界射线只转一次。分别核对 InputTime 与应用内毫秒，重复帧不积累驻留。OpenXREye、HeadDirection、SimulatedMouse 单列 | 新场景显式挂 EyeBridge，设置传感器、投影相机和身体原点，测试视口标定与权限。未配置时只能使用主动选择的仿真入口 |
| R3 桌面基线的 PhysicalGrasp/AssessmentTrial.cs、AssessmentTransfer.cs | `read assessment` 对单一 assessment/06.1 试次检查 session、trial、seq、time、objectId、quality、Contact/Lift，输出两事件的时差。Reach.GraspEvent 只接受目标相符且在范围内的事件 | 需在本地将目标 ID 映射至真实任务，把共时钟腕点与事件放到同一试次。仅有事件不推断运动质量 |
| 基线 PhysicalGrasp/LowerBody/LegChain.cs | 原 LL01 有 pelvis 参考、thigh/calf/foot/ball 链，髋膝踝趾角度受限。M01 采用相同背屈 −45° 至 25°、内翻 −18° 至 30° 及左右约定。跟、前掌为独立虚拟接触点；缺趾输入时 toeDeg 为空 | M01 不修改 LL01 Transform。骨盆和膝仅为示意，接触不是足压；需核实真实踪迹或 LL01 关节读取，停用后验证关节还原 |
| Orbit `18e6d51f0f81e0213379c571380bbc20fdeb1ecf` 的 TrialRecorder.drive.csv | `read orbit` 使用 trial_id、input_source、t_us / 1000、valid、authorized、x_m、z_m、yaw_deg，只累计连续有效段。时间戳为步开始，位置为步后。地图未配准时路径比值为空 | 另在该分支跑 `-testFilter Neuralife.Wheelchair.Tests`。R5 只在自己的地图计算带宽度约束的最短路，不能据此给原轮椅地图评分 |
| M11、M10 | `read emg` 读取归一化单通道激活包。Face.Track 接受已获许可的五组空间点和同步头姿。原始生理数据、相机输入和个人资料均未采集 | Elena 与 RH5 配置已另行映射。原场景三手模型、肌电标定和授权相机均须独立验证。只允许虚拟及授权只读来源 |

## 可重复命令

以下命令从仓库根执行。导入模式只读本地文件。文件路径替换为已获授权的单会话片段，勿上传个人数据。优先执行合成测试。所有路径通过参数传入。

```bash
dotnet build Tools/R5Rehab12
python -B Tools/R5Rehab12/test_readers.py
dotnet run --no-build --project Tools/R5Rehab12 -- read arms /data/paired.jsonl
dotnet run --no-build --project Tools/R5Rehab12 -- read assessment /data/one-trial.ndjson
dotnet run --no-build --project Tools/R5Rehab12 -- read orbit /data/drive.csv
dotnet run --no-build --project Tools/R5Rehab12 -- read emg /data/activation.jsonl
git fetch origin r4/bci-motor-control-lab
python Tools/R5Rehab12/motor.py .
python Tools/R5Rehab12/motor.py . --origin recorded --input /data/authorized.motor.jsonl
```

EMG 样例为 `{"tMs":0,"appliedMs":10,"valid":true,"activation":0.35}`。只对本地同步时钟计算差值。必须严格递增，丢失、过期或非有限值锁止。文件导入不向执行器发包。拒绝时输入检查返回非零或显式无效标志，禁止自动切换预设输入。

## 整合顺序

1. 先创建独立本地工作树，重测基线，再按 M02、M12、M08 开始复查。模块入口和独立 Core 代码为同一套。需要撤回某一项时同时检查 Catalog、Launch、Adapters、Scenarios、测试和引用，避免只删除一个类留下悬空引用。
2. 仅在对应 R4 检出中执行 `python Tools/BCIMotorLab/run_csharp.py` 和 `python Tools/BCIMotorLab/regression.py --urdf <授权右手URDF>`。原 Unity 程序集为 Neuralife.InspireG2.EditorTests 和 Neuralife.InspireG2.PlayModeTests。Eye 01 在对应分支执行 `python -B -m unittest discover -s Tools/EyeTracking`，Unity 过滤 Neuralife.EyeTracking.EditTests 和 Neuralife.EyeTracking.PlayTests。未整合的 HandSync、O/T/H 先核实类型、原测试入口和资产许可，不从远端整支覆盖。
3. 运行新旧入口时保留单一 Unity 物理步进。R5 的独立刚体夹具在 PlayMode 测试中运行。实际模型、时钟或设备不同，应重新校准并保留失败记录。没有设备时保留待验证状态。
4. 由本地负责人决定逐项整合，未签收前保持独立分支。本轮未创建合并、发布包或外部设备连接。
