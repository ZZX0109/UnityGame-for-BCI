# C ｜ E50 V2.1 停车与取物 · Windows

全包解压后双击 **Start-E50.cmd**。确认 E50 预览 · 未标定，Driver 视角按 F7，进桌前按 F8 切换单杯和三杯预览。**只做仿真，未标定，人工与头显待验收。** 不含本轮 PICO 包。

- [操作与结果](Parking-Practice.md)　[交互对照页](Review.html)　[分段证据](Evidence/Reach/index.html)　[停车热图](Evidence/Reach/workspace.html)
- [旧版操作卡](Manual-C.md) 只供参考共用驾驶与桌面按键。旧包不含 F7、F8 练习。
- Replay-385.cmd 和 Replay-388.cmd 会自动回放完整试次。包含原位首次超距、退出、重停、错垫重取、离桌及倒车。回放关闭提示，开关画面对照请看 Review.html。
- 原位单杯 4/4，三杯 2/4。两条失败路线在重新停车后分别完成三杯。125 个姿态的几何预检与连续任务结果分开。
- 专项 PlayMode 136/136，EditMode 29/29，Windows 回放 6/6。可核对 Verification.json、Trajectory-check.csv 及各回放目录。测试过关包含预期拒绝用例。
- 程序源码 `6166d50b17b4c3b373ecde60b0bd74d7aa838be8`，报告及说明 `8a383f2dda40ff702d101e2a874618a91ebcdf38`。只在本机独立分支 feature/e50-sim-20261228。Unity 2022.3.62f3c1，场景 Assets/Neuralife/Wheelchair/WheelchairIndoor.unity。
- SHA256SUMS.txt 覆盖包内除清单自身以外的全部文件。解压后请保留完整目录结构。仅供本地项目验证。
