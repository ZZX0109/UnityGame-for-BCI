# C → A · E50 集成差异与旧版资产核对

## 选用的车和第一次启动

使用专属工程 `E50`、Unity 2022.3.62f3c1、分支 `feature/e50-sim-20261228`。停止 Play 后选 **Neuralife → E50 → Preview in virtual wheelchair**。编辑器菜单设置一次性 `Neuralife.E50Once`，下次普通 Play 仍可能显示 Orbit。Windows 用 `--e50` 直达，或在虚拟轮椅页停车、回中、未握杆且未授权时按 F6 切换，切车重新载入场景。首次确认 HUD 的 E50 和未标定提示，录制后在 `session.json` 核对 `modelId=E50`、`revision=e50-preview-1`、`source=placeholder`。历史回放优先采用存档车型。

`WheelchairIndoor.unity` 引用脚本 GUID `b4bd39e8c2a040ef91446a09abbc17d5`。运行链为 `WheelchairIndoor.Awake → ChooseProfile → SeatedDriver → E50Model.Build`，由车架、软包、轮组和控制器生成可动外观，配套本地 Resources 遮蔽数据与着色器。驾驶员和手部有单独资源。GLB 由编辑器导出用于对照，替换交付目录内的 GLB 不会改变 Unity 正在驾驶的对象。

|本机历史资产|顶点|三角面|材质|SHA-256 前 12 位|
|---|---:|---:|---:|---|
|E50-Delivery/E50Model/E50.glb|30,414|34,880|3|abc0a2a20ff4|
|E50-V2/Diagnostics/Draft/E50.glb|69,930|95,648|6|9de9b6fd11c2|
|E50-V2/E50Model/E50.glb|71,708|97,024|6|bfc742e7150a|

V2 正式导出与其 `Diagnostics/Geometry` 摘要一致，`Verification.json` 标记 `3d60510de42f127a434c796092aea009914dd78c`。当版 `EditV2.xml` 20/20，`PlayV2.xml` 65/65，均逐项复核 XML。初版和 V2 的历史交付清单各 341 项全符。这些数字仅描述既有文件。候选的 XML、烘焙包与构建另记。

本机 `E50-C-1229/Inventory` 包含 `Assets.csv`（时间、字节数、摘要、V2 源 blob 的 SHA-256、Git 状态、加载方式与许可线索）、`Geometry.csv`、`TestRuns.csv` 和 `Verification.csv`。源码快照包含开发中的新增或变更文件，Git 原文与 Windows 工作区的换行符可导致字节差异。检查范围限于 E50 工程的 Wheelchair 和 Design/Wheelchair、两次本机交付，以及下载目录中名称含 E50 的资料。该范围没有单独的新 E50 车身 FBX 或 .blend，现有 FBX 为 Orbit、RehabChair、乘员、附件及手部。未见经过授权的制造商 CAD 或带尺度的实物测量参照。保留现有项目制品、历史草稿与原始资料。手部署名按 [Elena](../../../Design/Wheelchair/Elena.md)，未确认的商业素材不得据此推定可再分发。

## 对照基点

本次开工远端 `git@github.com:ZZX0109/UnityGame-for-BCI.git` 的专项头与本地均为 `3d60510de42f127a434c796092aea009914dd78c`，初始工作区干净。远端统一版及双方 merge-base 为 `dd37fb1dfa4c0840642c12521e3835feb44036b8`。A 的本机 `integration/neuralife-preserve-1228` 为 `c2e3df271357d4126c07853a102720fa6b491272`，本次远端 heads 未列出该同名分支。本机 `E50-C-1229/Baseline` 留存开工快照。A 后续分支移动时请重新对照。

下表以共同基点为起点。增删数仅对应上述 A 与 V2 两个 Git 快照。候选从 V2 继续开发，未直接修改 A 的工程。

|文件|A|C 的 V2|集成时保留|
|---|---|---|---|
|Wheelchair/Runtime/ChairCollisionGuard.cs|无变更|+64|C 的分部类、门宽投影、包络、诊断及候选 E50Sweep。保留原 Orbit 和历史几何路径，复跑停车、门宽、复合移动及静止接触。|
|Wheelchair/Runtime/DifferentialDrive.cs|无变更|+24 −5|按车型选择五档响应、回中和有效性保护。同步 E50Profile 与 E50Dynamics，复跑旧回放和无效输入撤权。|
|R6/Editor/UnifiedBuild.cs|+13|+3|A 保留 Dashboard、菜单、Signal 脚本及构建修订来源检查。合入 C 的临时 1.0+全长 SHA 版本，结束后恢复原值。|
|R6/Shared/UnifiedDesk.cs|+20 −4|+6|A 保留 EEG Studio、菜单测量与字体。C 的 --e50 和 --wheelchair-replay 按场景路径查找索引，避免写死位置。核验 F1 回退。|
|Docs/Integration/QUICK_START_CN.md|+6 −2|+1 −1|A 的发布目录和总入口保持不变，轮椅行补充 F6 重置、预览状态及 C 的入口链接。|

## M06 与程序集

新增的 [E50Route 离线练习工具](../../../Tools/E50Route/README.md) 复用 M06 去程，单独对照作答与室内真实仿真日志。它位于 Tools 下，无 Unity 运行时引用，不改变 M06 原始计分。

`Neuralife.Mobility` 单独声明于 Wheelchair/Geometry，禁用引擎引用及自动引用，只共享 `ChairFootprint`。轮椅和 `Neuralife.Rehab` 的 asmdef 分别引用这个程序集，彼此无反向依赖。R5 的命令行工程 `Tools/R5Rehab12/R5.csproj` 直接编译同一几何源文件与 Core。移入 A 时连同 Geometry、.meta、两处 asmdef 引用、`Core/Navigation.cs`、R5.csproj、M06.cs 与 [M06 说明](../../R5Rehab12/M06/README.md) 一并核对。上述依赖从 V2 沿用。

M06 只按中心对齐的直线门宽做图上决策，单侧余量为 (开口 − 车宽) / 2。E50 配置宽 0.64 m，0.64 m 及以下属接触，0.65 m 几何有余但不足 M06 每侧 0.05 m 的策略要求，0.74 m 达到要求。实际进门还要看转向、轨迹、后悬和扫掠接触，详见 [碰撞审计](CollisionAudit.md)。

本次在专属工作树运行 `dotnet run --project Tools/R5Rehab12 -- test M06`，.NET SDK 10.0.403，运行时 10.0.14，目标 net8.0，`DOTNET_ROLL_FORWARD=Major`。首次隔离还原遇到 NU1301。复用原依赖的 --no-restore 复验与本机常规命令重试均返回 0，分别为同一批 100 项断言。记录在 `E50-C-1229/Candidate/M06/NoRestore.log` 和 `Retry.log`。评测使用合成数据，不含实机或人工测试。
