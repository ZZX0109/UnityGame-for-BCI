# E50 早餐订单离线核对

在 GooseLink 根目录使用 Python 3 标准库。以下例子把每个会话的日志放在同一个证据目录里，报告另存。脚本只读取日志，不启动游戏或设备。

~~~powershell
python -B Tools/GooseCove/test_station_audit.py -v
python -B Tools/GooseCove/station_audit.py --orders .\evidence --stations .\evidence --all-stations --require-metrics --out .\audit
~~~

打开 audit/audit.html，在总表点订单名，再展开操作过程。audit/audit.json 包含问题、逐单时间线和按输入来源、关卡、布局、手侧、种子、平台、构建、辅助与许可区分的统计。对齐返回 0。记录缺失、重复、冲突或没有可核对订单时返回 1。中止本身属于有效终态，结构一致并不表示玩家完成订单。

- 两个输入目录均递归查找。订单目录需有 order-*.jsonl 及其同名 .result.json。站点目录需有包含完整会话的 station-index.ndjson。用不同目录对照本机历史记录时，默认只查订单覆盖的会话。加 --all-stations 后还查完全缺失订单的 C 会话。独立练习和模拟许可不参与联动统计。
- 按 session 和 epoch 核对一次许可与一次结算。用 runId 绑定 D 的事件与结果，分别按 D 的 seq 和 C 的 sequence 排序。C 取消没有内层结果时核对外层原因。各时钟分别处理，表中毫秒取自 D 的 ms 和 activeMs。
- 每次 reject 或 cancel 计一次错误。只在取放过程完整后确认一件。双件 1/2 可暂停后在同局恢复，也可中止后用新许可重开。重开通过 retryOf 指向原单，重新从 0 件起算。旧日志未记统计时可省略 --require-metrics，报告会标注按过程重新统计的订单。
- 可选的 scenario.jsonl 每行记录 runId、scenario 和布尔值 lateRejected。只有夹具实际注入上一局迟到输入并验证拒绝时才标 true。Synthetic、Mouse、External 分开统计。合成测试和外部输入标签均无法证明真人或头显验收。
