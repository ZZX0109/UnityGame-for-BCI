# Neuralife 04 · 最小 API 与可复用 SDK

**1.0.0　·　neuralife/1　·　sdk04-1.0.0　·　2026-12-21**

面向另一 Unity 工程和同机 Python。使用匿名合成录制验证。软件可查询五类设备能力、读取和订阅观测、提交虚拟手仿真意图、回放并停止。只能操作软件会话，无硬件写入、远程监听或自动评分。所有交付位于独立本地仓库 sdk04，原游戏、原工作树和 Game01–03 均无本批改动。

**[安装包](Dist/com.neuralife.sdk-1.0.0.tgz) · [一页接入指南与最短 C# 示例](Package/README.md) · [接口手册](API.md) · [Python 客户端](Examples/replay.py) · [实测返回](Evidence/release-python.json)**

## 在空工程跑通

1. 在 Unity 2022.3 新建工程，通过 Package Manager 的 **Add package from tarball** 选择 `Dist/com.neuralife.sdk-1.0.0.tgz`。发布包仅依赖内置 com.unity.modules.imgui 1.0.0。保留本地包路径供工程重开使用。
2. 在 Neuralife Local SDK 的 **Samples** 下导入 **Local Replay**，打开 `LocalReplay.unity`，按 Play。默认订阅会收到 REST → CLOSE → HOLD → OPEN → STOP。随时可点 Stop 或重新播放。
3. 点击 **Receive Python**，再点 **Copy folder**。在解压根目录、30 秒内运行下列命令。每次测试使用新目录。Python 3.9 及以上，无 pip 依赖。

```powershell
python Examples/replay.py "这里粘贴复制的本地目录"
```

命令返回五个事件、软件闭合序列 `[false, true, true, false, null]` 和最终 `state.phase = stopped`。更换录制使用 `--csv path/to/intent.csv`。时钟、原始来源与文件协议见接口手册。示例只有界面及数据事件，不驱动手部模型或物理设备。

## 本批对照

[起点与已有测试文件盘点](Evidence/baseline.json)记录了七个分支的完整 SHA、当时工作区状态条数与清单。[远端查询快照](Evidence/remote.txt)对应同一批 GitHub 分支头。原工作树有并行修改，起点数据不代表其后状态。未覆盖或合并这些改动。测试文件数按名称筛选，用于盘点，不算通过的测试数。

| 宿主 | 起点 | 审查入口 |
| --- | --- | --- |
| 眼动 codex/neuralife-eye-lab-20261214 | da3d22f8 | GazeSelection.cs 的 GazeFrame |
| PICO r2/pico-tasks | a9814bb9 | 公共抓握协调器和平台边界 |
| 桌面 r2/desktop-tasks | 12e0ee67 | R2Replay.cs、BimanualGraspCoordinator.cs |
| 脑电 r2/eeg-intent | 113958c1 | IIntentSource.cs 的 IntentPacket |
| RH5 r2/rh5 | 29f4d3bc | Tools/R2/feedback.py 的解码结果、单位和范围 |
| 气动手套 r2/glove | d75ab368 | IGloveDataSource.cs、GloveFrame.cs |
| VR 手套 r2/glove-vr | b2babbf6 | 同一只读数据源接口 |

所查清单含公共上肢核心包，未发现同时提供这五类数据与本地回放的统一安装包。现有分支分别定义不同时间、来源、字段与事件类型。保留原定义，通过适配器提供最小交集。

[基线工具](Tools/baseline.py)单独编译桌面原版 R2Replay.cs，以明确文件路径调用 Begin 和 Advance。Unity 默认资源路径使用抛错占位，测试没有访问该路径。没有把整个旧场景的运行计为对照。新旧都在 0、101、201、301、401 ms 采样 [同一合成输入](Examples/intent.csv)。

| 输入 | 原版 | 本批 |
| --- | --- | --- |
| 正常 PRED 录制 | REST、CLOSE、HOLD、OPEN、STOP | 命令和是否闭合 5/5 一致。单独断言结束清空，原版 STOP 返回 false，新版无动作值为 null。 |
| 将 `2,200,HOLD` 改为 `1,200,HOLD` | 五次采样均为 STOP 和 false | 加载时返回 bad_seq，0 次事件。保留安全停止效果，可定位重复序号。 |

没有观察到上述正常命令序列退化。支持范围限定为 R2_INTENT 子集，未迁移其他旧格式。回放中断超过 250 ms 撤销会话，慢帧可能触发这一保护。没有对吞吐、端到端硬件时延或精度作推断。

## 验收与证据

| 状态 | 内容 | 回执 |
| --- | --- | --- |
| PASS | Windows Unity 2022.3.62f3c1 新建空工程，UPM 确认为 LocalTarball，Sample.Import 成功 | [安装](Evidence/release-install.txt) · [SHA-256](Evidence/release.sha256) |
| PASS | .NET 和 Unity 重用相同的 26 项检查，含缺设备、错序、过期、单位、时钟、断连重连、版本、重复停止、会话清空、坏票据和无效文件 | [.NET](Evidence/dotnet.txt) · [Unity](Evidence/release-scene.txt) |
| PASS | 导入场景进入 Play Mode，内置录制和独立 Python 文件往返各 5 个事件，停止无残留 | [场景](Evidence/release-scene.txt) · [Python 数据](Evidence/release-python.json) |
| PASS | 两个静态 JSON 示例和解码反馈绑定的 .NET 检查，另有 7 项 Python 客户端检查 | [示例与反馈](Evidence/examples-run.txt) · [客户端](Evidence/client.txt) |
| PASS | 四类原有宿主的本地程序集独立编译，保留 DLL 摘要。反馈通道只编译已解码数据适配器，无设备 DLL | [接线检查](Evidence/hosts.txt) |
| FAIL | 最终上述检查无失败 | |
| BLOCKED | 缺少已授权实体设备与现场数据，真实眼动、EEG、气动手套及 RH5 独立反馈、时钟与关节映射待核对 | |
| NOT RUN | PICO、IL2CPP、独立播放器构建、原游戏端到端回归、人工或临床测试 | |

验收以 `release-*` 和 `release.sha256` 为准。`fresh-*` 是第一次空工程跑通原型的记录。主机和 Unity 原始日志不进入交付包。编译宿主示例不等于运行了原场景。所有模拟或合成输入都只用于软件验证。

## 复验与文件布局

在交付目录运行。`verify.py` 无需原工程或联网，核对归档、源码、基线输入与已有回执。后两条重新执行测试，需 .NET 10 SDK 和 Python。

```powershell
python Tools/verify.py
dotnet run --project Tests/Checks.csproj
python -m unittest discover -s Tests -v
```

全新工程自动复验使用已激活的 Windows Unity Editor、PowerShell 7 和 Python。将编辑器路径改为本机位置。脚本使用空路径建工程，并从本地 tarball 安装，随后才导入场景、复制测试脚本和启动外部 Python。测试工程无需游戏源文件。请在交付包以外选择空路径。

```powershell
$editor = 'D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe'
$tag = 'check-' + [guid]::NewGuid().ToString('N')
$project = Join-Path $env:TEMP $tag
foreach ($phase in 'Create','Install','Test') {
    & ./Tools/unity.ps1 -Project $project -Unity $editor -Phase $phase -Tag $tag
}
```

- `Package/Runtime` 包含协议、会话、适配器、时间轴和一次性本机文件通道。`Package/Samples~/LocalReplay` 包含场景、脚本和录制。`Examples` 提供 Python、JSON、CSV 及按原宿主分别启用的接线代码。
- `Tests` 存放可执行检查，`Tools` 存放组包和复验脚本。`Evidence` 保存摘要，`Dist` 保存已验证的安装包。需重建时在副本运行 `python Tools/pack.py`，使用 Python 3.12.10 可复现本次压缩环境。重建后按新包重新验证。
- 仅在具备原工作树的环境使用 `python Tools/baseline.py <工作树父目录>` 和 `python Tools/compile_hosts.py <测试工程> <工作树父目录> <Editor目录>`。脚本使用 eye1214、r2p、r2d、r2e、r2r、r2h、r2v 下的 UnityGame-for-BCI，后者需要已有 Library 编译产物。请在副本运行以保留原回执。

## 回退

停止 Play，取消订阅并停止本地会话。移除引用 SDK 的自建示例脚本、导入的 Local Replay 以及 asmdef 引用，再在 Package Manager 移除 com.neuralife.sdk。自动化验证工程和本机交换目录独立，可按留存要求清理。原工程不需要回滚。初次跑通提交 `03cbdec4a64558d0a9bda77fbee17cda4d1d0778`，已验证包及接线提交 `39cdc55faa21af396bafcb9e458e2169b1697be5`。本地交付，不自动发布。
