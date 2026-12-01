# 测试源码与复跑

EditMode 实际源码在 Assets/VirtualHand/Tests/Cycle01R11，分别为：

- [BilateralReplayIntegrationTests.cs](../../Assets/VirtualHand/Tests/Cycle01R11/BilateralReplayIntegrationTests.cs)
- [SampleFreshnessTests.cs](../../Assets/VirtualHand/Tests/Cycle01R11/SampleFreshnessTests.cs)
- [SourceSwitchTests.cs](../../Assets/VirtualHand/Tests/Cycle01R11/SourceSwitchTests.cs)
- [ControlWriterUniquenessTests.cs](../../Assets/VirtualHand/Tests/Cycle01R11/ControlWriterUniquenessTests.cs)
- [ActualRigDriveTests.cs](../../Assets/VirtualHand/Tests/Cycle01R11/ActualRigDriveTests.cs)

[R11BilateralRuntimeTests.cs](../../Assets/VirtualHand/Tests/PlayMode/R11BilateralRuntimeTests.cs) 是正常更新的 PlayMode smoke test。

在隔离工作树根目录运行以下命令。设置本机 Unity 2022.3.62f3c1 编辑器路径，使用绝对路径加载测试项目。

```powershell
$editor = 'D:/SoftwareManagement/Unity/2022.3.62f3c1/Editor/Unity.exe'
$project = (Get-Location).Path
$env:NEURALIFE_R11_EVIDENCE_DIR = Join-Path $project 'cycle01-r11/evidence'
$p = Start-Process -FilePath $editor -ArgumentList @('-batchmode', '-projectPath', ('"' + $project + '"'), '-runTests', '-testPlatform', 'EditMode', '-testResults', ('"' + (Join-Path $env:TEMP 'neuralife-r11-pass-EditMode.xml') + '"'), '-logFile', ('"' + (Join-Path $env:TEMP 'neuralife-r11-pass-EditMode.log') + '"')) -PassThru -Wait -WindowStyle Hidden
$p.ExitCode
$p = Start-Process -FilePath $editor -ArgumentList @('-batchmode', '-projectPath', ('"' + $project + '"'), '-runTests', '-testPlatform', 'PlayMode', '-testFilter', 'R11BilateralRuntimeTests', '-testResults', ('"' + (Join-Path $env:TEMP 'neuralife-r11-pass-PlayMode.xml') + '"'), '-logFile', ('"' + (Join-Path $env:TEMP 'neuralife-r11-pass-PlayMode.log') + '"')) -PassThru -Wait -WindowStyle Hidden
$p.ExitCode
```

生产输入集成覆盖不同左右姿态，畸形包后旧姿态仍显示，重复与乱序不续期，静默超时，同标识来源回到原点前先切换明确的源，单关节无效，原始值绕过滤波反例及控制器并写。所有动作输入均为离线合成夹具。
