# Neuralife A1：控制代码与资产 SHA 对账

审计日期：2026-12-08
审计状态：OPEN。GLM-H05-104 的精确验收 SHA 已与独立回执对上，但其公开任务分支仍停在基线；GLM-H01-103 仍为 REVIEW_PENDING，A1 未关闭。
方法：本地 Git 对象/树、公开 GitHub API、固定管理提交。未改 H02-110 工作树；本轮未运行 Unity。

## 固定基线

| 用途 | 仓库与 SHA | 核验 |
| --- | --- | --- |
| 生产 | ZZX0109/UnityGame-for-BCI @ a0fb6473cadd44de2255b57c502783893540dea2 | 公开 GitHub 可读取 |
| 追踪 | ZZX0109/UnityGame-for-BCI @ 50a69610f9e31c1f588e11db49360a1c883a38ef | 公开 GitHub 可读取 |
| 管理 | ZZX0109/BCI-Game @ 1cb689992dc5201bf4270dc0ecc9c94c66c58833 | 公开 GitHub 可读取 |

追踪参考与生产提交没有共同祖先：本地 merge-base 为空，GitHub compare 返回 404 No common ancestor。故以各自文件树 Blob SHA 对账，不能直接把追踪分支当成生产分支合并。

## R20 组件与 Elena 资产

以下是生产提交 a0fb6473 的 Git blob SHA-1。

| 组件/资产 | 路径 | Blob SHA |
| --- | --- | --- |
| HandRigDriver | Assets/VirtualHand/Scripts/Runtime/HandRigDriver.cs | 32bfc301ab455808d780efe25d8c019c933d413a |
| VirtualHandHost | Assets/VirtualHand/Scripts/Runtime/Integration/VirtualHandHost.cs | b659eb2fe30e04d4dc2e04d10729fe68cee916ea |
| HandInputRouter | Assets/VirtualHand/Scripts/Runtime/Input/HandInputRouter.cs | 9390208ce888095176a58330a4b23680b70f560f |
| JointCommandComposer | Assets/VirtualHand/Scripts/Runtime/Control/JointCommandComposer.cs | 589b6b7089e2a494c672cbd9dd8750c09b6ad583 |
| HandJointRetargeter | Assets/VirtualHand/Scripts/Runtime/Tracking/HandJointRetargeter.cs | b2084d2176ae4c5f2acf635419f2de142397de19 |
| SeatedArmSolver | Assets/VirtualHand/Scripts/Runtime/SeatedArmSolver.cs | 4bfae8819ddfcdf9f7e4424195b11158081b25f7 |
| HandSynergyDecoder | Assets/VirtualHand/Scripts/Runtime/Control/Synergy/HandSynergyDecoder.cs | 8c90d6493679216f8ccbd095d34060dd648487ae |
| HandSynergyInputProvider | Assets/VirtualHand/Scripts/Runtime/Control/Synergy/HandSynergyInputProvider.cs | f4b9276ecb1538e2188e142bcaeb2fa0ba473fdb |
| FingerContactStateMachine | Assets/VirtualHand/Scripts/Runtime/Interaction/FingerContactStateMachine.cs | af97975c83bdf38ccab55cc1fa9de52036d72808 |
| BimanualGraspCoordinator | Assets/VirtualHand/Scripts/Runtime/Interaction/Grasp/BimanualGraspCoordinator.cs | 57a4eecdbc8a09f9a217f0fccc51f4d26fb028b9 |
| Elena 左 Prefab | Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_L.prefab | a0f47ee84465221cf2999b58e8b9767983a22f52 |
| Elena 右 Prefab | Assets/VirtualHand/Prefabs/ElenaFF/ElenaHand_R.prefab | f5d40d4e9fc2931cf0756fc57b5bf63a4ca6b0a7 |
| 左骨架导出 | Assets/VirtualHand/Exports/ElenaSkeleton/Elena_Left_Skeleton.json | 80c252445c3dd7d7aaee30088c075e6f8f2be7b1 |
| 右骨架导出 | Assets/VirtualHand/Exports/ElenaSkeleton/Elena_Right_Skeleton.json | 9b5baec0c34838c639362ce763262708605bc0f5 |
| 骨架映射 | Assets/VirtualHand/Exports/ElenaSkeleton/Elena_Rig_Mapping.csv | 4ce1e1e982a9d0f3a888fc194a80d8c35df68aa9 |
| Native rig profile | Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset | 049a45866c08af30d5ebc2960c0022fe26110007 |

