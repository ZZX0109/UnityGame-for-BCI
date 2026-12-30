# LL01 H02 独立 PICO 性能采集

这份说明和采集代码不构成真机成绩。构建、安装、启动、双眼显示、实际控制体验和长时帧率需要分别验收。组件不发送轮椅、机械臂或其他实体运动指令。

## 构建与范围

基线 `f4c68351` 的 Android 已有 OpenXR 自动初始化、PICOFeature 和 PICO4 控制器配置。OpenXR 1.11.0，PICO OpenXR SDK 固定到 `3aa3e62bff41df618529eeb60ff02c29a515dafe`。原项目 Frame Timing Stats 关闭。请在独立 H02 工作副本使用 Unity 2022.3.62f3c1，先生成两套 Prefab 与 `Assets/LL01H02/H02Studio.unity`。以下是 Unity 命令行参数，输出使用新绝对路径。

~~~text
-batchmode -quit -buildTarget Android -projectPath "<H02 工作副本>" -executeMethod Neuralife.LowerLimb.Editor.H02PicoBuild.Build -h02Apk "<新目录>/H02Profile.apk" -logFile "<新目录>/android.log"
~~~

仅包含 H02Studio。包名 `com.neuralife.ll01.h02profile`。构建临时使用 ARM64、IL2CPP、API 29 起、OpenGLES3、线性色彩、Frame Timing Stats 与 OpenGL GPU 计数。若 Burst 在 `Path.InternalGetTempFileName` 失败，可为本次构建进程单独指定副本内可写的 `TEMP` 和 `TMP`。

PICO SDK 生成清单时会重新加载设置。构建方法先在内存中备份 `Assets/Resources/PICOProjectSetting.asset`、Android 对应的 OpenXR 设置和 `ProjectSettings/ProjectSettings.asset` 的原始字节。随后禁用眼动、手追和眼动校准，保存并同步导入 PICO 设置。结束或抛出异常时，`finally` 恢复并核对三个文件。整个进程被强制终止时无法保证恢复。保留干净副本，Unity 退出后比较三个文件的 SHA-256 和其他设置差异。无需手动修改基线。

## APK 离线检查

构建脚本检查 APK 清单内的包名，并在发现眼动、手追、相机或录音权限标记时使构建失败。只接受 Unity 退出码 0 且日志同时出现 `Restored the original PICO settings asset` 与 `Built only, no device run` 的包。失败目录可能留有 APK，不能作为有效交付。每次打包均需使用 Android SDK Build Tools 复核实际清单、签名和 ZIP 对齐，包括增量构建。

~~~text
apksigner verify --verbose --print-certs H02Profile.apk
aapt dump badging H02Profile.apk
aapt dump xmltree H02Profile.apk AndroidManifest.xml
zipalign -c -v 4 H02Profile.apk
~~~

核对包名、ARM64、最低 API 29、`pvr.app.type` 为 `vr`，并逐项检查权限。调试证书仅供本地测试。ZIP 四字节对齐与原生库 ELF 的 16 KB 页兼容性需分开检查。若 Unity 提示某些 XR 插件未按 16 KB 对齐，保留告警并核对目标设备。APK 检查无法证明双眼画面正常、关节动作正确或设备达到目标刷新率。

## 授权设备操作

普通启动不采样。仅对明确指定、已授权、通过头显确认的 PICO，在专用包的全新 Activity 上显式传递 `h02Capture=true`。可选 `h02Seconds` 为 60 至 7200 的整数秒，默认 1800。启动前确认没有未保存试次。以下示例在包已安装后使用，不安装、不清数据、不强制终止进程。

~~~text
adb -s <指定序列号> shell am start -n com.neuralife.ll01.h02profile/com.unity3d.player.UnityPlayerActivity --ez h02Capture true --ei h02Seconds 1800
adb -s <指定序列号> logcat -s Unity
~~~

