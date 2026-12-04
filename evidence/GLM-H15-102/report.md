# GLM-H15-102 交付报告（r1）

- **分支/工作区**：`agent/glm-h15-102-model-intent` @ `VH72-dev-20261204/glm-h15-102-model-intent`，基线 `a0fb647`（干净）
- **规格**：spec v4（`e508a7c4`），三依赖均 ACCEPTED（GLM-H15-101 v5 / DS-H15-023 v26 / CODEX-H15-003 v5）
- **路由**：模型帧 → 现有 `HandSynergyInputProvider`（inferred）→ 现有 `HandSynergyDecoder` → 现有 Router 消费；**无第二 provider、无 Router/Host/Driver 改动**

## 实现范围

| 文件 | 改动 |
|---|---|
| `LowDimensionalIntentFrame.cs` | 新增：版本化模型帧值对象 + 自校验 + 类型化 `IntentFrameRefusal` 词表（16 种拒绝码） |
| `HandSynergyInputProvider.cs` | �一修改：`TrySubmitModelFrame` + `BasisFingerprint`（FNV-1a over basis JSON）；legacy MANUAL `TrySubmit` 路径零改动 |
| `LowDimensionalIntentFrameTests.cs` | 新增：19 条 EditMode 测试 + 冻结合成夹具导出 |
| `evidence/GLM-H15-102/*` | targeted.xml/log、csharp-fixtures.json、check_parity.py、python-parity.json、results.json |

## 校验顺序（帧进入解码前）

1. 帧/null/侧自校验（身份、epoch/sequence>0、时间戳单调有限、latent 秩与有限性、authority 冻结域 [0,1] 拒绝不裁剪）
2. 基指纹匹配（帧声明 `BasisId` == provider 冻结基 FNV-1a 指纹）
3. 同 epoch 流序（sequence 必须前进、时间戳不得回退）
4. 全部通过才进 `HandSynergyDecoder.Decode`；任何拒绝不动 last accepted pose；**新 epoch 的有效帧替换死 epoch 姿态**（声明的 clear 语义）

## 测试证据

- **EditMode**：19/19 通过，Unity exit 0（`targeted.xml`）：帧校验 8 条 + provider 行为 11 条（含零辅助 bit-exact、lane 分离、陈旧/回退/错基/畸形帧不产生 ghost pose、双侧独立、legacy MANUAL 流不受帧流扰动）
- **Python parity**：`check_parity.py` 消费 C# 导出的 4 个冻结合成夹具，经 ACCEPTED 参考实现（`research/virtual_hand/synergy_decoder.py`）重算 4 lane × 20 通道，全部 ≤1e-6 一致（`python-parity.json` parity=true）

## 边界声明

合成/回放夹具 only；无设备/被试/临床主张。本交付为接入层能力——上游配置真实模型源前，用户可操作能力无变化。
