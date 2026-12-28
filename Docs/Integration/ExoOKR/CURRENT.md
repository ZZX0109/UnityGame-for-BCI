# 双轨离线研发

唯一开发树 Dual · feature/exo-okr-offline，使用 git rev-parse HEAD 查看含报告提交。基线 dd37fb1d。当前源码与试验见 [进度](HOURLY_PROGRESS.md)。仅本地提交，无实体写入和对外发布。

- 环境 Unity 2022.3.62f3c1、原 Packages 锁、Python 3.12、.NET SDK 10 运行 net8.0。
- 命令 python -B Tools/R6/check.py --unified --preflight
- 原始证据在同级 DualEvidence-1228-1426，旧 XML 在 D:/NeuralifeQA/UnifiedEvidence-1228。禁止复制患者数据或设备网格到 Git。
- [历史异常](REGRESSION.csv) · [参考](REFERENCES.md) · [原入口](../FEATURE_INVENTORY.md)
- 15:03 已验证杯与入口，运行整体验证，下一步区分握距与支持失效。人工操作和穿戴未验收。