头显需保持正常佩戴，朝向人物。显示器运行、活动获得焦点且 Android 设备元数据包含 PICO 时才启动。5 秒预热后，每分钟各展示一位女性和一位男性，每人 30 秒。先在固定距离依次强制 LOD0、1、2 各 6 秒，再自动 LOD 近远往返 12 秒。每 6 秒各演示 3 秒步行和 3 秒深蹲。每 10 秒切换中性、医疗、环境照明。头显相机跟踪头部，不随被测角色运动。切换开销计入统计。此处驱动展示动作，仅适用于性能试验，不代表全动作质量验收。

从日志中的 `[LL01-H02 PERF]` 确认状态和实际目录。每次新建 `Application.persistentDataPath/H02Performance/<试次 ID>`，保留 start.json、frames.bin、end.json。失焦、休眠、XR 中断时结束当前记录。未见 end.json 的记录不能算完整试验。导出指定试次，不复制无关数据。

~~~text
adb -s <指定序列号> pull "<日志内的完整试次目录>" "<本次新目录>"
python -B Tools/H02/Perf/summarize.py "<本次新目录>" --csv "<新路径>/frames.csv"
python -B Tools/H02/Perf/test_summarize.py -v
~~~

第一条 Python 命令打印 JSON。退出码 0 表示完成采集的文件结构可读，2 表示中断或尚未完成，1 表示结构或参数问题。测试只用临时合成字节流验证协议，严禁当成设备记录。

## 指标定义和缺失值

- `interval_ms` 是 LateUpdate 间单调真实时间差，含等待和切换。平均 FPS 为 1000 除以平均帧间隔，P95 为升序第 ceil(0.95 × n) 项。未使用截断的游戏时间。逐分钟分组保留内存与帧率趋势，供长时稳定性复核。
- `cpu_frame_ms` 包含等待，`cpu_main_ms` 为主线程，`gpu_frame_ms` 来自 [FrameTimingManager](https://docs.unity3d.com/2022.3/Documentation/Manual/frame-timing-manager.html)。时间戳去重。异步回读存在延迟，未与当前 LOD 逐帧强配。计时本身存在开销。
- `xr_app_gpu_ms` 由 [XRDisplaySubsystem](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/XR.XRDisplaySubsystem.html) 上一帧应用 GPU 秒转换，独立列示。刷新率使用运行时回报。缺刷新率、刷新率变化时不给统一预算。超过周期的间隔数和 XR 直接报告的丢帧数分别保留。
- [ProfilerRecorder](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Unity.Profiling.ProfilerRecorder.html) 读取 Draw Calls Count、Triangles Count、Total Used Memory。[Texture.currentTextureMemory](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Texture-currentTextureMemory.html) 是场景纹理字节数。范围为当前 Unity 应用或场景，不能直接代表单个角色。
- 未提供、重复时戳、无效的指标在二进制中记 -1，CSV 为空，JSON 提供有效计数及覆盖率，缺失统计为 null。不以帧率反推 CPU 或 GPU 时长。
- `body` 0 女、1 男。`forced_lod` 的 -1 表示自动，其余为请求级别。`visible_mask` 来自上一轮渲染的 Renderer.isVisible，1、2、4 对应三个 LOD，0 无可见物，组合值表示多个层级可见。阴影和过渡也可能影响可见性。自动切换统计只看相邻明确层级变化，不能单独证明视觉平滑。
- `levels` 按上一帧请求的角色和 LOD 分组，包含帧间隔、可见层级及独立的绘制、纹理、内存和 XR 应用 GPU 统计。场景级计数器存在采样延迟和过渡开销，分组并不能隔离模型本身的消耗。异步 FrameTiming 不在此表强行归类。[XR 报告的丢帧数](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/XR.XRDisplaySubsystem.TryGetDroppedFrameCount.html) 只累加有效更新，缺失部分不补零。
- 帧文件使用小端 `<4sIII` 头，依次为 H02T、版本 1、帧长度 104 和保留位 0。行结构 `<id7fQ4q6i`，字段名见 summarize.py。采集不记录姓名、生理数据、设备序号、头显位置或方向。报表不自动作出真机验收结论。
