# Neuralife B 交接 · 2026-12-29

## 查看与启动

在已授权的 ZZX0109/UnityGame-for-BCI 工程中使用。先看 B_MANUAL.md、B_ACCEPTANCE.md、B_REPRODUCE.md。若使用同机 E/Release-a1d56b28/Windows-a1d56b28，运行 Neuralife.exe → 外骨骼与遥操作 → EX02 专项。E 是 Dual 同级 DualEvidence-1229-0834。Unity 2022.3.62f3c1 的入口为 Neuralife → 00. Project Dashboard → 外骨骼与遥操作。

- 分支 feature/exo-okr-offline，本地 edfc11696b4022185220b89b3fcb1033dd812a86，工作区干净。与 4f592722 相比有 40 个本地提交，changes.txt 仅供逐条查阅，早期共享模块改动不在此补丁内。
- 运行时与测试源 a1d56b280b87c6ba6e43e793bc3273179d9396ed。三棵树见 revision.txt。B 离线研发 602474282232a933318db91fda26ee9162bdbd85。原菜单保留，BPractice 的空杯是解析代理，A 仍需供给权威接触与统一计分，C/D 只按本地值夹具验证。手动体验及设备未签收。
- 最新全量结果为 EditMode 1163 过、0 败、6 跳，PlayMode 413 过、8 败、9 跳。补测独立。first-failures.csv 列出所有失败及原断言，transfer-count.csv 核对七项，release407.csv、tray610.csv 用于检查模拟抓放的第一处分歧。inspect_B.py 只在有本机证据时复算表格。

## A 核对增量

13:24 只读复核发现 A 本机候选 fc5b9d97d0920cb7b1c1149a89148e6e8a6e4f07 已经由 6e414d1d 接入 B 运行时、43b2da89 接入离线对照。86 个文件与 B 的 Git 对象逐一相同，范围内无额外工作区差异。再次正向校验因已有改动而拒绝，git apply --reverse --check 通过。**当前 A 候选不需要再应用补丁。** 早期 9ab250a3 的差异仅供复原和评审。此核对没有修改 A，也不说明 A 的当前全量结果。跨场景的权威接触、实际独立观测与计分仍需 A 验证。

1. B-source.zip 只包含 86 个 B 范围文件和 17 个说明与追踪文件。B-files.csv 包含 Git blob、源文件 SHA256、与本机 A 基准的关系。压缩例是旧合成资源。未包含 Unity 工程的其余依赖、独立 Library、真实信号、用户录制、厂商限制网格、模型或构建包。不能将此包单独作为完整工程启动。
2. 本机 A 的基准 9ab250a301fdb479af8dbe2d14fbcef601740790 已接入早期 B。独立验证曾核对 635a6476 的上述范围。B-60247428-against-9ab250a3.patch 含 12 个修改、14 个新增。先核对本机引用和 B-files.csv。旧基线如需核对，先准备独立干净副本，执行 git apply --check --whitespace=error 后接补丁路径。不要在已接入的分支重复应用，也不要覆盖 A 共享入口、R6 构建和项目设置。patch-proof.txt 的比对在外部临时目录按 Git 内部 LF 完成，使用 git -c core.autocrlf=false apply，仅影响该次调用。
3. 根据 B_REPRODUCE.md 核对依赖、入口、GUID 与回退。DualPanel 由原 UnifiedDesk 路由，EX05 转独立七轴场景。若 A 的接口变化，先对照差异再接入。旧版本可直接用原包或重新取隔离副本。未授权真实硬件、用户数据分发或共享分支发布。
