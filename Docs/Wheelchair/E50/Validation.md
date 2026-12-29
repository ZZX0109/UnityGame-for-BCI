# 悦享 E50 预览验证记录

> 2026-12-29 新增 [C 专项交接](C-1229.md) 和 [人工卡](Manual-C.md)。交付程序 21314bbd，以下原版资料保留供对照。

**仿真可演示，实车一致性待验证。** 2026-12-28，Windows 工作站，Unity 2022.3.62f3c1。使用 [操作指南](Guide.md)、[参数与单位](Parameters.csv) 和 [离线文件约定](Motion.md) 复核本次交付。

## 版本和依据

- 整合版 `integration/neuralife-unified-20261228` 的 `dd37fb1dfa4c0840642c12521e3835feb44036b8` 是开发起点。已核对远端与本地，原工作树干净。另核对过本地后续整合提交 `f23b5a15` 的轮椅模块。新功能位于独立本地分支 `feature/e50-sim-20261228`，两份程序使用 `5303e49f059329ca46fb778aea793c3013c95d84`。后续提交仅整理测试与文档，未合并和推送。
- 对照专项版 `1acf07b1` 的 Orbit 设计、操作、截图和回放。保留整合版乘员和原场景，沿用现有授权虚拟手及其 [署名](../../../Design/Wheelchair/Elena.md)。车身为单独生成的网格。GLB 是空车外观，Unity 工程另含挂点、动画、碰撞和驾驶逻辑。
- [厂商资料入口](https://www.bangbangrobotics.com/download/97.html)、[外观图链接](https://www.bangbangrobotics.com/uploads/cn_content/1763623999309984.jpg) 和 [上市介绍](https://news.sina.com.cn/sx/2024-09-11/detail-incntvrt1937814.shtml) 仅供核对产品外观和版本线索。未取得公司这台车对应的 CAD、结构尺寸图、控制器协议、只读日志、SDK 或科研授权证明。没有据此判断厂家是否愿意单独提供。
- 预览车以两后驱轮和两被动前全向轮建模。前轮小滚子仅表现外形，不计算各自横向转动、悬架受力或轮胎打滑。车宽 0.640 m、展开长度 0.966 m、右置操纵器、五档和各档限速均为仿真假设。没有引入整车横移。19 个碰撞盒近似外廓。M06 只共享几何预设，路线策略单列。

## 本次检查

| 类别 | 已验证 | 边界 |
|---|---|---|
| 编辑器软件 | EditMode 20 通过，0 失败，0 跳过 | 包含预览响应、配置一致性、缺测字段、时钟、档位、单位和坐标错误 |
| 场景软件 | PlayMode 65 通过，0 失败，0 跳过 | 合成键鼠和 Unity 物理。Atlas、Iris、四视角、过门、转角、驻车、单杯、错垫纠正、连续三杯及恢复驾驶 |
| 历史回放 | 上述测试中 Docking 两组 421、716 步，Indoor3 两组 726、446 步 | 原文件只读，保留完整旧配置校验。四组不另加到总数 |
| M06 软件 | 独立命令通过 100 个断言 | 按两侧各 0.05 m 的任务余量区分几何通行和策略放行，未串接室内复行 |
| Windows 统一版 | 31 场景构建成功。成品从统一入口加载第 7 号场景，回放完成，进程返回 0 | 核验轮椅入口及一次完整回放，未逐个验收其他场景或进行人工体验 |
| PICO 轮椅版 | Android 构建成功，`com.neuralife.wheelchair.vr`，ARM64，目标 API 34，APK v2 签名验证通过 | 安装未测，真机手柄未测，眼动未测，显示未测，帧时间未测 |
| 视频测量 | 未测 | 无对应版本和时间基准的授权记录 |
| 实物与真人 | 未测 | 未接入、读取或控制实体轮椅，未开展真人试验 |

历史整合证据 `D:/NeuralifeQA/UnifiedEvidence-1228/chairs2.xml` 按平台、全名和参数去重后有 54 项 PlayMode 通过。轮椅 50 项，生活任务 4 项，已更正[测试矩阵](../../Integration/TEST_MATRIX.md)。本次 E50 的成绩另计。

### 一次可复核的软件驾驶

使用合成鼠标握杆，门宽 0.90 m，前进、右转、停稳、进桌边、抓取、抬升、移杯、放杯、离桌、重新握杆及倒车。试次 `1e6fb7add1c34e7cbbed97029d7b3370` 与成品回放 `b29140e374f047e59caafb7df3e5daf1` 均记录 1,052 行运动样本，步长 20 ms。两份 CSV 相同时间戳的后轴平面位置和航向最大差值均为零。此结果只检验软件重放。

| 指标 | 合成输入 | Windows 回放 |
|---|---:|---:|
| 仿真累计行程 | 6.047 m | 6.047 m |
| 与场景停靠目标的位置、航向偏差 | 3.29 mm、0.299° | 3.29 mm、0.299° |
| 首次受阻部件 | 无 | 无 |
| 放稳杯数 | 1 | 1 |
| 离桌后鼠标辅助重新握杆 | 1 | 0 |
| 离桌后再发生运动 | 1 | 1 |
| 事件条数 | 25 | 24 |

原试次 15.38 s 进入桌面，20.40 s 退出。闭区间内 252 个样本的最大位置漂移和最大线速均为零。20.54 s 记录再次行驶，随后出现负速度。回放不产生新的鼠标松手输入事件。没有把回放完成视为本人握杆、真实手指追踪或自主训练成绩。停车偏差以虚拟停车点为参照，没有实车误差结论。

### 失败复现与处理

- `ObliqueTailAndTurningFootplate` 首次由前轮先碰障碍。把测试桌腿中心放在轴心右、前各 0.47 m，隔离脚踏扫掠，仍断言首次受阻部件为脚踏。另验证 0.60、0.62 m 受阻，0.66、0.80、0.90、1.10 m 正反通过，0.64 m 临界投影、斜入和车尾未清门。门宽结果仅适用于本软件。
- `E50JourneyRegripAndReverse` 首次直接读取尚在写的试次发生共享冲突。将可共享读取的完整日志复制到独立目录后校验回放。
- `E50ThreeCupsAndWrongPadCorrection` 首次直行 386 步时，停车位置造成杯垫 B 的指向受遮挡。合成输入改为 387 步再回中，复测通过。未放宽可达、碰撞或停车阈值。手动停车角度不同仍可能需要调整位置。
- 初次 Android 校验缺少手动 OpenXR 加载器，在独立 Android 工作树执行项目自带 Configure 后通过。PICO OpenXR 依赖使用与锁文件一致的本机缓存，未升级包。生成的构建设置差异随交付保存，未覆盖桌面工程。

## 复验

在独立工程根目录打开 PowerShell，先退出该工作树的编辑器实例。以下命令为本机路径。Unity 测试使用指定筛选器，PlayMode 需图形设备才能导出截图。每次使用新输出目录。

```powershell
$u = 'D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Unity.exe'
$project = (Get-Location).Path
$out = Join-Path $project ('BuildOutput/E50-check-' + (Get-Date -Format yyyyMMdd-HHmmss))
New-Item -ItemType Directory -Path $out | Out-Null
$env:NEURALIFE_CHAIR_REPORT = Join-Path $out 'Evidence'
$env:NEURALIFE_BUILD_SHA = git rev-parse HEAD
foreach ($mode in @('EditMode','PlayMode')) {
    & $u -batchmode -projectPath $project -buildTarget Win64 -runTests -testPlatform $mode -testFilter Neuralife.Wheelchair.Tests -testResults "$out/$mode.xml" -logFile "$out/$mode.log" | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$mode failed" }
}
$env:DOTNET_ROLL_FORWARD = 'Major'
dotnet run --project Tools/R5Rehab12 -- test M06
$env:NEURALIFE_UNIFIED_EXE = Join-Path $out 'Windows/Neuralife.exe'
& $u -batchmode -projectPath $project -buildTarget Win64 -quit -executeMethod UnifiedBuild.Windows -logFile "$out/BuildWin.log" | Out-Host
if ($LASTEXITCODE -ne 0) { throw 'Windows build failed' }
$trial = (Get-ChildItem "$out/Evidence/Trial" -Directory | Select-Object -First 1).FullName
& $env:NEURALIFE_UNIFIED_EXE -batchmode -screen-fullscreen 0 -screen-width 1280 -screen-height 800 --wheelchair-replay $trial --wheelchair-review "$out/WinReplay" -logFile "$out/player.log" | Out-Host
```

核对 `player.log` 的场景路径和 `[Wheelchair] Replay complete`、新目录的 `summary.json` 与 `motion.csv`。这条命令导出相机画面，不包含 IMGUI。独立 Android 工程先切换到 Android，再选 `Neuralife → PICO XR → Configure project`、`Validate project` 和 `Neuralife → Wheelchair → Build PICO APK`。使用构建副本可保留桌面配置。

回退对照时去掉启动参数或停车后按 F6。完整旧版保留在原 `dd37fb1d` 工作树。替换实车参数前，优先补齐脱敏铭牌、版本与说明书、有尺度的轮组和座舱视图，同步记录各档杆量、回中时刻、车体位置和航向，注明时间基准、载荷与路面。保留原始毫米记录，统一换算一次。按不同试次分开拟合与验证，再按事先约定的误差标准报告重复次数与范围。没有回中时刻时，不报告松杆至停车的距离。
