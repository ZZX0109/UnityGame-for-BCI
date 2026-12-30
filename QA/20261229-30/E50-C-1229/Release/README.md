# 悦享 E50 ｜ 2026-12-29 本机交付

[打开同机位对照](Review.html) · [直接驾驶](Start-E50.cmd) · [操作卡](Manual.md) · [自动回放](Replay-E50.cmd) · [停车热图](Evidence/parking.html) · [技术交接](Docs/C-1229.md)

完整保留本文件夹结构，Windows 双击 **Start-E50.cmd**，进入后先看右上方的 E50 未标定提示。Replay-E50.cmd 使用合成试次自动驾驶。桌面版和 PICO 版均为虚拟轮椅。APK 尚未安装，首次手测和所有真机体验待验。

- 工程位于 `%USERPROFILE%\Desktop\Brain-computer Rehabilitation\E50`，Unity 2022.3.62f3c1，菜单 **Neuralife → E50 → Preview in virtual wheelchair**。
- 独立分支 `feature/e50-sim-20261228`。程序 **21314bbd28c4260d0226e6d6cb030afbabf8754d**。本地头 **317aa9990f4dab7499db6002f538f2d6929a07fa**，最后一次提交仅文档。工作区干净。GitHub 保持 3d60510d，未推送本轮或合并。
- 20 ms 合成驾驶。385 和 388 步在不同阶段超距，386、387 步均可完成三杯纠错并倒车。四个起点均完成单杯。125 个注入姿态只供几何分析。Windows 旧 V2、新单杯及 386 三杯回放全部通过。EditMode 29/29，PlayMode 114/114，M06 100 条断言通过。全量测试含超距拒绝断言。
- [完整单杯日志](Evidence/Trial/587c254fda25431eaf665bb8dc864e06/events.csv) · [386 帧表](Evidence/Approach/center-386/frames.csv) · [姿态](Evidence/Review/pose.csv) · [首碰](Evidence/Collision/first_contact.json) · [挂点与碰撞](Evidence/Review/envelope.svg) · [实车资料清单](Docs/Calibration-C.md)
- 资产和基线原件保留于上层 Inventory、Baseline、Diagnostics 与同级旧 E50-V2 交付目录。交付包只附固定机位原图、合成证据与必要文件。本机包不外发。
