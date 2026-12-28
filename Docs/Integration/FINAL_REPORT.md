# Neuralife 统一工程候选 · 2026-12-28

> 下文为 dd37fb1d 基线的归档。当前本地入口及同输入对照参见 [整合验证](PRESERVATION.md)。

**建议用于软件展示和研发复核。手动抓握、交接、掌内与真实设备尚未通过整体验收。** 本次只发布独立分支。原工程、原分支和历史失败证据予以保留。

- 工程为 D:/NeuralifeQA/Unified-1228。分支为 [integration/neuralife-unified-20261228](https://github.com/ZZX0109/UnityGame-for-BCI/tree/integration/neuralife-unified-20261228)。Windows Win5 运行源码为 4966b34b08e0f53091ca1705845ee80652017981。PICO 候选保留原构建。后续只更新离线检查、索引与文档。查看分支当前位置用 git rev-parse HEAD。
- [中文启动与操作](QUICK_START_CN.md) · [完整功能索引](FEATURE_INVENTORY.md) · [分支矩阵](BRANCH_MATRIX.md) · [依赖](DEPENDENCY_MAP.md) · [架构](ARCHITECTURE.md) · [测试矩阵](TEST_MATRIX.md) · [设备清单](DEVICE_SUPPORT.md) · [已知问题](KNOWN_ISSUES.md) · [进度](HOURLY_PROGRESS.md) · [回退](ROLLBACK.md)
- 仓库管理以 r6/six-modules 为起点，核对 Hub 共同基线及三提交增量。校正 Hub 来源并新增专用预检。保留旧工程和原测试断言。未向 Game01–03、main 或原开发分支写入。

## 本机交付目录

以下相对路径均在 D:/NeuralifeQA/UnifiedEvidence-1228。构建物、设备与试次原始输出不随源码上传。

|交付|来源和使用|检查|
|---|---|---|
|Win5/Neuralife.exe|4966b34b，约 11:08，Windows x64，保留 Win5 目录|31 个场景，含首页、12 个业务场景、6 个 R6 与 12 个 R5。自动遍历返回，11 个菜单操作，0 个运行错误。倒奶预设完整结算。|
|NeuralifeADL.apk|54918f9c，约 09:50，Android ARM64|PICO 五项生活任务，未安装，无设备验收。|
|Win5-images、edit9-daily-*.png|独立程序和 Unity 相机|展示用途，不能单凭画面判断物权。|
|rail1、mesh-raw、cylinderPractice、原始 XML 与日志|逐步记录和证据|按 TEST_MATRIX 索引，只限本机复核。|

SHA-256 校验值如下。启动文件本身不能代替完整目录检验。

- Win5/Neuralife.exe　059C313352892718258A120B87BDC6FC7C23CE67181084ABE14F86F204F5DDDB
- Win5/Neuralife_Data/Managed/Neuralife.VirtualHand.PhysicalGrasp.dll　AB6A97A4BCDF7C35AB69906B96D1F86918CA82258FACE5049CBAF70655CC74C4
- Win5/Neuralife_Data/Managed/Neuralife.R6.dll　32D8229B3BBEF038436C48766B3C05C4EF76C8B0A4CC48459E0FC66481E66F2B
- Win5/Neuralife_Data/globalgamemanagers　F7AD8C0F3BE3D893B9CF451DEA0B189AFEECAAFBE1745E6EB9B3A899C39906DB
- Win5/Trajectories/PourMilk.ndjson.gz　59B1555F92342360E7F24D6FCCA6893B23419A189D8B5940E0EE14FEB391FECC
- NeuralifeADL.apk　331C620FCE58F900B63647C9110BF1592B312C7489C11EF348482181FCECDEC5

## 构建复现

为每个目标使用新的验证工作树。Unity 2022.3.62f3c1 批处理，传 -batchmode -projectPath 和独立 -logFile。Windows 设置 NEURALIFE_UNIFIED_EXE 为全新绝对路径，使用 -buildTarget Win64 -executeMethod UnifiedBuild.Windows -quit。测试启动带 -neuralifeSmoke 和全新绝对输出目录。Android 设置 NEURALIFE_BARE_HAND_APK_PATH 为全新 APK 路径，使用 -buildTarget Android -executeMethod Neuralife.VirtualHand.Editor.DailyTaskBuilder.Build -quit。首次导入需恢复固定 PICO Git 包。构建脚本不需要设备连接。

## 结果与限制

- Win3 有启动检查盲区。Win5 修复任务菜单缺失与倒奶轨迹漏包。在 Windows 通过菜单代码逐一进入五项生活任务，确认手动输入、接触就绪、预设未启动。仅倒奶在 Windows 继续运行到结算，1,022 步入杯 253 mL、洒出 0 mL。其他四项的预设结算在 Unity PlayMode 验证。未代替真人操作。
- 更正旧版 R6 结果。旧 r6final 和 Final4 都是 116/117，XR 软件包未纳入引用检查。按锁定版本检查真实程序集后复测 117/117。Windows 页面导航单独验证。

- 可展示 R6 原生搬运、软件轮椅、五项桌面预设和 Hub 离线分析。首轮生活任务的 6 个失败用例经修复均在定向运行通过，合计 7 个软件正例。另测 5 个中断与争抢反例。输入路径调整已记录。
- 完整 EditMode 1137 通过、1 跳过。PlayMode 首轮 284 通过、101 失败、23 跳过。复测同名用例汇总为 358 通过、42 失败、8 跳过。当前分支不能标为全绿。
- 旧掌内回放有桌面忽略碰撞和零物权路径，手动倒奶与交接仍有阻断。RH5 回位与目标圆柱冲突，双手键盘并发不稳定。先修这些功能，再扩展演示。
- 眼动、双臂、手套与裸手应用保留入口。本轮 PICO 候选只打包五项生活任务。硬件操作、公开 EEG 的特定历史试次和跨机实时闭环尚无验收证据。
