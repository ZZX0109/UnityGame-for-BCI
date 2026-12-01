<!-- appended by rework 2, 2026-12-01 -->

## rework 2 (v8 审查打回修复)

审查三点逐一修复（`Assets/VirtualHand/Scripts/H02/glm-h02-106.cs`）：

1. **donorValid 循环内初始化（核心 bug）**：有效性计算原本在消费循环
   内逐指进行——组合手指 0 时，手指 1 的 donor 有效性还未判定，合法的
   index donor 对 thumb 不可见；反之 thumb donor 对 index 可见。镜像
   脉冲因此产生非对称耦合。修复：有效性**全量预计算**后再进组合循环
   （两次遍历，第一次全判 valid，第二次组合）。
2. **公共写边界**：文档注释固化写边界纪律——有显式 seed 时全 20 通道
   从 seed 保留；无 seed 时非本指通道输出**精确零**（组合结果是完整
   20 通道命令，从不部分补丁）。新增测试固化该契约。
3. **互惠镜像测试**：Rework2_ReciprocalMirroredImpulses_SymmetricCoupling
   验证 (1,0) 与 (0,1) 镜像脉冲产生的耦合提升完全相等（0.1），且与
   solo 参照一致（无关手指的 donor 有效性不改变成对耦合）；
   Rework2_LaterFingerDonor_ReachesEarlierFinger 是循环内 bug 的直接
   回归（finger 0 必须看到 finger 1 的有效性）；
   Rework2_WriteBoundary_NoSeedZeros_NonOwnedChannels 固化无 seed 置零
   + seed 保留语义。

### 测试证据（r2）

**15/15 通过，EXIT=0**（`evidence/GLM-H02-106/rework2-editmode.xml`）；
原 12 项回归全保留。

### 诚实范围说明（r2）

两次断言错误如实保留：镜像断言首版比较了不同量纲（thumb own 通道 vs
index own 通道）；solo 参照首版用了 NaN（被拒手指的通道不接收耦合是
**正确**行为，参照场景语义错了）。产品代码两次都正确。

## rework 3 (v11 审查打回修复)

审查三点逐一修复（`Assets/VirtualHand/Scripts/H02/glm-h02-106.cs`）：

1. **无 seed 的完整零填充向量覆盖 held opposition/spread**：ComposeTargets
   新增显式 `zeroFillUnowned` 参数，公共写边界三模式——
   (a) 显式 seed → 全 20 通道从 seed 保留；
   (b) 无 seed + 默认 → **写掩码模式**：非写入通道返回 NaN sentinel，
       被拒手指的 trio 同为 sentinel（不写即不覆盖先验）——裸消费方
       无法静默用零驱动 held opposition/spread；
   (c) 无 seed + `zeroFillUnowned: true` → 显式 opt-in 的完整零填充命令。
2. **seed 含 NaN**：公共写边界上抛 ArgumentException 拒绝——NaN seed
   永不原样拷贝。
3. **invalid targets 不碰先验值（无 opt-in）**：seeded 模式下被拒手指
   trio 逐通道保持 seed 原值（Rework3_InvalidTarget_LeavesPriorIntact
   断言 0.25f verbatim）；mask 模式下为 sentinel。

### 新增回归

- Rework3_DefaultSeedless_IsWriteMasked_NotZeroFilled：默认无 seed =
  mask 模式（unowned = NaN sentinel），opt-in 才有完整命令
- Rework3_NaNSeed_Refused：NaN seed 上界拒绝
- Rework3_InvalidTarget_LeavesPriorIntact：seeded 保持 seed / mask 模式
  为 sentinel

### 测试证据（r3）

**18/18 通过，EXIT=0**（`evidence/GLM-H02-106/rework3-editmode.xml`）。
两个 legacy 断言随新默认语义更新（无 seed 通道从"期望 0"改为"期望
sentinel"）——行为收紧的正确反映，r2 的 zero-fill 测试改为显式 opt-in
调用后原样保留。

### 诚实范围说明（r3）

一次中间失败：mask 模式首版给 owned 通道预置 0，导致被拒手指 trio
返回 0 而非 sentinel——与"不写即保留先验"矛盾，当轮修正。
