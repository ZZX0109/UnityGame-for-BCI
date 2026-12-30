# Neuralife EEG Studio · Windows x64

打开 Assets/VirtualHand/Experiments/InspireG2/EEGStudio.unity 并进入 Play，或从已包含该场景的 Windows 入口打开。默认未开始。仅本地虚拟模型，实体输出关闭。合成响应不表示人体解码准确率。

1. 选 RH5，点击开始，按 9、5、2.7、5 μV 顺序，每档约两秒。观察 C3 实算 RMS、REST/OPEN/CLOSE、SDK Received、指尖距离。拖动视图旋转，滚轮缩放，点击底栏看会话。平线、断流测试停动。
2. 七轴臂默认 Z，重新开始。CLOSE 升、OPEN 降。点锁定七轴观察误差，再解锁。夹手独立于七个臂轴。人体选择左、右或同意图镜像，切侧和切轴须重新开始；手指显示授权合成链食指 MCP 的归一化回读，-1 表示无回读。暂停后开始会开启新会话，历史从文件开头重读。
3. 历史原始 GDF：先复制获授权的本地 Ofner S02 motorimagination_subject2_run9.gdf 完整路径，再粘贴路径并开始。支持 R07–10。原单位未指定。信号不上传。先打开录制再开始，点击停止后可重算最近录制。记录目录位于应用 LocalLow 的 Sessions；历史录制含原始数据，请仅在获授权时启用。重算读取 manifest、原始块和可用的校验摘要，输出 recomputed.ndjson。控制参数、判决和模型回读分开存放。

## 统一工程配置

Windows 版本来自 codex/eeg-studio 的 33a364af，与机械臂模块共用 FK、限位和碰撞检查。RH5 和七轴臂只加载经校验的授权网格。缺少文件时界面提示未加载。详见[本机模型配置](../../Docs/Integration/DEVICE_SUPPORT.md)。

在启动 Unity 或程序前设置 STUDIO_PYTHON 为本机获准的 CPython 3.12 x64 环境 python.exe 的绝对路径。编辑器默认读取 Tools/EEGStudio/runtime，Windows 程序默认读取程序旁的 Signal 目录。可用 STUDIO_SIGNAL 指向包含 worker.py 和同级模块的本机绝对目录。不设置 STUDIO_PYTHON 时使用解码目录内的 python.exe。不自动联网、安装依赖或下载数据。

已有 BCI 虚拟环境可在仓库根用 PowerShell 复测合成输入。选用空的 STUDIO_EXAMPLE 目录。仅在执行前为当前进程设置这些变量。

~~~powershell
$env:STUDIO_PYTHON = (Get-Command python.exe).Source
$env:STUDIO_SIGNAL = (Resolve-Path Tools/EEGStudio/runtime).Path
$env:STUDIO_EXAMPLE = Join-Path $env:TEMP ("Studio-" + [guid]::NewGuid())
& $env:STUDIO_PYTHON -B -c "import os,sys; sys.path[:0]=[os.environ['STUDIO_SIGNAL'],'Tools/EEGStudio']; from verify import verify,Path; verify(Path(os.environ['STUDIO_EXAMPLE']))"
~~~

启动同环境下的 Unity，在无头模式用 -executeMethod StudioExample.Run 读取刚生成的样例。EditMode 的 StudioMotionTests 单独覆盖 SDK 回调、拒收、重复样本、超时及轴锁。

## 历史接口

独立场景构建方法 StudioBuild.Windows 只允许在隔离且不带 StreamingAssets 数据的副本中执行。统一工程使用主构建入口。重建 Signal 用 BCI CPython 3.12 x64 venv，在 Tools/EEGStudio 设 PYTHONPATH=runtime，执行 python pack.py <Signal目录> 以及 python freeze.py <S02_MI目录> <Signal目录>。训练仅 R01–06，冻结数值数组、摘要和类别顺序见 s02.json。历史解码沿用 signal_connector.Decoder.feed，512 Hz、8–30 Hz 因果带通、1024 样本、步长128、阈值0.60，未校准。无提示事件。合成移植原拓扑和连续 AR 噪声，250 Hz，每25样本更新；Scope/analyze 的 1 s Hann PSD，8≤f<13 Hz，阈值 2.3/4.3 μV。额外门控：块内平线、3–18 Hz 主峰不在 μ 带、μ RMS <1.2 或功率占比 <48% 时拒绝，恢复重积窗。

无界面样例：使用上述合成样例，环境 STUDIO_EXAMPLE 指向其目录，STUDIO_SIGNAL 指向 Signal 目录。Unity 批处理 -executeMethod StudioExample.Run。逐行输入 raw.ndjson（session、epoch、seq、first、fs、channels、units、valid、source、samples[时间][通道]），解码器仅接收无标签样本，读取 command、mu、score、reason 和半开区间 first/end。StudioMotion.Accept 在 Unity 主线程按会话、序号、到期时间匹配同步 Received，Tick 限速，Read 输出 model.ndjson。样例每块固定4次25ms，另做故障注入。播放器按样本时钟做迟到门控，SDK 只用 virtualHand/simulated/preset，RH5、DEX 为本机适配。recomputed.ndjson 可与 expected.ndjson 核对，耗时字段除外。

RH5 与天工 DEX 来源 luckylhf/Tienkung_Dex_Model_All 01adf773，根许可 OpenAtom Open Hardware License 1.0，独立 RH5 包标为 BSD 未注明版本。仅供本机内部原型核验，公开分发前需确认厂商及署名条款。Elena FF 手部 CC BY-SA 4.0 见随包署名。统一程序只复制 Python 源文件。解释器及模块许可见所选本机环境，独立封装时另核 Signal/LICENSE.txt 和 modules 各 dist-info。未包含 Ofner 原始文件、个人记录或训练集。
