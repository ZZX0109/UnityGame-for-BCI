# 双轨离线 · 交接首页

[七项入口和三分钟演示](ENTRY.md) · [分组验收与未通过项](ACCEPTANCE.md) · [复验和回退](REPRODUCE.md) · [需求矩阵](OKR.csv) · [设计包](DESIGN.md) · [分工](ROLES.csv) · [进度](HOURLY_PROGRESS.md) · [来源](REFERENCES.md) · [旧异常](REGRESSION.csv)

## 启动与版本

唯一开发工程为 Dual，分支 feature/exo-okr-offline。北京时间 2026-12-28 16:56。统一版 dd37fb1d 未动。[GitHub 快照 7f8c39fa](https://github.com/ZZX0109/UnityGame-for-BCI/commit/7f8c39faf8f867d5e2b8fc8361345ed5328e1af8) 于 16:45 再核。后续离线源码截至 352801c1，报告前 HEAD 为 9f1b8890。查看交接提交用 git rev-parse HEAD，列本地差异用 git log --oneline 7f8c39fa..HEAD。报告和程序分开标识。本地同级 DualEvidence-1228-1426/HANDOFF.txt 有完整号。

- 直接打开同级 DualEvidence-1228-1426/Windows-9b0f8f51/Neuralife.exe → 外骨骼与遥操作。EX03 康复抓杯、EX04 RH5 自由腕、EX05 七轴、EX06 同输入、EX07 故障。原生编辑器使用 Unity 2022.3.62f3c1 → Neuralife → 00. Project Dashboard。验证副本 9b0f8f51 与 805db4e3 及当前版的 Assets、Packages、ProjectSettings 相同。Assets 树 fd40382a4a9369fe21cc69af6311f1401bf34203。
- 同级证据目录下 Review/index.html、Review/assembly.html、Review/results.json 对应离线重算、装配和全分母。Python 3.12 配 R6 固定依赖，R5 使用 .NET 8，PyBullet 独立 Python 3.11。离线运行 python -B -m Tools.DualTrack --out ../Dual-New。原始人体记录、详细网格、逐人结果和整包仅存本地，勿上传。

## 最近结果

- S 旧左右杯和取消 5 项，双手交接 7 项已在定向复验恢复。第二轮 PlayMode 385 通过、32 失败、9 跳过。与原始单轮相比恢复 71 条，手动倒奶和左手交接圆柱出现 2 条新失败。最近成功命令为 `python -B -m unittest discover -s Tools/DualTrack -t . -v`。逐例见 Ledger/play-cases.csv。EditMode 1140 通过、0 失败、6 跳过。其中五个未补测项需原 PICO 双手轨迹。原生并未全绿。
- R 高目标九组 Trim、Settle、Fast、Bounded 完成 8、8、9、3。肘故障 14/14 锁止。Andy 第一块 95/96 个配对完整，CMU 99 组最差帧无变化。长取放和开锁仍为 0/5。UCI 七分类严格比对在原版和当前版均失败。
- T 原七轴全程 1/5，四条超出固定基座解析界，替代进给 5/5。包覆原落点回位偏差 13.986 mm。双杯核对策略保留 36/144 次完成，错误辅助从 12 到 0。极滑仍未完成，保持默认。
- P 双轨 48/48、R6 121/121、原生 Windows 31 场景冒烟无报错。桌面主试次 11/22 完成。人机体验、佩戴、真实设备、XR 新版及设计冻结均未签收。回退证据 rollback-final.txt。

下一项按 ACCEPTANCE 未放行表核对首个原生失败与独立几何，先确认安装范围和真实记录来源。不得把辅助变体、脚本回放或预设视为真人操作通过。只允许虚拟仿真，禁止实体运动。
