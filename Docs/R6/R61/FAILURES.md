# 首次失败、最差案例和故障恢复

## 续作中保留的反例

|样例|定位、修复或仍缺的证据|
|---|---|
|A12、X01、X05|UCI 类别 6 召回约 72.85%，宏 F1 仍未达标。2 号跨日个人校准漏闭合。d6e01cc 只增加独立取放验证，完整任务不缩短、不续接|
|E13、E16|4ab2e21 修正解剖标志点。11 号四点第 450 帧最大误差约 282.69 mm，低观测档未解决|
|D16|4440d28 受力再分配后，78081 仍滑移 9.55 mm。0e900e2 的 81025 捏握由成转败，未替换原独立引擎策略|
|组合横移和旋转|d181361 处理 77098 偏轴。2478980 短缓动使 83009 第二步失抓。1cbc4ac 修复失抓但 85035、86044 压入过深。7310c50 逐指减压，三个确认组无新退步。四组逐帧对照见 review.py --followup|
|F13|82068、82070 在 Settle 末端偏差 35.96、35.74 mm。7af59d3 的 Fast 在两例均恢复，旧控制仍可重现|
|C14、X03|80015 误带、80048 未翻。旧版 30 mm 绕孔也成功，8a8e365 拒绝孔外穿越和半程。布片 46 次仍超过内部应变筛查|
|测试修正|最初的取消测试用了另一伸手策略，先触发 early_closure。改为同一耦合动作后验证取消。增加 Fast 时独立编译报 CS0117，补全 C# 枚举、控制和界面后重测通过|

[输入范围与重放命令](FOLLOWUP.md) · [所有配对试次索引说明](followup/audit.json)

## 早期试次

[逐策略失败索引](evidence/cases.csv) 的 first 与 worst 来自实际行，regressed 应结合 [同条件配对表](evidence/paired.json) 解读。与较强或不同故障的对照相比，同一个策略可能同时有好有坏。没有失败时不构造虚假样本。下文只讨论离线行为。

## 最值得复查的三组

1. **4 号实录误握。** [旧版](day.json) 的 day1、session2_participant4_gesture17_trial1 是静息。单次握拳触发在 3460 ms 判定、3500 ms 接受，旋转和回正后于 8280 ms 空中释放。只看成功列会掩盖误操作。0eb3af6 在动作层要求额外 200 ms 连续接受，收到失效、乱序或无新决策就停止。该例现在 no_fresh_close。2 号同样校准的真实握拳相应漏了门的转动时段。对比 [guarded](evidence/guarded.json)，不要复用旧单次事件模式作连续控制。UCI 的类别判断未因动作门槛改变。
2. **75016、75045、75080、75099。** 827cec6 在第 162 步失去拇指一帧，重抓后落桌。旧法落桌仍下压，触发连续三帧深穿。98a29e8 在接近支撑面时仅减缓指垫下降。四个已知例均由 sustained_penetration 转成成功，判定门槛未变。77000–099 独立批次保留 34 例失败，21 早闭、6 失去支撑、6 退出保护、1 空中掉落。归档的旧失败字段未覆盖。
3. **77098。** 原先机构在旋转中丢失对准时先发退回，随后才触发 extraction_lock。a812655 将联锁移至命令前。当前第 295 个样本，5880 ms，角度 54.571°，深度 20 mm，仍为 locked_contact_loss，物体未被拉出。下一步需在旋转约束下验证支撑力和回正可行性。不能直接开锁或用上一帧的错误指令继续驱动。

## 六模块与联动的反例

