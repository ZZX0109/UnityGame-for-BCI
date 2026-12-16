# Neuralife 康复手套 · PICO VR 操作说明

本轮源码 `3a53536fc45976c64e7ddd25911dc7c568664de3`，Unity 2022.3.62f3c1。只在本地分支 `codex/glove-pico-vr` 开发。没有向 GitHub 推送，没有安装设备。附件要求的真机检查见 [待实机验证](Device.md)，各项测试见 [验收记录](Acceptance.md)。

## 先看一次完整训练

交付目录为 `C:\Users\Ait\Desktop\Brain-computer Rehabilitation\PICO-Glove-1216`。双击 `Training.html`，可暂停、拖动画面或跳到失追和恢复。134 张连续画面由 Windows Unity 实际运行采集。输入为合成腕姿和合成五指。停留页作了缩时处理，画面无法证明头显性能。

- 在电脑上解压 `GloveVR-Windows.zip`，完整保留同目录文件，运行 `Preview\GloveVR.exe`。用鼠标点选。初始为右手、模拟腕、模拟示范、屈伸。点「坐姿对齐」→「确认定位」→「确认开始」。张开、握住 1 秒、松开 1 秒，合计 3 次后自动进入结果。选择「导出记录」。在「标定与位置」可打开随包示例。手动模拟使用空格或右键握合，1–5 单独弯曲拇指至小指。
- 点「屈伸训练」切到「虚拟接触」。用模拟腕及模拟示范可看到 72 mm 固定球变色、局部压陷、松开恢复。必须先分离，拇指和至少两根其余手指在同一球形成对向支撑，稳定后保持 1 秒，分离才计一次。球保持在托架上。屈伸模式球半透明，按平均弯曲 0.60 / 0.35 阈值计时。两者都采用软件演示配置。
- 「项目」依次切换握球、单指、拇食协同、固定持杯、双手协作。单指依次训练拇、食、中、环、小。拇食有屈伸和 32 mm 小球接触两种。杯子固定，保持范围 45%–85%，宽限 0.3 秒。双手要求两侧有效且时间重叠。杯子和球均不报告抓起、握力或主动发力。
- 结果页「回放」可暂停、倍速和从头播放，回放不新增成绩。「再试一次」要求重新确认坐姿。开始后改来源先暂停并确认结束，再返回主页。错误输入不会静默降级为模拟。

## 头显首次操作

使用获授权的测试头显安装 `NeuralifeGloveVR.apk`，应用名 Neuralife Glove VR。所需系统、权限与手追踪能力须在现场确认。此次只生成本地测试包。

1. 先清出坐姿活动范围。在系统开启手部追踪。面对正前方启动应用，授权手追踪。应用采用头向选择，无需拿手柄。中央指针指向按钮，停留约 0.85 秒确认。移开取消，触发后先移出按钮区才能再次选择。
2. 头部跟随 HMD。腕部和五指分开选择，初始为光学腕加模拟示范。仅演示时两者均切成模拟。裸手对照选光学腕和光学估算。光学腕只要求 Wrist 有效，光学五指需完整关节。手腕不可靠可手选固定腕，只做屈伸。只读手套尚未绑定任何厂家接口，未连接会阻止开始。
3. 「标定与位置」调桌高及远近。掌心朝下，腕放在同侧圆标上方约 6 cm，指尖略朝中线，确认「标定手腕」。手腕偏差过大时先调整位置。回主页切另一侧分别做一次。光学手指可先采集张开，再采集握合。标定按模型、腕源和左右手分别保存。参考标记上的偏移用于复查，不代表实测追踪精度。若重新定位后偏移明显，重做标定。
4. 回到主页对齐，平视前方确认定位，再确认开始。转头、低头、身体前倾时桌面应保持原位。手腕跟随所选来源，手指驱动使用单独来源。蓝色镜像手取主侧数据并固定在对侧示意位置。可选模拟镜像或光学镜像，均显示对侧未测量。双手协作不允许用镜像代替输入。手和短前臂裸露，无袖子，无肩肘测量。
5. 失追时将手腕移回视野，检查来源，按「确认恢复」并重新张开。要重设位置，先暂停，选「重新定位」。应用挂起、失焦、输入过期、掉线和重定位不会把中断时间加进保持。重新开始新一轮前检查球已分离。若故障造成未封存目录，保留现场文件，不把该次计入结果。

## 安装、导出与复核命令

以下为设备获授权并已连接后的 PowerShell 操作，安装命令本轮未执行。测试包包名独立。若同名包已存在，先核查版本和签名。

