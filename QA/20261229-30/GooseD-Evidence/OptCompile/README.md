# A 候选引用核对

在当前工作区根目录用 PowerShell 7 运行 `& .\GooseD-Evidence\OptCompile\Verify.ps1`。每次创建独立时间目录，四组均成功且复核 Opt 提交与早餐源码未在运行中改变后才写出 `report.json`。使用报告中的 `optHead`、`optHasLocalChanges` 和每份游戏源文件的 SHA-256 辨认版本。已有缓存的生成时点没有绑定到该提交。

- 仅用 Unity 2022.3.62f3c1 附带的 C# 编译器。读取 Opt 的 Bee 响应文件内已有的 Unity、系统和测试框架引用及条件编译符号，排除原工程源文件、分析器、生成器和业务模块依赖。早餐 Editor 和 PlayMode 均引用本次新编的 Runtime。
- 依次编译 Runtime、去掉 UNITY_EDITOR 系列符号的 Runtime、Editor、PlayMode。第二项仍使用编辑器中的引擎元数据，只覆盖 Windows 条件分支的语法及类型。
- 这四项检查只说明引用兼容。没有启动 Unity，未在 Opt 中导入场景、验证着色器、执行测试或接通菜单、抓放、驻车与驾驶。目录内的 DLL 仅为临时验证产物，不要复制进 Opt。
- 最初的脚本遗漏编辑器专用 UnityReferenceAssemblies，导致 `20261229-103142-353` 编译 Editor 时无法解析 System.Object。补回 Opt 自带的 unity-4.8-api 引用后 `20261229-103157-587` 四组零诊断。没有调整游戏源码。
- 新界面在 Runtime 的 asmdef 显式声明 `UnityEngine.UI` 后，脚本按需读取 Opt 的 `UnityEngine.UI.ref.dll`，两组 Runtime 结果都要求 `explicitUnityEngineUI=true`。复测 `20261229-103255-773` 四组零诊断。
