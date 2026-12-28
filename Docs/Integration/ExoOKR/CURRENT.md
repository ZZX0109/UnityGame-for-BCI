# 双轨离线 · 交接

[需求矩阵](OKR.csv) · [七项入口](ENTRY.md) · [复验与回退](REPRODUCE.md) · [设计包](DESIGN.md) · [角色](ROLES.csv) · [进度](HOURLY_PROGRESS.md) · [开源依据](REFERENCES.md) · [历史异常](REGRESSION.csv)

唯一开发队列位于 Dual，feature/exo-okr-offline。开工基线 dd37fb1d。检查点前 HEAD 1964c8f3 为资料提交，双轨脚本被测 c7d5e0b2。含本页的最新报告号通过 git rev-parse HEAD 核查。Windows 构建 e296daf8 来自独立原生验证副本 DualWin，桌面碰撞候选 ce12e2a7 在该副本复验中。未推送。禁止连接或启动实体运动。无患者数据上传。

Windows 正式试验入口是同级 DualEvidence-1228-1426/WinDual/Neuralife.exe → 外骨骼与遥操作。独立对照页 Desk/index.html，Desk/results.json 与其对应。原生测试和软件输出均保存在该证据根目录。Unity 2022.3.62f3c1 使用项目锁定包，Python 3.12，.NET 8，PyBullet 单独 3.11。旧证据保留在 D:/NeuralifeQA/UnifiedEvidence-1228。

最近成功命令为 python -B -m Tools.DualTrack --out ../DualEvidence-1228-1426/Desk --all --pack。ui2.log、smoke1.log 和 R6Verified/tests.json 已核对。DualVerify 实际回退到原基线并核对干净工作树，见 rollback.txt。

仍在运行全量 PlayMode 与专门的掌内网格扫描。原联臂 1/5、包覆回位冲突、安装偏移干涉和手指接触未建立均未销项。下一步读原生结果并同步已测源文件，对齐 RH5 局部坐标，再核对受影响入口。人工使用、独立生理数据、设备精度与样机评审均未验收。
