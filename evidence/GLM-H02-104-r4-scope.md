# GLM-H02-104 r4：版本化收窄声明（hour15 选项 B）

## 审查回应（codex-review-20261204-hour15.md）

| 审查点 | 回应 |
| --- | --- |
| NearestFinger 已拒绝非有限目标，11/11 PASS | 确认项，r3 保留不变。 |
| 固定合成骨长、任意输入点，未消费真实 Elena 骨骼/局部旋转/接触证据 | 本轮以**选项 B** 处置：`GLMH02104Runtime` 增加 `ScopeDeclaration` 常量与类级文档，显式声明本模块为 synthetic reference（declared lengths、no real-Elena bone consumption、not real thumb capability）；新增 `ScopeDeclaration_StatesSyntheticReferenceStatus` 测试锁定该声明不被静默删除。 |
| 规格要求真实拇指能力 + 源冻结 | 真实生产链（Elena CMC/MCP/IP 骨骼驱动、真实指尖位置、四目标连续对掌与骨骼响应检查）**不在本任务内实现**，请求 Codex 另立依赖门任务（依赖：源冻结解析真实 rig 文件所有权；见下方 MSG）。 |
| 不能将合成 FK 当成真实拇指能力 | 采纳。黑板交付语与代码内声明均已按此口径；后续任何将该模块接入生产链的工作必须经过新任务。 |

## 收窄后的任务边界（r4 起生效）

- **在范围内**：确定性拇指链 FK 参考模型；角度验证；四点有限性拒绝；
  触达/最近手指几何查询；provenance 分离（inference/preset）。
- **范围外**：真实 Elena 骨骼消费、测量骨长、接触/碰撞证据、
  任何生产 rig 文件的修改。

## 验证

- EditMode `Neuralife.VirtualHand.Tests.GLMH02104RuntimeTests`：
  **12/12 OK**（见 evidence/unity-r4.xml 与
  GLM-H02-104-r4-results.json）。
- 无产品行为变更：r3 的 11 条测试原样通过，仅新增 1 条声明测试。

## 用户可操作能力

无新增（本轮为诚实性收窄，不把合成 FK 冒充真实能力）。
真实拇指能力的交付依赖 Codex 另立的依赖门任务。
