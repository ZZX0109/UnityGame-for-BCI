# Neuralife · 2026-12-29 至 12-30 工程外复核与交接

## 2026-12-30 GitHub 源码同步（北京时间 09:29）

12 月 29–30 日源码已核对。下列为分支最新提交。下方操作卡、交接文档中的本地状态与构建版本按当时记录保留；WinA3 仍为 `106fce62`，PICO V8 仍为 `df67beee`。未重新打包或人工验收。

- E50 驻车与可达性 · `feature/e50-sim-20261228` · [8a383f2d](https://github.com/ZZX0109/UnityGame-for-BCI/commit/8a383f2dda40ff702d101e2a874618a91ebcdf38)
- 鹅湾早餐与车站联动 · `feature/goose-station-1229` · [5fb7dae2](https://github.com/ZZX0109/UnityGame-for-BCI/commit/5fb7dae2f6ade20d0db30c84f4e1d31b2eeee0bc)
- A 组桌面与 PICO 隔离仿真 · `qa/neuralife-a-isolated-1229` · [105bbe79](https://github.com/ZZX0109/UnityGame-for-BCI/commit/105bbe7917d223306037f3a8ccf90e818f50f12d)
- 外骨骼穿戴与离线助力 · `feature/exo-okr-offline` · [8e51be20](https://github.com/ZZX0109/UnityGame-for-BCI/commit/8e51be204fb1b07ee2440d6bf41fdcb76bd1cb62)
- 统一桌面 RH5 与 DEX 本机模型加载 · `optimization/hands-unified-1228` · [acf6108b](https://github.com/ZZX0109/UnityGame-for-BCI/commit/acf6108b3e04351d50fe06b4ecd54db3ea63145a)

## 目录说明

- [测试入口摘录](Neuralife_ManualQA/人工测试索引.md) 与同期清单仅供版本追溯，历史说明里的“未推送”状态以本页上方记录为准。
- [A 组演示](Neuralife-Handoff-1229/A-CURRENT.md)、[D 组早餐](Neuralife-Handoff-1229/D-CURRENT.md)、[穿戴与助力](B-Wear-1229/Delivery/Integration.md)、[驻车实验](E50-Parking-1229/Handoff/README.md)、[抓握](PICO-Grip-1229/交付与验收.md)。
- 本目录按原工作区的相对路径保存复核脚本、实验草案、源码补丁与交接记录。补丁含探索版本和反例，基线不同，不能顺序叠加。以 `.code.patch` 结尾的文件仅摘取混合差异中的源码段。C# 草案不参与 Unity 编译。
- 程序包、授权模型、视频、原始记录、设备数据与运行环境留在本机，相关链接需本机文件。路径中的 `%USERPROFILE%` 代表本地用户目录。脚本依赖原工作区布局，使用前需核对路径、输入及输出位置。
