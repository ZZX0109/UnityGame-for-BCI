# Neuralife A1：控制代码与资产 SHA 对账

审计日期：2026-12-07
当前状态：OPEN（H06-110/111/122 精确提交对象及历史 XML 已核验；2026-12-07 后续远端复核确认 H06-122 精确 SHA 已公开，且 H06-110/111 是其祖先；这组提交尚未进入 R20。H05-104 精确候选仍未公开且仍为 REVIEW_PENDING。）
方法：本地 Git 对象/树、公开 refs、提交祖先关系、固定管理提交。未改 H02-110 工作树；本轮未运行 Unity。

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

CSV 每侧有 21 条绑定记录、20 个唯一通道；拇指 MCP 通道绑到两个骨段。NativeRig ControlBinding 保存 bonePath、centered、influence，没有逐侧显式旋转轴。本次静态盘点不能证明左右侧的实际轴向、符号和姿态残差，需在实际 Prefab/场景验证。

R20 的 FillControls 并未从 26 个关节独立估计 20 个自由度：拇指通道 0/1/2 复制同一 curl，通道 3 保留 fallback；其余手指的 MCP/PIP 使用同一 curl、DIP 是 0.9 倍；展开只从 index、ring、little 的关节方向计算，中指展开保留 fallback。当前可独立观测的主要是五个 curl 和三个展开值；拇指对掌和中指展开没有由此路径测量。

## H05/H06 候选 SHA 对账

| 任务 | 管理基线状态 | 本地候选 SHA | 公开远端核验 |
| --- | --- | --- | --- |
| GLM-H05-104 | REVIEW_PENDING | c1c86470e6e91a59f5b1160c374549228acde405 | 公开同名分支头为 3bf4e7faf08e1a4e32e4f9ce825347ac9e80a713；本次祖先关系核验确认精确候选不是该分支头的祖先。 |
| GLM-H06-110 | ACCEPTED | b454bd60ea0d13323f372c9654fc060ba555802b | 精确提交是公开 H06-122 分支头 388d041128765b27f35d47ac33fcbdbd5b3bd6be 的祖先；公开 H06-110 分支自身仍停在 a32dd4afdf7f5999c5ab4ad8cc5252ac1f86e3fe。 |
| GLM-H06-111 | ACCEPTED | 681bc06dfa2c37c940b2ae8c7591e00cfaf15ab9 | 精确提交是公开 H06-122 分支头 388d041128765b27f35d47ac33fcbdbd5b3bd6be 的祖先。 |
| GLM-H06-122 | ACCEPTED | 388d041128765b27f35d47ac33fcbdbd5b3bd6be | 公开 H06-122 分支头与验收 SHA 完全一致。 |

c1c86470 的本地树包含 FingertipTargetLab.cs 和 FingertipTargetHandle.cs，R20 中没有这两个文件。公开 H05 分支头含 FingertipIkPoseProvider.cs，Blob 为 65f3f0715a94aaf47d06a363617949378834829d；该文件不能证明 c1c86470 的实验室源码已公开或验收。H06 精确验收链现可从公开 H06-122 ref 复现，但尚未进入 R20。未 cherry-pick 或合并候选代码。

### 追加核对：精确本地提交对象与历史 XML（2026-12-07，较早远端快照）

本节的远端结论是后续复核前的时间点快照；公开 refs 后来发生变化，见下方“远端复核补记”。提交对象和历史 XML 的核对结果仍有效。

使用 `git cat-file`、提交 parent/tree 和 `git show <SHA>:<path>` 核对后，管理记录中的四个候选 SHA 均为本地可解析的 commit 对象。下表中的 refs 是本地引用，不代表 GitHub 已发布；测试结果来自提交自身保存的 XML，不代表当前 R20 场景或真人/光学追踪测量。

| 管理项 | 精确候选 SHA（parent / tree） | 本地精确引用 | 候选提交内的测试 XML（SHA-256） |
| --- | --- | --- | --- |
| H05-104（REVIEW_PENDING） | `c1c86470e6e91a59f5b1160c374549228acde405` (`d759d2c53d1061338369d75722ab99bdffeaec2b` / `2d98933e41501809a7ea482ebbd33a2c45a4c712`) | `agent/glm-h05-104-target-lab` | targeted 4/4 `1fce982eb7dab8c33ad92b8974bbb4c0684c983ea67e35c8149a00ad264a025d`; full 611/611 `c5e031066b7f6b3d3435137819891cc26a0924dc242514b89f7c5a7cef9dcd19` |
| H06-110（ACCEPTED） | `b454bd60ea0d13323f372c9654fc060ba555802b` (`445311935d74f4ecf9950ce04e9b9fc608704b88` / `bb92b868b4faafc357395c7a5259d9fba37f3f8f`) | `codex/h02-110-control-modes-20261207` | PlayMode 15/15 `d502396cf48df048ac79366768f8bdaceb989bf4d395fd96f35df900a84767c0` |
| H06-111（ACCEPTED） | `681bc06dfa2c37c940b2ae8c7591e00cfaf15ab9` (`fccbde45283c80211ad17853e962ee270645c4ae` / `ddecc77a7e53dcb464c42a32570d03c96762e382`) | `agent/codex-h02-110-control-modes-20261206` | EditMode 13/13 `7f647f5781c415a0941c752a400648a7c38e1f8b66ac8c7ebcffe5986135c726` |
| H06-122（ACCEPTED） | `388d041128765b27f35d47ac33fcbdbd5b3bd6be` (`b9f3d2f62112909373cf05134703d2189667ba78` / `76ba1d51f8692d99f901b169e68f83246f1777a0`) | `agent/glm-h06-122-anatomical-wrist-lab-20261206` | EditMode 722/722 `144c999695715ee910573d68ccbfb1755fc63d202a4782a3b636709a3d3661b7`; PlayMode 10/10 `798abf8634847abc4c10ef196d2d84a0f67e15563bb41dc6f74f9b4e9c28d539` |

