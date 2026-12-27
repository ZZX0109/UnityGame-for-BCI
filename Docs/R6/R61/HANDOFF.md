# R6.1 交接

只继续 r6/six-modules。先读 STATUS.csv 和 PROGRESS.md 最后两条。先看 git status -sb 和 git ls-remote origin refs/heads/r6/six-modules。首次读取远端 7b52d06，接纳 R6 尾批的 e09b7e7 后开始。**被测和已同步实现 e822a7df0e5082e0ec6c90c33bedd3811a3b4072**，统计与验收步骤见 eb2ef96。最终报告提交以会话回执为准。未合并。第 1 次检查在 15:36:46 +08 读钟，长批次都已落盘，无需重启。

从仓库根目录执行，使用全新报告目录。环境见 [BASELINE](BASELINE.md) 和 [测试环境与各 ID](evidence/tests.json)。需要 Python 3.12、NumPy、SciPy、scikit-learn、Playwright、Chromium 和 .NET 8 SDK，PyBullet 对照单独用 Python 3.11。恢复的第一条行为验证命令如下。

```bash
python -B Tools/R6/r61.py replay --task X05 --seed 65000 --report ../R61-resume-65000
python -B Tools/R6/check.py --all --report ../R61-resume-check
python -B Tools/R6/r61.py demo --task X05_key_unlock --source synthetic --coupled --report ../R61-resume-demo
```

65000 的原始两臂应在 2700 ms 提前闭合中止。演示输入 run、off、on、early、retry、open、stop 417、recover、regrasp、quit。见 [验收路线](UNITY_ACCEPTANCE.md)。优先在指定 Editor 检查程序集、播放和独立构建，再去现场。外部人体记录、模型许可和 SDK 见 [数据登记](DATASETS.md)。

回滚实验条件可关闭 Exo、Plan、Center、重抓与制动，或回到旧 lab.py 操作。需要撤销代码时先在干净工作树按 git log --oneline e09b7e7..HEAD 从新到旧检查依赖，使用 git revert <独立提交>，保留历史并重测。期间不改写历史，不碰主分支。各确认批次使用各自冻结实现，只重放指定版本，不用当前版本覆盖历史证据。
