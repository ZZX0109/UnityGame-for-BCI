# 给 A 的最小接入清单

**可用版本**　feature/exo-okr-offline，运行时 52d3d5b6458ab544b258da9605094610f5c24452。基于 B 本地 8a666625，较远端 d5ea28d4 含既有未推送成果。M0 9f82f42e、M1 a452f413、M2 cbc378ba、M3 79dc1967、M4 20568875、M5 74fae63f、M6 52d3d5b6 均在本地历史中。实际交付请取 M6。后续 9e6a1f8f 为扩展测试，093912c3 增加严格的本机 Python 核对工具。完整提交与树摘要见 versions.txt。对 A 检查基准 acf6108b，无合并或推送。

1. 在独立检出比对当前 A。保留 R6 已有 B 依赖和 .meta。若 A 尚无 B39，先使用完整 B 检出验证资源和旧入口，再选择性接入，不能只拷最后一次提交。运行时范围为 Assets/VirtualHand/Experiments/R6。changed-files.txt 是本轮相对 B 起点的清单。冲突优先检查 Shared/DualPanel.cs、BPractice.cs、BCup.cs、BWearPreview.cs、H39*.cs、H39XR、Neuralife.R6.asmdef 和 Editor/H39Build.cs。没有修改 A 统一菜单、正式输入、抓取、碰撞、物权、评分，未动 C/D 原场景，未更改 Packages 或 ProjectSettings。
2. 需要项目既有 Elena、BWearRig、BWearStudio、H39Fit 和 H39L0/1/2、R6、UnityEngine.UI 及项目锁定的 XR 包。Resources/Arm7 只有原始输入四件，参考结果不打包。保留 Hand39 署名。Tools/BiomechanicsLab 与 6cee4d00 树相同，离线用。编辑器和 Python 都不是 Android 运行依赖。
3. 用 R6/Arm7Review.unity 单独载入，或在专用场景实例化 Arm7Review.prefab。已有宿主时通过 B 专项的 DualPanel.OpenArm7() 进入，避免重复相机。Windows 快捷参数 -arm7 仅在桌面注册后创建 EX02。正常启动不强制进入，EX06 仍选 ProgressV1。画像默认关。调用原页面返回和停止钩子释放预览，切换会话需丢弃旧序号。
4. 正式 XR 输入由 A 的 BareHandTrackingSource 在 Dynamic 发布。B 按会话、手侧、新序号读取已发布姿态，BeforeRender 仅刷新显示。失焦和重定位先清缓存，等待新姿态。支具是观察层，不能发送抓放、施力或记分请求。A 接入时需提供同一任务物体、握持编号、离桌、失追、释放、得分及时间戳，才能做 A/B 掉落配对。测试 APK 的 SIM 窗口与真人跟踪互相独立。
5. 测试与构建见 reproduce.md。WindowsBuild 与 PicoBuild 同一源码树，编辑器使用 2022.3.62f3c1。隔离 Android 构建生成临时 B39Preview.unity，包名 com.neuralife.arm7.preview，arm64-v8a，min API 29、target 34。不要把临时设置差异或场景写进 A。头显实际双眼与帧耗仍须实测。
6. 关闭集成时移除可选入口、-arm7 参数和观察器实例，保留正式输入及抓取。若需要彻底回退，在独立检出选 B 的 8a666625 或使用 B39-1230/Launch-Hand39.cmd。未更动用户现有版本与应用数据。增量 Git 包 Arm7.bundle 依赖 d5ea28d4 的历史，可在已有该基线的仓库先运行 `git bundle verify <文件绝对路径>`。建议只在另一个检出读取，保留 A 工作区。
