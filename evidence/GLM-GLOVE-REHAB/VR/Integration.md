# 接入清单

|项目|结果|
|---|---|
|仓库|ZZX0109/UnityGame-for-BCI|
|宿主 integration/neuralife-tracking|4e9323c3ce9b544d81a53979e4207c893db97974|
|只读来源 integration/neuralife-glove|384b38d3d4e77b96d93b7b0b5fb7d4c98cdd05fa|
|本地分支|codex/glove-pico-vr，源码 3a53536fc45976c64e7ddd25911dc7c568664de3|
|引擎与工具链|Windows 11 x64，Unity 2022.3.62f3c1，Android Build Support，NDK 23.1.7779620，OpenJDK 11.0.14.1，SDK Build Tools 34.0.0|
|XR|Hands 1.4.3，Management 4.4.1，OpenXR 1.11.0，PICO OpenXR SDK 3aa3e62bff41df618529eeb60ff02c29a515dafe，OpenXR Loader + HandTracking + PICO，HandsOnly|
|构建|IL2CPP，ARM64，GLES3，min API 29，target API 34，包 com.neuralife.rehabglove.vr，1.0 (1)，APK v2 签名验证通过|
|场景|Assets/VirtualHand/Experiments/RehabGloveVR/NeuralifeGloveVRLab.unity，APK 仅 level0|
|APK|BuildOutput/GloveVR/NeuralifeGloveVR.apk，28,861,948 字节，SHA-256 061F295E32B4B822C197E38AA0C8758CED2264F15AD8C8622BF12342F0C810E4|
|Windows|BuildOutput/GloveVR/Preview/GloveVR.exe，EXE SHA-256 059C313352892718258A120B87BDC6FC7C23CE67181084ABE14F86F204F5DDDB|

## 资源及接口

[逐文件清单](inventory.csv) 涵盖 169 个资源。扫描 698 个本地 GUID，重复 0 个。保留原始脚本、程序集、着色器、训练材质、示范资源和场景的 .meta。第一人称预制件两分支内容不同，使用 tracking 的 FirstPersonHands.prefab。保留 Elena FF 双手和短前臂，参考交付目录的 Elena-hand-attribution.txt。字体取自本机 Noto Sans SC，按 OFL 子集化更名 Training Sans，许可证及原始署名随附。覆盖 VR 源码 237 个汉字。不同分支同路径的其它差异不以 glove 覆盖宿主。包文件、XR 配置、项目设置、原追踪场景未提交变化。

- 在 Experiments/RehabGlove 迁入桌面模块。原有评分、标定、流水线、接触、日志、回放仍使用一份实现。保留原 Windows 三入口及打包器依赖的 FirstPass/Samples 和 SecondPass/Imports 合成样例。桌面离线导入依赖的 EegDecisionReader 单文件按原 GUID 收入手套目录，未改 EEG 开发目录。PracticeLog 和 SessionFiles 新增可选源码版本参数，兼容原调用和旧格式。
- BareHandFreedom 和 RehabGlove 各增加 GloveVrAccess 以精确开放给 VR 程序集。BareHandFreedomLabBuilder 仅公开可复用构建方法并对新场景分流输出。ElenaSkinContactSampler 增加只读烘焙适配。宿主其余项目保持原样。C# 编译未出现同名类型冲突。
- RehabGloveVR 下 GloveVrBuild 生成单相机、单音频监听器、单事件系统、单 XR Origin。实例提取左右腕及 HandRigDriver 后移除旧路由父物体。仅禁用旧路由仍会在 Awake 抢占控制，已在构建时检查其不存在。GloveRehabRuntime 禁用自更新。GloveVrLab 统一消费和写入，VrMotion 匹配时钟，VrDesk 采集蒙皮，VrPanel 和 GloveVrMenu 提供世界空间界面，VrRecord 保存扩展证据。GloveVrLab.Proof 仅编入 Windows 和编辑器。Example.bytes 是试构建第 5 轮采集的脱敏合成会话，保留独立版本标注。
- 每个应用会话用独立目录。应用写入期间使用 .part，对核心记录和附加腕姿分别封存。丢失 VR 封存元数据时不进入 VR 回放。可重放已记录的接触判决，当前回放不逐帧重建局部压陷。
- 已知限制包括未验证实机、无厂家协议、光学遮挡可用性未知、模拟手型不能代表真实运动。Windows 无 OpenXR 运行时会在启动日志看到 XR_ERROR_RUNTIME_UNAVAILABLE，桌面模拟不依赖该运行时。场景生成可能重新分配 fileID。回到提交中已验证的新场景后才执行最终 Android 打包。若仅重建 APK，直接用 Build.ps1 -Action Android。

## 日志及回退

交付目录中的 Desktop.log、Verify.log、Android.log 为 Unity 批处理日志，FinalRun.log 为正式预览验收日志，legacyBuild.log 与 legacyTest.log 为桌面回归。宿主构建日志末行沿用了 PICO bare-hand test built 字样和 Unity 汇总大小，实际产物以文件长度、签名、包名、level0 和 SHA-256 为准。原始大日志、APK、EXE 和完整图片序列仅本地交付。仓库内保留摘要、核验脚本和合成样例。

原分支无须回退。若本地需撤销，在独立 VR 分支干净状态下先确认没有新开发，再按由新到旧顺序对证据提交、源码提交执行 git revert。不要在其他智能体工作树切分支。源码也可通过本轮提交相对 tracking 基线的补丁移植。
