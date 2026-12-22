# R3C EEG 算法性能对照

> 同一 Ofner2017 历史回放；R09–10 已被历史实验反复查看，仅为冻结回归，不是全新盲测。

**结论：保留原版。** 主候选：`upstream`；方向候选：`无`；连续候选：`无`。

## 固定历史回归

|方法|提示/540|张手/180|握拳/180|静息判动作|拒判|方向/360|静息启动|受影响静息段|静息活动秒|连续张手|连续握拳|无反向|正确启动|反向段|延迟中位ms|延迟P95 ms|单步中位ms|单步P95 ms|
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|---:|
|original|245|61|61|37|94|209|65|74|58.000|59|91|97|107|146|1645.508|2453.320|0.000|0.000|
|upstream|288|73|66|31|0|210|65|74|58.000|59|91|98|108|145|1645.508|2439.746|0.000|0.000|

所有提示任务分母为 540（每类 180）；方向诊断分母 360。连续静息为 180 个两秒评分窗，共 360 秒，不能外推为自由静息全天表现。

## 验收保护

```json
{
  "tested": true,
  "reason": "验证集没有候选通过全部保护条件"
}
```

保护条件：首次受影响静息段和总误启动均减少；静息活动、反向和方向翻转不增加；张手、握拳、正确启动及无反向命中不下降。P95 延迟增加超过 250 ms 单独记为代价。

## 逐人配对区间与敏感性

|比较|差值|95%百分位区间|改善人数|退化人数|最大退化|
|---|---:|---|---:|---:|---:|
|upstream_vs_original.cue.correct|43|[24.000, 61.000]|12|2|-2.000|
|upstream_vs_original.cue.direct_correct|1|[-10.000, 12.000]|6|6|-2.000|
|upstream_vs_original.cue.open_correct|12|[-3.000, 26.000]|8|3|-3.000|
|upstream_vs_original.cue.close_correct|5|[-7.000, 17.000]|6|4|-2.000|
|upstream_vs_original.cue.cross|-10|[-22.000, 2.000]|2|9|-4.000|
|upstream_vs_original.cue.rest_active|-6|[-16.000, 2.000]|3|5|-3.000|
|upstream_vs_original.trace.rest_entries|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_original.trace.rest_affected|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_original.trace.rest_active_s|0.000|[0.000, 0.000]|0|0|0.000|
|upstream_vs_original.trace.open_hit|0|[-3.000, 3.000]|1|1|-1.000|
|upstream_vs_original.trace.close_hit|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_original.trace.correct_start|1|[0.000, 3.000]|1|0|0.000|
|upstream_vs_original.trace.opposite|-1|[-3.000, 0.000]|0|1|-1.000|
|upstream_vs_original.trace.clean|1|[0.000, 3.000]|1|0|0.000|
|upstream_vs_upstream.cue.correct|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_upstream.cue.direct_correct|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_upstream.cue.open_correct|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_upstream.cue.close_correct|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_upstream.cue.cross|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_upstream.cue.rest_active|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_upstream.trace.rest_entries|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_upstream.trace.rest_affected|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_upstream.trace.rest_active_s|0.000|[0.000, 0.000]|0|0|0.000|
|upstream_vs_upstream.trace.open_hit|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_upstream.trace.close_hit|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_upstream.trace.correct_start|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_upstream.trace.opposite|0|[0.000, 0.000]|0|0|0.000|
|upstream_vs_upstream.trace.clean|0|[0.000, 0.000]|0|0|0.000|

区间按受试者配对重采样 10,000 次，随机种子 20261222；滑动窗口不作为独立样本。逐人完整结果与逐排除敏感性保存在受控本机 `by-subject.json` 和 `intervals.json`。

## 结果解释边界

分数未经临床或在线概率校准；验证集仅用于冻结选择。没有新受试者、独立日期、快速重复动作或真实连续自由静息数据，因此不作在线泛化、安全性或临床结论。任何候选均未接入 Unity、设备或默认解码器。