|模块|正常、失败和恢复|还缺什么|
|---|---|---|
|A / X01|合成握拳开门，静息 no_close，平线或丢包 signal_loss。时间回退、空记录与断流后需重新暖窗。4 号静息反例见上|另取整段连续、标有握紧与主动张开的实录。不能把五秒独立片段串起来充数|
|E|双实现 FK 选帧一致。01 三点在 1517 帧 284.3 mm，11 三点在 346 帧 315.1 mm。各档第一个超限索引均为 10。增加踝部后 11 号六点最差 461 帧 179.7 mm，主要剩膝部误差。01 失追后能恢复，11 不能|需要五名以上有授权的新主体、坐姿和脚底约束实测，缺同姿态腕部影像与碰撞标定。不要用隐藏点喂入求解器|
|D|73021 首次 reduced 辅助滑移，73221 最差。极滑 73274 滑移。76034 手动成功而指位规划失败。evidence/faults.json 的 reacquire 同一 key-1 在第 38 步无持有人，第 112 步再次抬起|更重和低摩擦时支撑不足。需测真实接触和对指力分布，不能以拒绝率代替完成率|
|B / X02|手动钥匙 72001 首败、72073 最差，批头 72000 首败、72012 最差。22 mm 偏离时手动失败，提示零辅助，有界模式退回再试。错齿/脱槽、旋转中断另测|脚本和模拟观察没有真实手抖、柔顺和插入力标定。应保留超预算和错轮廓失败|
|C / X03|海绵 72003 首败、72064 最差，4 子步恢复。纸页最近策略 72002 仍失败。孔板 72004 首败、72094 碰撞，弹性孔缘可通过。断流清除夹持，重抬是独立条件|4 子步双角折叠稳定但 CPU 慢，单角和失去一角未解。真实毛巾、纸张和布扣未测|
|F / X04|72000 有界也可能未到位，72004 为最差样例。零输入、反向、卡住、时钟、传感矛盾、撤销、轴错和目标移动单列。取消后新会话重新提供意图。X04 缺胸部 missing_chest、不可达 unreachable|仅合成轴差和估计正功。真实被动外骨骼需按相同主体、目标匹配|
|X05 与组合|71004 同一物体完整走通。72001 提前闭合，75004 即使提示仍可能腕部未到。空中松手掉落，持续丢拇指失去支撑。旧意图清除后必须中立并再次握拳|预设腕轨迹，受限仿真。持续实录输入不足，原 52、耦合 84 与失指 66 分别保留|

## 原始 65000 与 65011

在仓库根目录执行。历史恢复使用归档参数，不能用只传 seed 的新场景代替。

```bash
python -B Tools/R6/r61.py replay --task X05 --seed 65000 --report ../orig-65000
python -B Tools/R6/r61.py replay --task X05 --seed 65011 --report ../orig-65011
python -B Tools/R6/transfer.py ../diag diagnostic
python -B Tools/R6/review.py ../key-review.html --verify
```

历史 100 组有 34 次 X05 提前闭合，其中 31 次 X04 也失败，剩余 65011、65020、65041。原 65000 两臂都在 2700 ms 提前闭合。另见 [同一 profile 单因素诊断](evidence/vary.json)，65000 和 65011 在统一任务中均未进腕部范围，单独把启动推迟 280 ms 仍失败。仅改合成输入强度至 1.0 时，二者腕部进入 1180 ms、接触 1700 ms、接受 2500/2460 ms。诊断没有改变原记录，不能据此推测真实患者原因。

## 在本地复测

```bash
python -B Tools/R6/r61.py demo --source grabmyo --task X01 --data ../R61-cache --person 4 --calibrated --rest
python -B Tools/R6/r61.py demo --source grabmyo --task X05_key_unlock --data ../R61-cache --person 4 --calibrated --rest
python -B Tools/R6/r61.py demo --source grabmyo --task X05_key_unlock --data ../R61-cache --person 3
cd Tools/R6
python -B -m unittest -v test_temporal test_unlock test_socket6 test_E test_rigid test_fabric test_coupled
```

开门直接显示结果，组合输入 run、stop 165、quit。缺数据或散列不匹配应拒绝。记录只提供闭合，手腕轨迹和预定释放另有明确脚本。复核四条落桌回归可在 Tools/R6 运行下面的 Python 片段，对照交付包的 paired-traces。

```python
from transfer import coupled_trial
from unlock import scenario
for seed in [75016, 75045, 75080, 75099, 77098]:
    for brake in (False, True):
        frames = []
        r = coupled_trial(scenario(seed), fault="recover", regrasp=True,
                          brake=brake, trace=frames)
        print(seed, brake, r["ok"], r["reason"], frames[-1]["ms"])
```

## 测试自身的失败

80f29af 首次全量两种入口都报 test_evidence.Evidence.test_source 失败。原断言只扫描 Experiments，光学适配器引用了 Scripts 下的 VirtualHand.Runtime 和 Packages 下的 UpperLimb.Core。e822a7d 直接读取两份真实定义并核对依赖和平台，保留禁外设与网络检查。之后 78/78。0eb3af6 再加空流、错序、过期和短脉冲检查。初版空流报 UnboundLocalError，持续监测第一版还保留未来 open，均修复后通过。Editor 仍需独立编译。
