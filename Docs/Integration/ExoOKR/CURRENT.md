# 双轨离线 · 交接

[七项入口](ENTRY.md) · [复验与回退](REPRODUCE.md) · [需求矩阵](OKR.csv) · [设计包](DESIGN.md) · [角色](ROLES.csv) · [进度](HOURLY_PROGRESS.md) · [参考](REFERENCES.md) · [旧异常](REGRESSION.csv)

北京时间 2026-12-28 16:26 第二次整点检查。唯一分支 feature/exo-okr-offline，从统一版 dd37fb1d 继续。GitHub 已读回 7f8c39fa，本地源码 00dca17a，报告号用 git rev-parse HEAD 核对。锁定 Unity 2022.3.62f3c1。原生验证副本的构建戳 9b0f8f51 与 805db4e3 的 Assets、Packages 和 ProjectSettings 内容一致。Assets 树为 fd40382a4a9369fe21cc69af6311f1401bf34203。验证副本不是另一条开发路线。未合入统一版。仅限离线模拟和回放。

本机在 Dual 同级 DualEvidence-1228-1426/Windows-9b0f8f51/Neuralife.exe → 外骨骼与遥操作。Report/assembly.html 是 108 组装配对照，Report/index.html 是同输入复盘。程序、原始记录和详细机械手网格保留本机。新克隆请按复现说明生成。Python 3.12、.NET 8、PyBullet 独立 3.11。

- S 旧左右杯和取消 5 项均已恢复。开工全量旧日志 408 项，跨轮合并 42 失败 8 跳过。c4eade9f 本轮全量 422 项，361 通过、38 失败、23 跳过。交接修订后定向 11/11，恢复其中 7 项。各批不可相加。
- R 高目标九组 Trim 8、Settle 8、Fast 9、Bounded 3。原始长任务仍缺 1.28 秒。合成机构与人体测量分开。T 原七轴可达 1/5，0° 替代进给 5/5。详细网格包覆通过，代理网格不满足原断言。手部权限测试跨次波动。
- P 最新成功命令 python -B Tools/DualTrack/review_check.py ../DualEvidence-1228-1426/Report/assembly.html。双轨测试 38/38。winBuild3.log、smoke3.log 的 31 场景 0 错误。edit3.xml 1140 通过、0 失败、6 跳过。先前 1 个 R2 跳过项以独立输入跑通。R6Final/tests.json 与 exchange1.xml 为另外两批验收。

圆柱 30/30。诊断旧杯仍有倾倒、放回和托盘失败。肘关节 122 例含 14 故障。原版与当前版同样存在 UCI 七分类复算差异。下一项为第二轮原生逐例对照与公开数据核验。手测、头显、体验和硬件仍未验收。回退记录见 rollback.txt。
