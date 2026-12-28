# 隔离与回退

当前分支 integration/neuralife-unified-20261228。旧开发分支和原工作树保持原状。严禁用清空目录、重写提交历史或整树合并处理故障。

|需要复现的边界|提交|
|---|---|
|上游 R6.1|b7ca171d8aab6c891db053ed36ee9f601c17c6dd|
|Hub 独立移植及原生试次|083e5c4a|
|离线算法与共享控制|beb52c55|
|设备、场景及资源整合|691fd81b|
|首版桌面入口与引用检查|0180be1c|
|轮椅场景注册与 VR 重置|be1557a5|
|桌面启动修复|e1b0de6b|
|第一轮生活动作修复|a07c85d6|
|本轮 Windows 和 APK 运行源码|54918f9cb59fb08f71528596ab8644a887cd2bf3|
|含五项中断与冲突验证|677a7707|

1. 先保存未提交工作，检查 git status --short --branch 及 git worktree list。选一个全新目录。
2. 复现可运行版使用 git worktree add --detach ../Neuralife-recheck 54918f9cb59fb08f71528596ab8644a887cd2bf3。对照实验使用不同目录及对应提交。锁定 Unity 和依赖版本，保持每个工程自己的 Library。
3. 只需试用旧包时直接从对应构建目录启动，不混放 Data 文件夹或 DLL。设备包不自动替换。
4. 若需回退源码，另建修复分支并逐项 git revert，经依赖检查和回归后再评审。资源及 .meta 一并处理。原始分支、已有交付物和原始失败日志均保留。
