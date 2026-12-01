# Neuralife R17 统一集成

## 分支与来源

| 用途 | 版本 |
| --- | --- |
| 集成分支 | `codex/virtual-hand-cycle01-r17-integration` |
| 冻结 R16 基线 | `e9a30c710f32e0d7acf1cc163eee62a8a7867d28` |
| 本轮修复起点 | `259ea6125b76beded449734e8637c255992c3f0a` |
| Astra H09 蒙皮采样与几何场景 | `b026822b34394cb25fc307a97db025b8ebdc4770` |
| Codex H01 骨骼与蒙皮绑定导出 | `da3b8b1d9bf2d7072ac131aae679d4afa9d009d6` |
| Astra H10 掌内平移与旋转场景 | `8ed6e7540fa200c4a0e8c58ba790e85aac48d717` |

## 代码修复

| 文件 | 实际行为 |
| --- | --- |
| `GraspGeometryTarget.cs` | 盒角外侧投影落在正确的表面点。盒角、圆柱边缘和平面边缘即使只有微米级偏移，也按实际偏移计算单位法线。 |
| `BimanualCoordinator.cs` | Held、Up 和 Cancel 共用活动轨迹校验，要求同手同指、相同物体且事件时间不早于 Down。单手撤销按手指顺序生成独立 ActionSequence，真实 H08 Sequence 水位保持独立。 |

## 当前交付与权限

| 黑板任务 | R17 软件交付 |
| --- | --- |
| GLM-H09-151 | `GraspGeometryLab.unity` 读取真实 Elena 蒙皮。一个 `GraspGeometryTarget` 投影四类表面，一个 `ElenaSkinContactSampler` 提取指尖蒙皮，一个 `GraspGeometryExporter` 生成 REPLAY 数据。R16 的 `GraspLabGeometry` 管理抓握可供性模板。 |
| GLM-H01-151 | v2 骨架清单保留左右手各 84 个 Transform、各 69 个原始绑定以及 Renderer 与 Mesh 身份。138 组矩阵及四份源文件哈希复算一致。136 组当前姿态残差逐索引记录，原始绑定值保留。 |
| GLM-H10-151 | `PalmTranslationLab.unity` 用真实双手 Prefab 回放 7 条软件轨迹，输出 77 条米制平移记录。 |
| GLM-H10-152 | `PalmRotationLab.unity` 共用同一个 Recorder，输出 7 条轨迹的 77 条姿态记录，保留球体和圆柱的几何可观测性信息。 |

H09 和 H10 共享刚性掌心坐标。H10 按轨迹、SampleId、Epoch 和时间配对，记录 ObjectId 与 REPLAY 来源。生产控制路径由 `HandInputRouter` 独占，`BimanualGraspCoordinator` 管理物权，`BimanualCoordinator` 校验轨迹顺序。真实 H08 事件的序号必须保留原值，同物体重开时校验器同时用 Down 时间检查事件归属。物理约束保持关闭。真机追踪、物体测量、主动手指驱动、实时接触与 Epoch 撤销联动仍需独立验收。

导入顺序、场景操作和资产来源见 [Astra 集成记录](R17-Astra-Repair.md)。逐绑定证据见 [BindPose 差异复核](../../Assets/VirtualHand/Exports/ElenaSkeleton/BindPose-Divergence-Review.md)。Composer 保留为独立模块，接线条件见 [生产控制路径审查](JointCommandComposer-Integration-Review.md)。重用与删除决定见 [冗余审计](RedundancyAudit.md)。

## 回归证据

Unity 2022.3.62f3c1。三项新增断言在修复前复现失败，修复后两套定向类共 27/27 通过。全量回归以保留原场景文件的集成树重新执行。

| 验证 | 已通过 | 退出码 | 证据 |
| --- | --- | --- | --- |
| 冻结 R16 EditMode，既有复跑 | 471/471 | 0 | [NUnit](r16-editmode.xml)、[原始日志](r16-editmode.log) |
| 冻结 R16 PlayMode，既有复跑 | 81/81 | 0 | [NUnit](r16-playmode.xml)、[原始日志](r16-playmode.log) |
| 本次 R17 EditMode | 508/508 | 0 | [NUnit](repair-20261202-EditMode.xml) |
| 本次 R17 PlayMode | 83/83 | 0 | [NUnit](repair-20261202-PlayMode.xml) |
| H09 场景重建与数据导出 | 40 行 NDJSON 逐字节不变 | 0 | 本机 `rebuild-geometry.log` |
| Elena 源资产核验 | 138/138 个绑定，4/4 个源资产哈希 | 0 | [逐绑定证据](BindPose-Source-Verification.json) |

按 NUnit 完整用例名核对，冻结 R16 的 471 个 EditMode 和 81 个 PlayMode 用例均保留。相对修复前 R17 新增 4 个 EditMode 用例，并强化已有双手撤销用例。每次运行的命令、退出码、NUnit XML 和原始日志保存在项目根目录相邻的 `../r17-repair-validation-20261202`，其中最终运行的文件以 `final-` 开头。

```powershell
# 在 R17 项目根目录运行，$unity 指向 Unity.exe。
& $unity -batchmode -force-d3d11 -projectPath $PWD -runTests -testPlatform EditMode -testResults EditMode.xml -logFile EditMode.log
& $unity -batchmode -force-d3d11 -projectPath $PWD -runTests -testPlatform PlayMode -testResults PlayMode.xml -logFile PlayMode.log
python -B Tools/verify_elena_bindposes.py --output bindpose-source.json
```
