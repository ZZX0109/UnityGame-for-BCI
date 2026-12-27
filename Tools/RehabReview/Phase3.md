# 标定、离线演练与试次复核

建议使用 Python 3.12，从 Tools/RehabReview 执行。所有输出都应写到工程以外的新目录。未连接 Unity、PICO 或传感器。任何演练只确认数据和事件流，不会通过现场验收、触发动作或判断治疗效果。

## 1　记录版本和凭证

```sh
python -B inventory.py ../.. /path/goose /path/arm > versions.json
python -B pose_review.py > pose-template.json
python -B pose_review.py --input pose-template.json > pose-report.json
```

inventory 从 Git HEAD 枚举场景、包、已知协议和测试入口，另标记本地更改。播放器与头显固件为未知，不能据此声称构建匹配。pose-check/1 的 42 个检查点涵盖左右手、三个转动轴和四指对掌，各有正常、零输入和未达阈值。角度是相对中立位的度数，指尖坐标为同空间毫米值。只在目标达成的采样时刻检查是否应该增加得分。外部需要在保存场景的正常输入路径取得唯一写入者列表、骨骼、提示与得分，与独立参考配对。模板的数值和提示不是产品规范。即便一致也不会把 fieldAccepted 置真。

## 2　准备和冻结计划

双击 [designer.html](designer.html) 可录入匿名设备和试验数据并重新导入。首次佩戴、手侧、场地或构建更换均须重新测量。每次重连或重启使用不同的正整数 session，避免重复加载旧计划。A、B 在实验记录中预先对应基线与候选。每个目标的配对数须为偶数，跨目标顺序由随机种子决定。坐标为工位参考系下 XYZ 毫米值。当前提供矩形操作范围，不检查碰撞。提示只允许用于练习。

```sh
python -B protocol.py --seed 107 --out rehearsal
python -B protocol.py --config session.json --out frozen
python -B protocol.py --config session.json --locked frozen/plan.json --events session.ndjson --out inspected
python -B protocol.py --config remount.json --previous session.json --out remount
```

第一条为合成参考计划、正常流和 14 种异常流，按模型时间回放。其他命令使用当前时间核对本地标定和手侧。标定时间须含时区，已过期不能重放。摘戴比较要求除佩戴批次外的设置完全一致。复算 SHA-256 检查计划与配置是否一致，不能证明操作者身份，也不能防止同时改写两个文件。冻结后的配置及审核记录另行只读保管。

事件格式见 rehearsal/nominal.ndjson。seq 从 1 连续增长，session 为本次正整数，side 为 Left 或 Right，t_ms 和 received_ms 为相对本次起点的同钟整数毫秒，pos_mm 为工位三维坐标。只读适配器能用 replay 接受相同协议的迭代器。start、contact、hold、release、finish 只检查顺序和时间，不能替代独立取放证据。错侧、跳号、超时、暂停、失追、停止、重连、退出或数据结束不完整均中止，原尝试保留，恢复需要新会话。JSON 语法损坏会阻止生成报告。非空 reason 必须回查。无命令输出、无硬件 API。标定与工作区仍须现场评审。

review-guard/1 将场景、次数、比例、延迟和深度上限绑定。它是预先登记的复核条件，不自动改变训练或评分。取放的物理规则另见 [transfer.md](../GripReview/transfer.md)。应用前须逐项核对，跨场景配置不接受。

## 3　从取放报告生成筛选表

```sh
python -B ../GripReview/transfer.py --demo --out trial-a
python -B dashboard.py trial-a/results.json --out dashboard
python -B dashboard.py first/results.json second/results.json --compare BUILD1 BUILD2 --out changes
```

打开 dashboard/index.html，按来源、构建、手、模式、辅助、策略、任务和规则摘要筛选。点击试次编号或打印报告。全程时长为已记录物理步的时长和，失效段按连续的无效行计，不能都算作追踪丢失。意外解除和延迟来自有效的独立窗口。中断次数与段数分开。重试使用已记录的 retry 或明确提供的非负整数 retries，缺测留空。未测行只有计划条件，无实际辅助状态。缺少配套标注的试次不报意外解除次数。

summary.json 里 comparisons 按相同条件并列两个版本的流程完成数、中止原因、缺测原因、时长及重试中位数。不同操作者或样本构成可造成变化，不能用于因果推断。需个体配对时使用 transfer.py 的 pairs 和 retests。重复文件或同一 SHA、试次、物体与手侧组合被拒绝。空输入不会产生变化率。

## 4　可选 R4 对照

```sh
python -B run_checks.py --goose /path/goose --arm /path/arm --r4 /path/r4 --r4-python /path/venv/bin/python --urdf /path/right.urdf --out checks.json
```

在可信独立检出目录运行，按 [R4 文档](https://github.com/ZZX0109/UnityGame-for-BCI/blob/5b84784f8ddaaebaca12b231750cd6e332ee86d0/Docs/BCIMotorLab/LOCAL_VALIDATION.md) 安装测试依赖并验证 URDF。本版基线 14 组加 R4 两组。Linux 跳过 Windows 专用检查时返回非零并标记 incomplete。其余失败必查终端记录。seeds 为演示种子，非所有内部回归种子。测试中注入非零退出验证阻断。Unity、Windows、PICO 及设备未在此脚本验收，releaseBlocked 始终为真。运行结果仅描述本次检出，提交后请重跑。
