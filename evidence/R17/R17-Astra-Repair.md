# R17 Astra 集成与修复

## 分支与依赖

- 集成分支 `codex/virtual-hand-cycle01-r17-integration`。从 R16 冻结基线 `e9a30c710f32e0d7acf1cc163eee62a8a7867d28` 分出，修复在此前的本地 R17 提交 `493ffd2` 上向前提交。
- Astra H09 使用 `b026822b34394cb25fc307a97db025b8ebdc4770` 的目标、采样与几何场景。H01 沿用 `da3b8b1d9bf2d7072ac131aae679d4afa9d009d6` 的完整骨骼与蒙皮清单。
- Astra H10 从 `8ed6e7540fa200c4a0e8c58ba790e85aac48d717` 取两个场景、同一个 Recorder、构建工具、NDJSON 和用例。GLM 原分支和验收证据保留。集成树移除了两套旧诊断记录器、导出入口和对应测试。

## 当前可运行内容

| 任务 | 当前交付 | 可复核证据 |
| --- | --- | --- |
| GLM-H09-151 | 四类解析表面、实际 Elena 蒙皮和对象/掌心局部几何 | `GraspGeometryLab.unity`、`GraspGeometryLabTests`、40 行几何记录，其中 14 行满足设定距离阈值 |
| GLM-H01-151 | 两份完整骨骼树、138 组 per-renderer 原始 BindPose 与骨骼索引 | `ElenaSkeletonExporterTests`、两次导出文件哈希一致、独立 GLB 核对 |
| GLM-H10-151 | Elena 双手掌参考帧下的平移回放和指标 | `PalmTranslationLab.unity`，7 条轨迹、77 行有效 REPLAY 数据 |
| GLM-H10-152 | 球体与带标圆柱的相对旋转回放和可观测性标注 | `PalmRotationLab.unity`，7 条轨迹、77 行有效 REPLAY 数据 |

在 Unity 中打开 `Assets/VirtualHand/Experiments/PalmManipulation/` 下任一 H10 场景后进入 Play Mode。切换 `previewTrajectoryIndex` 可以选择轨迹。场景实例使用实际 `FirstPersonHands`，通过已存在的采样器读取两只手的 `hand.R_02`。H09 和 H10 共用刚性掌心坐标实现，在位置计算中排除 Elena 的镜像及模型缩放。H10 按轨迹、样本、Epoch 和时间戳匹配双方位姿，且保留场景对象 ID、米制单位和 REPLAY 来源。独立复算的最大全集误差低于 5e-8 m 和 1.1e-7 rad。

真实 PlayMode 暴露了两处生产预制体与回放的冲突。蒙皮采样器曾尝试刷新受写入权保护的骨骼缓存，现直接读取已有网格和骨骼引用。控制器、腕部和 Host 启动逻辑曾隐藏实验手或重新启用 Router，现由场景实例覆盖隔离，保留对原预制体的链接。H10 的 PlayMode 测试检查两手实际可见、回放推进、停止还原及重新启用后继续推进。

## BindPose 复核

`Tools/verify_elena_bindposes.py` 直接读取原始 GLB 的 `skins[0].joints` 和 `inverseBindMatrices`，按项目 glTFast 6.13.1 的 X 轴反射将源码矩阵转换到 Unity 坐标。138/138 组的源关节顺序和 Float32 矩阵与两手 Renderer 导出一致。左右手 prefab GUID 不同，引用同一个源 Mesh。源 GLB 默认节点的闭合关系 `jointWorld × inverseBind = meshWorld` 只有 2/138 组在绝对阈值 `1e-5` 内，当前 prefab 上的独立复算也只有 2/138 组匹配。矩阵分量的差异已逐条分类。默认节点和当前实例都不足以还原作者当时的完整场景姿态。四份源资产的 SHA-256 均匹配，两手的原始矩阵保留为各自 Renderer 索引记录。

逐索引证据见 [BindPose-Source-Verification.json](BindPose-Source-Verification.json)，残差分类见 [BindPose-Divergence-Review.md](../../Assets/VirtualHand/Exports/ElenaSkeleton/BindPose-Divergence-Review.md)。

## 权限与后续任务

生产写入仍由 `HandInputRouter` 负责。[`JointCommandComposer` 接入审查](JointCommandComposer-Integration-Review.md) 维持原裁决，待 Router 掌管每手状态和 Epoch 重置后接入。生产 `VirtualHandHost` 的测量及时效门禁保持生效，`BimanualGraspCoordinator` 是生产物权拥有者，`BimanualCoordinator` 保留事件顺序验证职责。几何导出的 `contact_validity` 是阈值标签。回放场景没有生产物权输入和物理 Joint。

`GLM-H09-101`、`GLM-H10-101`、`GLM-H10-102` 的剩余目标分别为手指驱动抓握、指间传递、手指驱动旋转及失败恢复。这些任务应使用统一采样与抓握链。独立证据仍需覆盖接触、Epoch 撤销、对象唯一归属和真实硬件。软件回放证据适用于上述实验场景。

## 复现

Unity 版本为 2022.3.62f3c1。证据表及实际退出码见 [测试记录](R17-Astra-Tests.md)。以下命令在 R17 项目根目录执行，`<Unity>` 替换为 Unity.exe 的绝对路径。

```powershell
& <Unity> -batchmode -force-d3d11 -projectPath $PWD -quit -executeMethod Neuralife.VirtualHand.Editor.GraspGeometryLabBuilder.BuildScene -logFile build-geometry.log
& <Unity> -batchmode -force-d3d11 -projectPath $PWD -quit -executeMethod Neuralife.VirtualHand.Editor.PalmManipulationLabBuilder.BuildLabs -logFile build-palm.log
& <Unity> -batchmode -force-d3d11 -projectPath $PWD -quit -executeMethod Neuralife.VirtualHand.Editor.ElenaSkeletonExporter.ExportFromCommandLine -logFile elena-export.log
python -B Tools/verify_elena_bindposes.py --output bindpose-source.json
& <Unity> -batchmode -force-d3d11 -projectPath $PWD -runTests -testPlatform EditMode -testResults EditMode.xml -logFile EditMode.log
& <Unity> -batchmode -force-d3d11 -projectPath $PWD -runTests -testPlatform PlayMode -testResults PlayMode.xml -logFile PlayMode.log
```
