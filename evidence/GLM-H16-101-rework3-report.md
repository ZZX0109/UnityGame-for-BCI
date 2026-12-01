<!-- rework 3 (v8 审查打回修复), 2026-12-02 -->

## 修复（`H16/glm-h16-101.cs` RecordingDeliverySink）

审查核心：DeliverDue(now) 写死 ObservedTime=injectedTime、DeliveryError=0，
无论实际调用多晚——宿主侧迟到完全不可见。修复：

1. **scheduled vs observed 分离**：ObservedTime 记录**实际** now；
   DeliveryError = now − InjectedTime（准点为 0，迟到量化为正数）；
   TotalLatency = ObservedTime − SourceTime（含 lateness）。
2. **非有限时钟拒绝**：DeliverDue(NaN) 抛 ArgumentOutOfRangeException，
   sink 永不盖非有限戳。

## 新增回归

- Rework3_LateDelivery_RecordsActualTick：晚 0.5s 调用 →
  DeliveryError=0.5 精确记账，TotalLatency 含 lateness
- Rework3_PunctualDelivery_KeepsZeroError：准点调用误差 0
- Rework3_NonFiniteDeliveryClock_Refused：NaN 时钟拒绝、零交付

## 测试证据

**12/12 通过，EXIT=0**（`evidence/GLM-H16-101-rework3.xml`）。三个 r2
旧测试随新契约更新：DeliverDue(double.MaxValue)（会把 MaxValue 记为
ObservedTime）改为具体准点时刻；R2_InjectVsTotalLatency 的 1e6 flush
现在断言 DeliveryError=1e6−InjectedTime（该场景本就是极端迟到交付）。

## 诚实范围说明

1. 测试 schedule 首版用 float 手算（10.0+0.15+jitter），与 sink 内部
   double 精度的 InjectedTime 差 1e-9 级导致准点调用返回 0——改用
   cue.ScheduledTime（double）后消除。float 尾差在三个测试连锁暴露，
   全部为测试侧问题，产品代码一次正确。
2. 插入位置错误导致一次 CS1513/CS0106 结构错误——git checkout 恢复后
   干净重插。
