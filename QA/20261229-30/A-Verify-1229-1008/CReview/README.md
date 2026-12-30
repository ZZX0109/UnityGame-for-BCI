# E50 选择性接入核对

2026-12-29 10:32:24 本机时间。固定来源见 [revisions.txt](revisions.txt)、[sources.csv](sources.csv)。原文及必要差异保存在本目录，原工程、Unity 和 Git 状态均未改动。这里的检查不含 Unity 编译、运行和人体体验。

| 比较点 | 范围 |
|---|---|
| A 初版接入 | 0f63dcec6f70bf917a9d6eb11ba9e016f670cb73，含 C 的 3d60510de42f127a434c796092aea009914dd78c |
| C 已提交 | 7cd93857405b4b62e7c3df61b4d990a84f1f42e1 和 c44286101e4cb3db3f7aa78d3b2ebaf77d024a01 的模型、配套遮蔽数据、驾驶员挂点、细节、门宽、扫掠、连续停车和测试。引入 25 条 Assets 与 2 条 Design |
| C 当时本地变动 | 7 条修改和 14 条新增，含 E50Station、CupPadContact、PhysicalCup、TrialRecorder、TrialReplay、E50Series、WheelchairIndoor 与测试及 meta。只按快照归属，不把这些列入 C 已提交结果 |
| 唯一需合成的文件 | ChairCollisionGuard.cs 使用 C 的分部类、首碰与诊断、零运动接触，保留 A 有限步长拒绝、直线和原地转向兼容及复合圆弧积分。运动段按 E50Sweep 选择 C 的 BlockedStep 或 A 的原 Clear。DifferentialDrive.cs 的 dt 检查、E50Selection.cs、A 菜单和构建不在导入范围 |

## 执行方式

从工作区根目录运行 `python -B A-Verify-1229-1008/CReview/apply.py` 仅核对。A 整合负责人确认 Opt 已退出后才可在命令末尾加 `--apply`。脚本不启动 Unity，不改 Git，不读取变化中的 E50。核对分支、已接入祖先、[清单](manifest.csv) 的固定摘要、目标清洁状态、修改前字节、快照、GUID 和对应资源。初次预检通过 48 条，其中 19 个既有、29 个新增。若任一文件发生变更，先重新审查，不要强制覆盖。

[paths.txt](paths.txt) 只含这 48 条。提交前应对该清单逐项检查，单独保留本地回退提交。原始 19 文件字节在 before，C 的相应旧 Git 文件在 base，C 新来源在 source，待接入文件在 candidate。集成版必须记录整合后的自身提交。

## 交互和回归

- C 的 Current 仅供读取。进入前检查同一会话、已停车、数据新鲜、无驾驶授权。以场景中未激活的独立根节点调用 TryEnterTask，不能带摄像机、音频监听或 XR Origin。只有成功后取得的新 epoch 且 fresh、docked 和 driveLocked 均真，才代表桌面已锁定。结果只通过 IStationTask 交回，不得从外部恢复驾驶。使用 station-index.ndjson 对照驻车、结束、重新授权和首次非零运动。
- E50StationRoundTrip 覆盖 completed、failed、focus、expired 和 timeout。合成任务发出旧 session、旧 epoch、手未空或 pending 时仍应锁车。E50PreviewMenuTicketIsOneShot 复查编辑器单次车型。E50SweepTests 检查薄障碍、转向、静止接触、首碰和连续停车，另复跑 Opt 原本的无效步长、圆弧、Orbit 历史轨迹。
- 杯子接触要求 PhysX 原始支撑证据，新增包围盒校验只排除失效历史接触。E50OriginalCupContract、MultiBatch、MultiBatchInterrupted 检查原条件。默认进给仍为 387−265＝122 步，默认指向中心。E50CenterProbe 的 385/388 步为已知越界保护，不能记作三杯完成。386/387 步和 E50VisiblePointProbe 的偏移点应分列。E50ParkingGeometry 为几何扫描，不能作为实抓结论。
- 独立版本的原始输入、真机和构建包均不包含在导入里。现场模型与硬件未标定。
