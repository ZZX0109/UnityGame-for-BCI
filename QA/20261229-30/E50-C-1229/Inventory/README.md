# E50 本机历史与资产快照

当次比对范围、主版本依据与交接见 [Integration-C](../../E50/Docs/Wheelchair/E50/Integration-C.md)。

|文件|记录范围|
|---|---|
|Assets.csv|1,026 条。E50 专属工作树的 Wheelchair 及设计资产 153 项，全量旧交付 869 项，Downloads 两份 E50 文档，原版加探针 XML 与旧遮蔽包各一份。含本地时区与 Git 源文件摘要。|
|Verification.csv|两次旧交付的 SHA256SUMS 各 341 项均通过。范围仅限各交付清单所列文件。|
|Geometry.csv|5 个历史 GLB，含两次正式导出、两版过程件及 V2 同网格副本。|
|TestRuns.csv|旧试次 XML 的时间、摘要与逐项校验结果。Original.xml 是 V2 增加探针后额外运行的一组，单列 66/70。|

此快照采于继续开发过程中。工作树源文件在该时刻的摘要可能不同于最终提交。若需复算，请在相邻的独立目录另存 asset_inventory.py 后运行，避免覆盖已有清单。保留原本机资料和授权范围。
