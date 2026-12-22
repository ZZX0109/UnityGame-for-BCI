# 内部构建索引

公司授权机归档 Neuralife_R3_B_20261221。Windows 从 fix-1159/Pilot 取用，APK 在 PICO，SDK 在 kit/Dist。时间为本机 UTC+8 产物写入时间。使用模块与时间识别同版本号构建。二进制文件和受限模型留在本机。

|构建标识|源码 SHA|产物时间|文件|SHA-256|启动方式|可用性|
|---|---|---|---|---|---|---|
|Desktop 12-22 / b1a650e4|b1a650e4fe8e08009441a1154d7cb02da34820e6|2026-12-22 12:26:32|NeuralifeDesktop.exe|059c313352892718258a120b87bdc6fc7c23ce67181084abe14f86f204f5dddb|完整 Desktop 目录，直接启动。-nlScene InHandManipulationLab 可切移球|Win64 六场景冒烟通过|
|HS03.1 / 71560545|715605452859f6e0b42edceff029552aadd85297|2026-12-22 11:35:03|HandSync.exe|059c313352892718258a120b87bdc6fc7c23ce67181084abe14f86f204f5dddb|完整 HandSync 目录，保留 Replays 和署名|Win64 本机内部可用|
|HS03.1 / 71560545 程序集|715605452859f6e0b42edceff029552aadd85297|同上|Assembly-CSharp.dll|9361cccf55f722cbcce2e5360b61b577b5e56d22f9a9a20be72444ae309f4d4f|随完整程序|不单独启动|
|W02 2.1.0 (261221)|4b69a062b0a34c90993c6962a20e9cfa52281031|2026-12-21 17:52:50|W02.apk|f168cea1543c8c499f46540760f9067b6dd4974978785425bfedf95477168c64|com.neuralife.barehandfreedomlab.training.w02|仅构建与静态检查|
|Study 1.0 (1)|d5572b040a53f6d5877c1ba3de3bef95ad294543|2026-12-21 17:53:33|NeuralifeEye01.apk|b1dea554a669c5586f9eacb7c539c9e032aeff1287a33852a67a47aa234da0f1|com.neuralife.eyetrackinglab.study01|仅构建与静态检查|
|Study Hands 1.0 (1)|d5572b040a53f6d5877c1ba3de3bef95ad294543|2026-12-21 17:54:13|NeuralifeEye01Hands.apk|6bd763af86dd913edc8666d2bd1e6faf4403d73644373825a81e93d7a6c4dd27|com.neuralife.eyetrackinglab.study01.hands|仅构建与静态检查|
|SDK 1.0.0|01cc9e92b27e5a2d4f92f844f2e6b28feca672cc|2026-12-21 10:36:44|com.neuralife.sdk-1.0.0.tgz|153ab12e8e0781385e454d14396ca337deee2a45dd5b6228a6348dadbc277309|Unity Package Manager 从本地 tarball 安装|空项目导入通过，无独立界面|
|desktop 运行时|b1a650e4fe8e08009441a1154d7cb02da34820e6|同上|Neuralife.VirtualHand.PhysicalGrasp.dll|38b10717e3bdca007f46b2175df5eefcb3f2ca23db6648ddb8d60a310d708cff|随完整程序|不单独启动|
|hands 运行时|715605452859f6e0b42edceff029552aadd85297|同上|Neuralife.InspireG2.dll|f05d244422e5744d3addac203d7bcc2843e1e2c01e67a7aa45cf8bc920967a03|随完整程序|不单独启动|

Unity 的 exe 可能是相同启动器。完整目录以 fix-1159/sha256.txt 配合 Verify.ps1 核验，共 415 文件。新增校验工具和测试用例未改变运行时程序。源码和构建依赖清单见 [分支索引](BRANCH_INDEX.md)，操作见 [试用说明](PILOT.md)。其他工程未在本轮重新打包。
