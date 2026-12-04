# GLM-H17-120 交付报告：可复用康复练习 profile（P1）

## 交付内容（新增 Rehabilitation 模块，3 个源文件 + 1 个测试文件）

### 1. RehabExerciseProfile.cs
可复用练习配置：练习模板 + 侧别 + 训练模式 + 手指控制档案 + 剂量
（次数/保持/休息/节奏）+ 难度策略包络 [min, max]。关键约束：
- **正交双维度**：训练模式（Active/Mirror/Guided/AssistOnDemand/
  PassiveObservation）与手指控制档案（Independent/NaturalCoupled/
  RestrictedActive）独立选择，互不绑定。
- 难度策略只允许在配置包络内取值（`ClampDifficulty`）；ROM 与辅助
  authority 不在策略可写范围内。
- 每通道 ROM override 只能收窄，运行时仍须对全局 limits 再钳制。
- provenance 语义：一切记录标 `CONFIGURED_SOFTWARE_PROFILE`，不冒充
  个体临床测量。

### 2. HandExercisePattern.cs
连续参数化目标模板（非骨骼动画、不替代用户动作）：
直手、钩拳、全握拳、桌面手、单指屈伸（index/middle/ring/little）、
多指组合、拇指逐指对掌四步序列。`TargetAt(phase)` 在 0..1 相位内连续
插值、域外钳制，可被节奏/难度策略/时间驱动。

### 3. RehabSessionRecorder.cs
剂量与暂停记账：按 dt 推进 Close→Hold→Rest 循环，逐次完成回报；
Pause/Resume 计入 PauseCount 与 PausedElapsedS（暂停不推进剂量）；
难度策略经包络钳制后生效（默认只缩短/延长保持时长，不碰 ROM/辅助）；
`BuildRecord()` 产出 NDJSON-ready 会话记录。

### 4. 测试（RehabExerciseProfileTests.cs，7 条）
正交性全枚举、模板覆盖（含非法手指拒绝）、连续插值与域外钳制、
重复/组数记账、暂停记账与 provenance、难度包络双向钳制、profile 校验。

## 验证
- EditMode 定向套件：**7/7 通过**（evidence/targeted.xml）
- 日志已脱敏（残留仅 Unity API 名 Wait/Traits，无用户信息）

## 纪律与边界
- 未触碰唯一 HandInputRouter/VirtualHandHost/HandRigDriver 写入链与
  既有授权边界；未重做解码器/仲裁器；无新依赖/包升级。
- 未宣称患者实测能力；自动调难度不改 ROM/辅助权。
- 训练模式/手指控制档案当前为配置语义（本任务仅暴露可审计 profile，
  spec 明确"不重做解码器/仲裁器"），接入现有 JointCommandLayer 组合
  器是后续接线任务的边界。
