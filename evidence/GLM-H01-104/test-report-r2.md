# GLM-H01-104 r2 — HandAnthropometryProfile（冻结范围补齐）

## 冻结范围实现

1. **`HandAnthropometryProfile`**：逐值 provenance 标签（`measured` / `manual` / `rig_derived`）——手长、掌宽、5 指总长、全部骨段，每值一个 `AnthropometryValue{Meters, Provenance}`；`FromRecord` 从原始标定记录以指定 provenance 构造。
2. **确定性重建**：`ReconstructFromRigBaseline(rigBaseline, measuredHandLength, side, time)`——单锚点全局比例（`measured / rig.HandLength`）均匀应用于所有段；纯函数（相同输入字节级相同输出，测试断言 SaveProfile(p1)==SaveProfile(p2)）；锚点值标 `Measured`，其余全部 `RigDerived`。
3. **机器可读工件**：`SaveProfile` 规范 JSON（provenance 原样持久化、往返一致）；`ProfileSummary` 输出各 provenance 计数（`{"measured":1,"rigDerived":...,"total":...}`）；本目录 `results-r2.json` + 本报告随提交跟踪。

## 结果

- 定向 EditMode `GLMH01104Tests` **11/11 PASS**（原 8/8 + 3 个 R2 用例），Unity 2022.3.62f3c1 batchmode exit 0。
- XML：`evidence/GLM-H01-104/targeted-r2.xml`，SHA-256 `2675019e08044ea7932388e0693377a4630b8db34fc358c1c737e61da27446ac`。

## 边界

无 rig/prefab 修改（rig 基线以 `HandCalibrationRecord` 形式作为输入）；标定权威闸门（palm-calibration/v1）与身份/损失语义保持不变。