```powershell
Set-Location -LiteralPath 'C:\Users\Ait\Desktop\Brain-computer Rehabilitation\PICO-Glove-1216'
$adb='D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe'
& $adb devices -l
& $adb install .\NeuralifeGloveVR.apk
& $adb shell am start -n com.neuralife.rehabglove.vr/com.unity3d.player.UnityPlayerActivity
& $adb pull /sdcard/Android/data/com.neuralife.rehabglove.vr/files/NeuralifeGloveVR/Exports ./PicoRecords
python .\docs\Review.py .\PicoRecords
$sample=(Get-ChildItem '.\Proof\20261216071004\Exports' -Directory | Select-Object -First 1).FullName
& .\Preview\GloveVR.exe -screen-fullscreen 0 -screen-width 1440 -screen-height 900 -gloveReview "$sample"
```

Windows 软件写入 `Application.persistentDataPath/NeuralifeGloveVR`，可在 `%USERPROFILE%\AppData\LocalLow` 下查找。导出按同一会话 ID 复用目录。把上面的 $sample 换为拉回的单个会话目录即可在 PC 播放。Python 3 脚本只检查摘要、顺序、来源序号、阶段和结果。Unity 会重新处理原始数据、校验 20 路显示控制量，用保存的接触证据复算状态机。没有独立重建真实空间轨迹。旧 G1/G1.4 文件仍由原桌面 Timeline 读取。

`samples.csv` 含原始值、接收和映射时间、五指处理值、控制通道。20 路是模型输入。为兼容原格式，旧 `poses.csv` 的 fixed 和 manifest 的 desktop/simulated 是旧字段。VR 须另看 `vr.json` 的 provenance、wrist、digits、softwareProbe 及 `wrist.jsonl`，其中包含桌面局部姿态、追踪代次、序号、独立设备原始时钟、时间误差、接触步与中断原因。映射偏移为样本映射时刻减设备原始时刻。接触只接受过去 50 ms 内且不超过误差预算的腕姿。合成 QA 即便在接口冲突测试中注入 Measured 字段，仍属合成输入。不能把该字段单独当成真机证据。

## 构建及验收复跑

在仓库根目录运行。Unity 菜单位于 Neuralife → Rehab Glove 下。Generate VR scene 重建独立场景，Build VR rehearsal (Windows) 及 Build PICO VR 分别打包。手动构建前切目标平台。批处理请使用下列脚本，等待当前工作树的 Unity 编辑器关闭。脚本在退出后按构建前快照比对并恢复七个共享文件。Verify 和 Desktop 会重建新场景，Unity 可重新分配序列化 fileID。重复性比较对象结构、驱动、引用及资源完整性。

```powershell
Set-Location -LiteralPath 'C:\Users\Ait\.codex\worktrees\glove-pico-vr-1216\UnityGame-for-BCI'
$ev='.\evidence\GLM-GLOVE-REHAB\VR'
& "$ev\Build.ps1" -Action Verify
& "$ev\Build.ps1" -Action Desktop
$exe=(Resolve-Path '.\BuildOutput\GloveVR\Preview\GloveVR.exe').Path
$p=Start-Process -FilePath $exe -WindowStyle Hidden -ArgumentList '-screen-fullscreen 0 -screen-width 1440 -screen-height 900 -gloveProof -logFile FinalRun.log' -PassThru -Wait
$p.ExitCode
& "$ev\Build.ps1" -Action Android
python "$ev\Inventory.py"
```

脚本调用的 Unity 批处理入口如下。单独执行裸命令时要自行保留和核对共享设置快照。日志写在 BuildOutput/GloveVR 下。

```powershell
$unity='D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe'
$dir=(Get-Location).Path
foreach($action in 'Verify','Desktop','Android'){
  $target=if($action -eq 'Android'){'Android'}else{'Win64'}
  $argsLine="-batchmode -quit -projectPath `"$dir`" -buildTarget $target -nographics -executeMethod Neuralife.VirtualHand.GloveVR.GloveVrBuild.$action -logFile `"$dir\BuildOutput\GloveVR\$action.log`""
  $p=Start-Process -WindowStyle Hidden -FilePath $unity -ArgumentList $argsLine -PassThru -Wait
  if($p.ExitCode){throw $action}
}
```

日志中找 VRLAB PROOF 路径。用 `python .\evidence\GLM-GLOVE-REHAB\VR\Sequence.py <该目录> Training.html` 可将原始帧嵌入离线播放器。构建、资源及回退细节见 [接入清单](Integration.md)。
