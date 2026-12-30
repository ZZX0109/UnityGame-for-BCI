# EX06 合成试次

四路以同一字节输入独立运行，计时步长 10 ms。V1 保持默认，V2 仅在比较页主动选择。训练、诊断和真人出力均不在本实验范围。

## 原回归

| 策略 | 完成 | 终止事件 |
|---|---:|---|
| NoAid | 23 / 80 | early_release × 21，lost_support × 36，complete × 23 |
| Timed | 57 / 80 | complete × 57，lost_support × 21，early_release × 2 |
| ProgressV1 | 80 / 80 | complete × 80 |
| AdaptiveV2 | 80 / 80 | complete × 80 |

成功转失败 0，失败转成功 0，共同成功 80。

| 共同成功口径 | V1 | V2 | 平均变化 | 配对差 95% 区间 |
|---|---:|---:|---:|---:|
| 干预并集 ms | 1057.000000 | 959.625000 | -9.212% | [-120.3750, -74.8719] |
| 峰值腕偏差 mm | 26.008525 | 25.944242 | -0.247% | [-0.0839, -0.0455] |
| RMS mm | 9.918607 | 9.841054 | -0.782% | [-0.0974, -0.0592] |
| P95 mm | 21.418661 | 21.364002 | -0.255% | [-0.0731, -0.0375] |

## 冻结留出

| 策略 | 完成 | 终止事件 |
|---|---:|---|
| NoAid | 48 / 120 | early_release × 50，lost_support × 22，complete × 48 |
| Timed | 81 / 120 | complete × 81，early_release × 22，lost_support × 17 |
| ProgressV1 | 112 / 120 | complete × 112，early_release × 7，lost_support × 1 |
| AdaptiveV2 | 112 / 120 | complete × 112，early_release × 7，lost_support × 1 |

成功转失败 0，失败转成功 0，共同成功 112。

| 共同成功口径 | V1 | V2 | 平均变化 | 配对差 95% 区间 |
|---|---:|---:|---:|---:|
| 干预并集 ms | 1071.696429 | 984.375000 | -8.148% | [-109.4687, -66.3371] |
| 峰值腕偏差 mm | 25.809913 | 25.599074 | -0.817% | [-0.4061, -0.0807] |
| RMS mm | 10.152717 | 10.011157 | -1.394% | [-0.1716, -0.1153] |
| P95 mm | 21.744211 | 21.589649 | -0.711% | [-0.2436, -0.0809] |

按共同成功的峰值腕偏差增量列出最差五对。可用下方编号在同名目录查看原始输入与 V1、V2 两路完整轨迹。
- input088，25 ms，jitter，峰值变化 +0.00017 mm
- input029，10 ms，jitter，峰值变化 +0.00011 mm
- input089，25 ms，jitter，峰值变化 +0.00011 mm
- input000，10 ms，lag，峰值变化 +0.00000 mm
- input001，10 ms，lag，峰值变化 +0.00000 mm

以下失败试次保留在 120 组分母内。
- input047，jitter，20 ms，early_release，终止于 4100 ms。
- input058，jitter，20 ms，early_release，终止于 4100 ms。
- input073，lag，25 ms，early_release，终止于 4100 ms。
- input106，jitter，50 ms，early_release，终止于 4110 ms。
- input107，jitter，50 ms，early_release，终止于 4110 ms。
- input112，jitter，50 ms，lost_support，终止于 2540 ms。
- input118，jitter，50 ms，early_release，终止于 4100 ms。
- input119，jitter，50 ms，early_release，终止于 4190 ms。
## 保护

| 策略 | 完成 | 终止事件 |
|---|---:|---|
| NoAid | 0 / 30 | early_release × 5，timeout × 5，tracking_lost × 5，side × 5，STOP × 5，unfinished_stage_1 × 5 |
| Timed | 0 / 30 | early_release × 5，timeout × 5，tracking_lost × 5，side × 5，STOP × 5，unfinished_stage_1 × 5 |
| ProgressV1 | 0 / 30 | early_release × 5，timeout × 5，tracking_lost × 5，side × 5，STOP × 5，unfinished_stage_1 × 5 |
| AdaptiveV2 | 0 / 30 | early_release × 5，timeout × 5，tracking_lost × 5，side × 5，STOP × 5，unfinished_stage_1 × 5 |


共同成功组按试次成对重采样 5000 次，随机种子 9281。全量共同时间窗见 windows.csv，失败时提前终止的轨迹不参与缩短干预的判断。
V2 达到任务书的候选门槛，历史峰值平均 25.944 mm，仍未达到进一步优化目标 22.80 mm。保留 V1 默认。下一轮用新的开发集研究低频输入下的滑移预警与下降阶段到达误差，保持抓取阈值和主动释放不变。
单条轨迹的 enter、exit、release 和 completed 为从零开始的 10 ms 帧号，segments 为毫秒半开区间。channelPeak 按五指每指四通道排列。限速和辅助重叠的步只计一次。
