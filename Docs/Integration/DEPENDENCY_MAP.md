# 依赖、资源与回归入口

版本从 Unity 2022.3.62f3c1 的 ProjectVersion、manifest 和锁文件读取。每个功能的上游 SHA、源码和场景见 [功能入口](FEATURE_INVENTORY.md)。归档以 Git 分支矩阵为准，不能按提交日期排序替代依赖判定。

|使用方|运行或导入依赖|处理办法|
|---|---|---|
|统一入口|R6.Editor、R6、Rehab、VirtualHand.PhysicalGrasp、InspireG2、XR.Management 与 Editor|Windows 由 UnifiedBuild.Windows 在临时目录生成首场景和 18 个研究入口。旧 Build Settings 的前六个索引不变，追加 WheelchairIndoor。|
|桌面手与上肢|VirtualHand.Runtime、Elena、ContactGrasp、PhysicalGrasp、UpperLimb|保留原路由。权限和抓握在运行时管理，诊断 GraspLab 三个失效脚本已改绑。|
|LL01 与 Orbit 轮椅|LowerBody、Assets/Neuralife/Wheelchair、Assets/Resources/Motion|隔离移入。21 个相同 GUID 与相同内容的公共资源共享一份，独立保留乘员和下肢 FBX。根据原工程 ArtSource/UnifiedHuman/README.md，HM08 和 Blender Studio Human Base Meshes 1.4.1 头颈来自 CC0 基础模型。Atlas、Iris 的 Blender 基础及运动文件已保存在 ArtSource/UnifiedHuman。外部基础素材包需按 README 单独准备。|
|轮椅|Input System 1.7.0、嵌入的 com.neuralife.pico-xr、原手部运行时|保留目标工程包版本。仅迁移轮椅相关源、资源和四组原有软件回归夹具。wheelchair.blobs 固定源对象哈希。|
|VR、双臂与手套|XR Management 4.4.1、XR Hands 1.4.0、OpenXR 1.11.0、PICO OpenXR SDK 3aa3e62bff41df618529eeb60ff02c29a515dafe|Android 构建另需 Editor 的 SDK、NDK、OpenJDK。新机器需可访问该 Git 包或有完全相同的已核验离线缓存。禁止使用不明版本替代。|
|BCI 与手设备|Packages/com.neuralife.sdk-1.0.0.tgz、InspireG2、RehabGlove、RehabGloveVR|复用上游源码包。RH5 模型几何为本机选装，详见设备表。|
|R6.1 与 Hub|R6、R5、Tools/R6、ResearchHub、Python、Node|Hub 记录上游原始 SHA 以及整合选择。应用当前 SHA 从 Git 取。只在整合分支传 --unified。|
|R3A、R3C、EEG、EMG 和工具仿真|Tools/EEGHand、EyeTracking、BCIMotorLab、R4Interaction、R3A 与 Tests|按各工具已有依赖运行，科学计算环境与 Unity CLR 隔离。Python 3.12、NumPy 2.3.5、SciPy 1.17.0、scikit-learn 1.8.0，C# 参考用 .NET 8，UI 使用 Playwright 和本地 Edge。|

## 静态与运行边界

- 本轮 Assets 中 44 个 asmdef，内部引用可拓扑排序。外部依赖由锁文件、嵌入包及实际编译验证。Unity Test Framework 1.1.33。场景与预制件序列化引用检查另见测试矩阵。
- 未采用整树合并。旧入口与历史分支继续保留。各来源的独立 SDK 和原始实验文件不随意复制。个人采集、客户目录、机器缓存和可执行产物均不属于提交材料。
- 远端查阅使用 git fetch origin 和 git ls-remote。对照 git merge-base、git diff、路径和 blob 内容。相同文件未重复导入。跨分支新文件仍需重新检查 GUID 和冲突，不能只按模块标题覆盖目录。

## Win5 构建依赖

Neuralife.R6 的统一桌面组件在 Windows 使用已有 Neuralife.VirtualHand.PhysicalGrasp.HandTaskShelf。Editor 保留原有自动安装和场景文件加载。独立程序按构建索引加载，未向头显安装菜单。UnifiedBuild.Windows 额外要求仓库内 Trajectories/PourMilk.ndjson.gz，逐文件复制到程序旁的同名子目录，已有同名文件时停止。其余四项使用现有 AdlGuidedMotion。R6 全项测试从 manifest 和 packages-lock 读取 com.unity.xr.management 4.4.1，核查本机包的 Runtime、Editor 程序集及平台。
