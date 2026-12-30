# R6 独立只读诊断

**不能替代原预检。** 审查脚本不会调用或修改 Opt/Tools/R6/check.py，不会复制整树、重置、暂存或清理任何内容。Git 命令全部带 --no-optional-locks。只在当前证据目录创建新结果。仅用于分析 Opt 候选，正式预检仍以原命令退出码为准。

从工作区根目录执行以下指令。

```powershell
python -B A-Verify-1229-1008/R6Review/audit.py
python -B A-Verify-1229-1008/R6Review/test_audit.py
```

- 每次生成时间与短 SHA 命名的新目录。summary.json 给出完整 SHA、原检查规则对应 Git 对象、祖先关系、工作区和提交分项。退出 2 表示发现拒绝项或仍待核查的问题。退出 3 表示期间 HEAD、分支或待处理路径集合改变，请在空闲时重跑。退出 1 表示脚本异常，不能使用部分输出。即便退出 0 也只说明该独立检查没有发现问题。
- 基准采用 Tools/R6/trial.py 中的 3fae62b12af3772727d4177a7f3d315ff0f29958。固定当前 check.py、trial.py、wheelchair.blobs 三个 Git 对象。规则版本变化会中止诊断。分支仅按本次 Opt 的精确名称和三个祖先核对。
- commit.csv 列原基准到固定 HEAD 的变更。用 git cat-file 读取差异中的附件内容，另取全局 Assets 的 .meta。commit-blockers.csv 列越界路径、被拒后缀、大小超标、LFS、受限内容和固定轮椅样本不一致。清单不含敏感内容片段。commit-binary.csv 用前 8,000 字节 NUL 字符作二进制提示，出现二进制本身不等于原规则拒绝。
- pending.csv 包括暂存、未暂存、未跟踪路径。pending-blockers.csv 只列仍在原基准对工作区范围内的未提交拒绝项。工作区中已因路径、大小或后缀被拒绝的本地轨迹与附件按原判定顺序停止内容读取，标为 rejected_before_content。该标记不能解释为内容扫描通过。live-paths.csv 标明原范围内哪些路径与 HEAD 不同，已提交拒绝项与未提交拒绝项分别保留。读取工作区期间可能有其他写入，脚本仅检测 HEAD、分支、路径集合变化以及被读取内容的修改时间，避免在 Unity 写入时给出最终结论。
- commit-guid.csv、workspace-guid.csv 分开列全局 GUID，另存冲突清单和 R6 双向 .meta 对应问题。四种原范围 git diff --check 只保存状态和行号。库存按原定义核 65 行与全部 ID。
- 20261229-103156-168384-0f63dcec6f 结果为退出 2。原路径白名单已拒绝 17 条提交路径，另有 1,886 条工作区拒绝项。七组纯合成边界检查见 tests.txt。首个未产出 summary.json 的时间目录为调试时固定对象校验中止，未形成结果。

