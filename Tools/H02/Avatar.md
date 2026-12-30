# LL01-H02 人体运动操作卡

## 桌面演示

1. 在 Unity 2022.3.62f3c1 打开本工程，选 **Neuralife → LL01 → H02 → Open studio**，进入 Play。也可以直接打开 [H02Studio](../../Assets/LL01H02/H02Studio.unity)。人物在 Play 后实例化，初始为女性站姿。
2. 选择男女体型和动作，拖进度条或按空格播放。单腿动作可以换侧。右键拖动旋转相机，滚轮缩放，Tab 收起面板，Home 回到站立。逐项查看全身、脸、手、膝和足部，在中性光、医疗展示光和环境色光下对比。自动 LOD 可切到固定层检查接缝。
3. 「关节调节」可分侧设置七轴。高度条显示两脚最低点相对世界水平面的毫米数。步行使用双足 IK，自由调角允许脚穿过地面。身高和相对腿长需点「应用标定」生效。程序不连接实体设备。

## 接口与坐标

[Female.prefab](../../Assets/LL01H02/Prefabs/Female.prefab) 和 [Male.prefab](../../Assets/LL01H02/Prefabs/Male.prefab) 使用原生 FBX 骨架。根组件为 [AvatarRigAdapter](../../Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody/H02/AvatarRigAdapter.cs)，子对象保留 `HumanSkin`。根节点以米为单位，+Y 向上，+Z 向前，人物左侧在 −X。父节点保持单位缩放，可平移和绕竖直轴转向。

| 功能 | 用法 |
|---|---|
| 初始与比例 | `Initialize()` 可重复调用。用 `Calibrate(1.76f, 1.02f)` 按原 LL01 范围标定身高和腿长。每次从导入站姿重算，两侧分别测量骨长。 |
| 原 LL01 身体输入 | 赋值 `InputSource`，由 LateUpdate 调用 `IBodySource.TrySample`。输入失效会回到中性位，`InputValid` 为 false。直接驱动时先清空 `InputSource`。 |
| FK 与 IK | `Apply(H02Frame, H02UpperBody)` 接收原 `BodyCommand`。FK 用度数。IK 设 `ik=true`，左右踝目标为站姿踝点加 `leftOffset`、`rightOffset`，单位米。双锁定 FK 对两踝做平均平移补偿。 |
| 上肢 | 左右 `H02ArmCommand` 提供肩前摆、外展、肘角增量、腕部局部旋转。头部角度在站姿坐标系给出。原手指骨保留，当前没有手指追踪输入。 |
| 表情与修形 | `SetExpression("Blink.L", 1)`、`SetExpression("Smile", .5f)` 从 0 到 1 控制存在的通道。各层实际保留项见 `shapes.csv`。膝屈、髋屈、踝背屈由求解后的关节姿态驱动修形，导入时所有滑块清零。 |
| 复查动作 | `ApplyTrial(index, t, right)` 使用 [H02Motion](../../Assets/VirtualHand/Experiments/PhysicalGrasp/LowerBody/H02Motion.cs) 的 14 组动作。索引 0–13，相位 0–1。11 是步行，13 的末帧请求膝屈 200°，应实际应用 130°。 |
| 读数 | 0 为左、1 为右。用 `HasFk` 区分 FK 和 IK，`Requested`、`Actual`、`Mask` 只解释 FK 帧。`ContactSensor.Measure(side, out lowest)` 返回 LOD0 蒙皮足底。外部主动移动整个人物后需先 `RefreshSoles()`。 |

髋、膝、踝、趾分别映射 `thigh`、`shin`、`foot`、`toe`，侧别后缀为 `.L` 和 `.R`。肩、肘、腕为 `upper_arm`、`forearm`、`hand`。每条腿在标定坐标系建立单独代理链，由原 `LegChain` 求解后映回原骨架。直接父子顺序、非共线站姿膝和有效蒙皮为导入前提。每顶点最多四个影响骨，旧 LL01 场景与两套原 Prefab 均保留。

## 复核与边界

FBX 或贴图变化后，先用 **Neuralife → LL01 → H02 → Rebuild prefabs and studio** 重建。批处理用 `-batchmode -quit -executeMethod Neuralife.LowerLimb.Editor.H02Build.BuildAndAudit -h02Output`，最后传全新绝对目录。已有 Prefab 只做检查时将方法换为 `H02Build.Audit`，保留完整命名空间。EditMode、PlayMode 分别筛选 `H02Avatar`。

- `joints.csv` 含关节中心、站姿旋转、骨长和局部轴。轴来自模型站姿约定，没有通过医学测量标定。
- `lod.csv`、`materials.csv`、`shapes.csv` 列出导入三角面、材质贴图、UV、权重和形变通道。皮肤的边缘透光采用实时近似。环境色光采用三色环境光与方向光，不能代替现场实景验收。
- `h02-feet.csv`、`h02-summary.csv` 对各体型分别采样 23 条轨迹，每条 61 帧。以 Unity BakeMesh 的真实变形结果核对足底探针。每个连续支撑窗跟踪站姿最低点、足跟及前掌三个固定材料点，步行扣除跑台行程。核对支撑穿地 ≤2 mm、最大平面漂移 ≤5 mm。腿部中心线重叠仅为提示，衣物和头发需另做网格相交检查。
- `Neuralife.LowerLimb.Editor.H02Build.ExportSurface` 在同样的批处理参数下另存 LOD0 几何，每个动作取 0、15、30、45、60 帧。每个文件按小端依次写入顶点数与三角形数（int32）、世界顶点（float32 三元组，米）及索引（int32 三元组）。
- 编辑器通过不代表 PICO 性能通过。设备测试见 [真机采集说明](Perf/README.md)，人体外观、衣物变形和临床适用性需要各自验证。
