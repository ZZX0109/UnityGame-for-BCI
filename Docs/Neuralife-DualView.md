# Neuralife · 双窗测试
使用 Unity 2022.3.62f3c1，在 Windows 打开此项目，等待资源导入和编译完成。PICO OpenXR 由 Packages/manifest.json 指定的 Git 版本提供。

在项目根目录的 PowerShell 中运行以下命令。先保存场景并退出 Play 模式。

```powershell
Set-Content -Encoding ascii -NoNewline -Path Library/NeuralifeSplit.request -Value Legs
```

编辑器会加载 NeuralifeSplit.wlt，左侧 Scene 观察，右侧 Game 操作。查看 Library/NeuralifeSplit.reply 确认 OK Legs。其他可用入口包括 Arms（双臂）、Manual（手动抓握）、PourMilk、CutPotato、UnscrewLid、CapPen 和 CarryTray。

运行时可从「虚拟手 / 切换任务」选择「下肢」中的 LL01。关节控制默认静止。可切换左右腿、双侧同步、足部 IK、步态和骨架显示。换项会重置场景，先保存需要的测试结果。

Trajectories 为桌面预设演示数据。演示和桌面检查均不计为 PICO 人工验收。