R20 不包含 StreetTrackedHands、FingertipIkPoseProvider 或 AnatomicalWristMotionMapper。

### 实际 GLB 权重核对（2026-12-08）

对生产基线的 `ElenaHand_R.glb` 做了独立只读解析：Git blob `0847a240524bf97e11ae9ff532d6109817229413`，文件 SHA256 `3eb51d0b612fb4b5f3b63c9e32ac145be191abcfd38ca7d3c5cf4fe0a7ee2d58`。该 blob 与 H01 审查工作树相同，网格源、69 个 skin joints、单 primitive、16,330 个顶点。`hand.R.001_011`（slot 14）没有正权重顶点；`hand.R_02`（slot 2）有 3,154 个，`pulse.R_01`（slot 1）有 2,619 个，后两者在 2,619 个顶点上均有正权重。

这修正了仅看骨名映射会漏掉的权重事实：生产 Retargeter 的 Palm 名称表指向 `hand.R.001_011`，而这个 GLB joint 没有直接蒙皮权重。H01 候选也用 `hand.R.001*` 作为 seam 掩码的 palm 槽，故在源 GLB `JOINTS_0/WEIGHTS_0` 中，其 seam 掩码为 0；`seamMax: 0` 不能证明非空 seam 区域通过。该审计只测源 GLB accessor，没有确认 Unity 导入后的骨骼槽顺序或 `BakeMesh` 结果，不能据此断言运行时控制无效。可复算脚本和 JSON 在 [H01 审查分支](https://github.com/ZZX0109/UnityGame-for-BCI/tree/codex/review-h01-103-source-freeze-20261208/evidence/reviews)。本次重新核验的最新公开管理检查点为 `BCI-Game/codex/virtual-hand@2c32d5a06c8359c7d8fe834ed096d4a35095d42e`；该提交的 `A_BLACKBOARD.md` blob `523526f8b78899d7c754bf4b4d036d3004613e8a` 仍将 H01 标为 `REVIEW_PENDING`。记录中的 72 小时 Unity 周期授权已于 2026-12-03 10:51:17 +08 结束且不自动续期，本轮没有运行 Unity。

## 追踪参考与控制链

50a69610 中相关文件的 Blob SHA：

| 组件 | R20 Blob | Tracking Blob |
| --- | --- | --- |
| HandJointRetargeter | b2084d2176ae4c5f2acf635419f2de142397de19 | cc16f92880404ef9283006aea92ff11a937936af |
| HandRigDriver | 32bfc301ab455808d780efe25d8c019c933d413a | 1ca7dc4dab14073ae3b4f8fa5232cd6980b29d50 |
| HandInputRouter | 9390208ce888095176a58330a4b23680b70f560f | 18e3e4d6cf70fda0f1d554fd8b1dac1f56eaa032 |
| VirtualHandHost | b659eb2fe30e04d4dc2e04d10729fe68cee916ea | c0a3e0b663dabeef2f23c4068c6253383e915af7 |
| SeatedArmSolver | 4bfae8819ddfcdf9f7e4424195b11158081b25f7 | 4bfae8819ddfcdf9f7e4424195b11158081b25f7 |

StreetTrackedHands 位于 Assets/StreetCrossing/Integration/StreetTrackedHands.cs，tracking Blob 为 658dea48713f7f7f0cbc0dc2e50d910a618d0df9。它直接调用 HandRigDriver.UpdateControls，并设置 WristBone.rotation；腕部还走 poseController.ApplyTrackedWrist。该代码不是统一授权 Router/Host 输入链的即插即用来源，生产复用前需改为向现有 Router 提交追踪输入。

R20 本身已有一个可注入的追踪数据入口，不能与上述 StreetTrackedHands 直接写 Driver 的旧链混为一谈。生产树 Blob：ITrackedJointSource.cs `5127cc2035c1d41a53978c20485bdbbfd633f697`、TrackedJointSample.cs（含 TrackedJointSourceSeam）`625a6ad54a95e86dcf8b5396e14dcef5fdbd82f3`、HandTrackingFrame.cs `a49bf6c2ec76df572c66fa63270404edbfac4d56`、XRHandsPoseProvider.cs `49ab9e1257a0ba4227cb0bc4d963c4f9488f6fd5`。

入口链为 `VirtualHandHost.SetTrackedSource` → `HandInputRouter.TrackedSource` (`XRHandsPoseProvider`) → `ITrackedJointSource.TryGetJoints` → `TrackedJointSourceSeam.BuildFrame` → provider 每侧消费/校验/滤波并调用 `HandJointRetargeter.FillControls` → Router `ApplySide` → `HandRigDriver.ApplyRoutedControls`。Router 在 `BindDrivers` 中独占认领左右 Driver，且同一更新 tick 每侧至多生产写入一次。故 A2 应沿用这条既有写入链，只改 Retargeter 和对应验证，不另建 Host/Router/Driver 写入器。

这只是包无关的 source seam，不是已接通的真实光学设备实现：`ITrackedJointSource` 暴露时间戳、运行状态、追踪原点、来源标签和每侧关节样本，但没有设备原始帧序号；可选 `ITrackedJointEpochSource` 只提供重启/重定位代次。`HandTrackingFrame` 也没有序号字段。provider 使用源时间戳拒绝重复/倒退帧，并用本地 `Accepted` 计数作为路由 revision，不能把该计数称作源设备序号。另，R20 的 `Packages/manifest.json` 和 `packages-lock.json` 均无 `com.unity.xr.hands`，`XRHandsPoseProvider` 的 `HAS_XR_HANDS` 宏仍被注释；其原生 XR Hands 分支为空桩。当前可审计的是注入源到骨骼控制的链，不能据此声称已完成真实光学追踪接入或真实人体测量。

## 26 关节、20 通道与 Elena 绑定

Retargeter 的 XR Hands 契约使用 Wrist=1、Palm=2、LittleTip=26；数组长 27，0 是 Invalid 哨兵。20 通道定义如下，左右两侧的 CSV 记录使用同一套 R 后缀骨骼路径：

| 通道 | 含义 | 骨骼绑定 |
| --- | --- | --- |
| 0–3 | 拇指 CMC、MCP、IP、对掌 | thumb_base.R_03；thumb_01.R_08 与 thumb_02.R_09；thumb_03.R_010；thumb_base.R_03 |
| 4–7 | 食指 MCP、PIP、DIP、展开 | index_01.R_017；index_02.R_018；index_03.R_019；index_01.R_017 |
| 8–11 | 中指 MCP、PIP、DIP、展开 | middle_01.R_025；middle_02.R_026；middle_03.R_027；middle_01.R_025 |
| 12–15 | 无名指 MCP、PIP、DIP、展开 | ring_01.R_033；ring_02.R_034；ring_03.R_035；ring_01.R_033 |
| 16–19 | 小指 MCP、PIP、DIP、展开 | pinky_01.R_041；pinky_02.R_042；pinky_03.R_043；pinky_01.R_041 |

CSV 每侧有 21 条绑定记录、20 个唯一通道；拇指 MCP 通道绑到两个骨段。NativeRig ControlBinding 保存 bonePath、centered、influence，没有逐绑定显式旋转轴；运行时 HandRigDriver 会从 NativeRig 的开合姿态差分导出屈曲旋转，并从开掌腕/MCP/指端位置推导展开轴，拇指对掌则按当前指端向量动态对齐。各类算子的静态配置盘点见下节；左右侧实际姿态、局部旋转响应和误差仍需在实际 Prefab/场景验证。

### 左右 Prefab 的 NativeRig 绑定（2026-12-08）

在固定生产 SHA 中，左右 Elena Prefab 均引用 NativeRig GUID `4bb3abbb17fc02447b5fbfb277dc3ce0`，其唯一资产是 `ElenaNativeRig_R.asset`（blob `049a45866c08af30d5ebc2960c0022fe26110007`；`.meta` blob `4f9581f84f40496e07075d1be22054c4c2d3df6d`）。未发现独立的 `ElenaNativeRig_L.asset`。

| 侧 | Prefab blob | `nativeProfile` | `_isMirrored` |
| --- | --- | --- | ---: |
| Left | `a0f47ee84465221cf2999b58e8b9767983a22f52` | 共用 R profile GUID | 1 |
| Right | `f5d40d4e9fc2931cf0756fc57b5bf63a4ca6b0a7` | 共用 R profile GUID | 0 |

`HandInputRouter.BindDrivers` 要求 left driver 的 `IsMirrored` 为真、right 为假，两个 Prefab 序列化值符合该侧别约定。但 `HandRigDriver.ApplyPose` 在 native bones 已绑定时直接调用 `ApplyNative` 并返回；该算子使用同一份 `openLocal`/`closedLocal` 姿态差分，未读取 `IsMirrored`。因此固定配置为左右屈曲复用同一 R profile 差分，而不是分别校准的左右屈曲轴。展开轴仍在 `CacheNativeSpreadAxes` 中按每个实例的开掌几何动态计算；拇指对掌也按各自当前端点动态计算。

判定：左右通道标签和路由侧别已在静态配置中区分；左手 native 屈曲差分是否因 Elena 左右骨架局部坐标而正确镜像，**尚未验证**。这不是单凭源码就能判为 UNSUPPORTED；需要在真实左右 Prefab 上记录同输入下的局部旋转/指尖位移和非目标骨骼变化。当前没有运行时姿态轨迹或左右响应对照。

### Native pose profile 通道算子审计（2026-12-08）

对固定生产提交 `a0fb6473cadd44de2255b57c502783893540dea2` 中的 `ElenaNativeRig_R.asset`（Git blob `049a45866c08af30d5ebc2960c0022fe26110007`，SHA256 `b4613801530dffa5517289bd058e979f6b8ef5109b26bda4bb15ff3af9606ef9`）运行只读解析。配置有 69 根骨骼、21 条绑定记录和 20 个唯一通道。可复算的[脚本](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a1-audit-20261207/evidence/Neuralife/audit_native_pose_channels.py)与[完整 JSON 结果](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a1-audit-20261207/evidence/Neuralife/native-pose-channel-audit.json)记录逐绑定路径、算子类型及配置可推导的姿态差分。

| 通道 | 配置绑定 | 驱动算子 |
| --- | --- | --- |
| 0 | `thumb_base.R_03` | 开合姿态差分屈曲 |
| 1 | `thumb_01.R_08`、`thumb_02.R_09` | 两骨段开合姿态差分屈曲 |
| 2 | `thumb_03.R_010` | 开合姿态差分屈曲 |
| 3 | `thumb_base.R_03` | 根据拇指/食指当前端点向量进行对掌对齐 |
| 4–6、8–10、12–14、16–18 | 各指 MCP/PIP/DIP | 开合姿态差分屈曲 |
| 7、11、15、19 | 各指 MCP | 绕开掌姿态推导的 MCP 局部展开轴旋转 |

绑定统计为 16 条屈曲姿态差分、4 条展开和 1 条拇指对掌。屈曲差分按 `normalize(Inverse(openLocal) * closedLocal)` 求得；JSON 中轴为该四元数差分基底下的归一方向分量（无量纲），角度单位为度。输入权重经 `Clamp01` 限制在 0–1。展开轴由 `HandRigDriver.CacheNativeSpreadAxes` 根据开掌腕、MCP、指端的空间关系计算并转换到对应 MCP 的局部坐标；通道以 0.5 为中性值，实际角度随 `maxSpreadDeg` 缩放。通道 3 同样以 0.5 为中性值，对掌方向和幅度取决于当前端点、`nativeOppositionStrength` 与拇指基部姿态。

展开通道与对应 MCP 屈曲通道作用于同一骨骼，但由不同算子组合；这只能说明代码保留了不同输入项，不能证明实际姿态中互不串扰或达到解剖独立。此项证据层级是固定基线的序列化配置加驱动源码公式，不是 Unity 运行时局部旋转/网格响应；不包含左手镜像轴、指尖误差、真实人体测量或临床活动范围。仍需对左右实际 Elena Prefab 做单通道扰动、运行轨迹和误差测量后才能评价响应与独立性。

R20 的 FillControls 并未从 26 个关节独立估计 20 个自由度：拇指通道 0/1/2 复制同一 curl，通道 3 保留 fallback；其余手指的 MCP/PIP 使用同一 curl、DIP 是 0.9 倍；展开只从 index、ring、little 的关节方向计算，中指展开保留 fallback。当前可独立观测的主要是五个 curl 和三个展开值；拇指对掌和中指展开没有由此路径测量。 SetSpread 还对角度取绝对值再归一化，因此三个已计算的展开通道丢失方向符号，只表达非负张开量，不能表示带符号的外展/内收输入。

### 控制绑定的静态蒙皮覆盖（2026-12-08）

用生产基线 `Elena_Rig_Mapping.csv`（blob `4ce1e1e982a9d0f3a888fc194a80d8c35df68aa9`，SHA256 `c10d21ed42710d5a0d6e53264aa7ac034a26b82dbbc606bce6165dbffca4cbd5`）与同一基线 GLB（blob `0847a240524bf97e11ae9ff532d6109817229413`）交叉解析了控制通道映射和实际 `JOINTS_0/WEIGHTS_0`。可复算的[脚本](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/review-h01-103-source-freeze-20261208/evidence/reviews/audit_elena_glb_skinning.py)与[完整 JSON 结果](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/review-h01-103-source-freeze-20261208/evidence/reviews/h01-103-elena-r-skinning-mask-audit.json)都在 H01 审查分支。左右各有 21 条绑定、20 个通道、16 个唯一骨骼；42 条通道绑定的 CSV 路径均唯一匹配 GLB skin joint。两侧顶点覆盖数相同，因它们引用同一右手 GLB 源。

| 共用骨骼的通道 | 骨骼 | 有正权重顶点数 |
| --- | --- | ---: |
| 0、3 | thumb_base.R_03 | 2,048 |
| 4、7 | index_01.R_017 | 1,089 |
| 8、11 | middle_01.R_025 | 1,221 |
| 12、15 | ring_01.R_033 | 1,201 |
| 16、19 | pinky_01.R_041 | 1,280 |

拇指通道 1 同时绑定 `thumb_01.R_08`（1,367 个加权顶点）和 `thumb_02.R_09`（1,011 个）。该矩阵证明映射路径在源网格上有直接权重覆盖；它没有给出每个绑定的旋转轴或正负方向，也没有测量单通道扰动后的局部旋转、指尖位移和跨指串扰。20 个通道当前映射到 16 个唯一骨骼，不能单凭通道数量认定 20 个独立解剖自由度。

## H05/H06 候选 SHA 对账

| 任务 | 管理基线状态 | 本地候选 SHA | 公开远端核验 |
| --- | --- | --- | --- |
| GLM-H05-104 | ACCEPTED（v3512 独立复核） | c1c86470e6e91a59f5b1160c374549228acde405 | 管理分支 `2c32d5a0...` 的正式板列为 ACCEPTED；独立回执与 PlayMode XML 的 SHA256 已复核。公开同名任务分支仍指向基线 `3bf4e7faf08e1a4e32e4f9ce825347ac9e80a713`，候选从该基线 ahead 9 commits。任务规格禁止 push/main merge；详见[精确 SHA 对账记录](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a1-h05-sha-reconcile-20261208/evidence/Neuralife/A1-H05-104-sha-reconciliation-20261208.md)。 |
| GLM-H06-110 | ACCEPTED | b454bd60ea0d13323f372c9654fc060ba555802b | 精确候选 SHA 可从公开分支 `agent/glm-h06-122-anatomical-wrist-lab-20261206` 到达（作为祖先）；单独 H06-110 分支头为 a32dd4afdf7f5999c5ab4ad8cc5252ac1f86e3fe。 |
| GLM-H06-111 | ACCEPTED | 681bc06dfa2c37c940b2ae8c7591e00cfaf15ab9 | 精确 SHA 已核验为公开分支 `agent/glm-h06-122-anatomical-wrist-lab-20261206` 的祖先。 |
| GLM-H06-122 | ACCEPTED | 388d041128765b27f35d47ac33fcbdbd5b3bd6be | 与公开分支 `agent/glm-h06-122-anatomical-wrist-lab-20261206` 的分支头完全一致（已用 `git ls-remote` 核验）。 |

c1c86470 的本地候选树包含 `FingertipTargetLab.cs` 和 `FingertipTargetHandle.cs`，固定 R20 中没有这两个文件。候选 SHA 由 2026-12-07 独立复核回执明确记录，回执报告 PlayMode 4/4 和双手目标场景截图；其验收范围仅为软件 Elena 骨架和目标实验室，不包括光学设备、真实人体或临床表现。当前公开同名分支仍指向 `3bf4e7f...`，因此不能把公开分支头误当作已验收候选；任务规格还禁止 push 或 main merge，本审计没有导入 H05 代码。H06-110、H06-111 和 H06-122 的精确候选 SHA 均可从上述公开 H06-122 分支到达。审计分支没有 cherry-pick 或合并候选代码。

H06-122 虽在管理板为 `ACCEPTED`，但该状态不代表 A3 已完成。独立静态追踪确认其 PS/FE/RU 合成四元数最终作用于 `FirstPersonWrist` 手部根变换；没有单独的前臂 PS 输出。左右默认轴也来自同一套 software-reference 值，现存测试没有规定 PS 到前臂的响应或目标误差阈值。完整的路由、边界和 XML SHA256 记录见 [A3 H06 解剖腕路径审查](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a1-audit-20261207/evidence/Neuralife/A3-H06-anatomical-wrist-path-review-20261208.md)。

A3 候选 `70f0622aca253539f93d33585505488cb205bdda` 另有双手持续状态问题：其 `NeuralifeDemoController` 与 R20 共用单个腕姿缓存，自动 held-pose 更新会把最后一次腕姿重新发送给左右两手；它没有带入 H06-110 已验收的逐侧缓存。候选还基于未验收 A2 提交 `48cbfc1a`。详细 blob 对账及持续帧测试缺口见 [A3 候选双手腕部状态审查](https://github.com/ZZX0109/UnityGame-for-BCI/blob/codex/neuralife-a1-audit-20261207/evidence/Neuralife/A3-bilateral-wrist-state-review-20261208.md)。

## 已提交测试证据与限制

本地候选提交携带这些历史 XML：H05-104 r13 PlayMode 4/4、EditMode 611/611；H06-110 r5 PlayMode 15/15；H06-111 r3 PlayMode 13/13；H06-122 r3 PlayMode 10/10、EditMode 722/722。本轮没有重新运行这些测试；它们不证明实际 Elena 场景、真实人体输入或双手无串扰。A1 没有生成真实人体测量轨迹或新的轨迹 SHA256。

审计时 H02-110 工作树位于 b454bd60ea0d13323f372c9654fc060ba555802b，且有多个修改/未跟踪文件，包括 NeuralifeDemoController、HandInputRouter、VirtualHandHost、解剖腕及 IK 文件。本审计未修改该工作树。

## 后续

1. 继续核清 H05/H06 公开远端与候选 SHA 的差异；公开分支头不能替代精确验收 SHA。
2. A2 将 26 关节帧转换为逐侧 20 通道输入，并通过唯一 Router/Host 链驱动 Elena 骨骼，保留原始帧和重定向输出。
3. 验证左右实际 Prefab 的骨骼绑定/旋转轴，补左右对照、负例、EditMode/PlayMode XML 和运行轨迹后再关闭阶段。