该较早轮次的公开远端核对为负：GitHub commit API 对这些 SHA 返回 422；当时记录的 H05-104 与 H06-110 分支 tip 分别为 `3bf4e7faf08e1a4e32e4f9ce825347ac9e80a713`、`a32dd4afdf7f5999c5ab4ad8cc5252ac1f86e3fe`，当时未在公开 refs 中恢复 H06-111/122。该结论已由下方后续复核更新。没有 cherry-pick 或生产合并。

H06-110 的精确提交修改 `NeuralifeDemoController.cs` 和 R20 PlayMode 测试，属于另一执行者当前使用的受保护集成链；本审计只读，不改动其工作树。H06-111 只改 anatomical mapper 与 EditMode 测试；H06-122 只改 anatomical wrist lab controller 与 PlayMode 测试，但会调用 Host 既有的 `SubmitWrist` 接口。H05-104 即使历史 XML 通过，也因管理状态仍为 REVIEW_PENDING 而不作为已验收候选导入。

### 远端复核补记（2026-12-07，较晚一轮）

- 当前公开 refs：H05-104 分支 `3bf4e7faf08e1a4e32e4f9ce825347ac9e80a713`；H06-110 分支 `a32dd4afdf7f5999c5ab4ad8cc5252ac1f86e3fe`；H06-122 分支精确指向验收提交 `388d041128765b27f35d47ac33fcbdbd5b3bd6be`；R20 集成候选仍为 `a0fb6473cadd44de2255b57c502783893540dea2`。
- `git merge-base --is-ancestor` 核验为真：H06-110 `b454bd60...` 和 H06-111 `681bc06...` 均是公开 H06-122 tip 的祖先。H05-104 精确候选 `c1c86470...` 不是公开 H05 tip 的祖先。H06-110/111/122 均不是当前 R20 tip 的祖先，因此这些 A3 腕部改动尚未进入 R20。
- H06-122 r3 只改实验室控制器、PlayMode 测试和证据；其历史链包含 H06-110/111。任务规格 `GLM-H06-122.v1.json`（2026-12-06）将 H06-110、H06-111 标为 ACCEPTED 依赖。精确 H06-122 提交内 XML 解析结果为 EditMode 722/722、PlayMode 10/10；这是提交携带的历史结果，本轮没有重跑 Unity。
- 该依赖链涉及 `NeuralifeDemoController` 与 Host 的 `SubmitWrist` 集成接口，且当前公共控制器文件冻结仍有效。为遵守 H02-110 的文件所有权，本轮没有 cherry-pick H06 链或改动生产代码。H06 候选公开可读不代表它已集成到 R20。
- 本次提交只增加 A1 审计补记；没有运行 EditMode/PlayMode、没有 Elena 场景实机验证，也没有新增运动轨迹。旧 XML 不作为本轮新验证或真人测量。

## 已提交测试证据与限制

本地候选提交携带这些历史 XML：H05-104 r13 PlayMode 4/4、EditMode 611/611；H06-110 r5 PlayMode 15/15；H06-111 r3 PlayMode 13/13；H06-122 r3 PlayMode 10/10、EditMode 722/722。本轮没有重新运行这些测试；它们不证明实际 Elena 场景、真实人体输入或双手无串扰。A1 没有生成真实人体测量轨迹或新的轨迹 SHA256。

审计时 H02-110 工作树位于 b454bd60ea0d13323f372c9654fc060ba555802b，且有多个修改/未跟踪文件，包括 NeuralifeDemoController、HandInputRouter、VirtualHandHost、解剖腕及 IK 文件。本审计未修改该工作树。

## 后续

1. H06 精确验收链已可从公开 H06-122 ref 复现，但仍需在解除共享文件冻结并获得集成窗口后评估是否纳入 R20；H05-104 仍需解决精确候选未公开及 REVIEW_PENDING 状态。
2. A2 将 26 关节帧转换为逐侧 20 通道输入，并通过唯一 Router/Host 链驱动 Elena 骨骼，保留原始帧和重定向输出。
3. 验证左右实际 Prefab 的骨骼绑定/旋转轴，补左右对照、负例、EditMode/PlayMode XML 和运行轨迹后再关闭阶段。
