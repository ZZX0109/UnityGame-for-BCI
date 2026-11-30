# GLM-H18-012 — 冻结公共帧契约的 C# validator/immutable copy/26↔27 bridge（P1-TRACKING-FRAME-CONTRACT）

- 任务：`GLM-H18-012`（H18 / P1 / P0优先级，owner: glm）
- 执行日期：2026-11-30
- 基线：`agent/glm-h18-frame-contract` @ `f822f25`（已验收的 H03 接缝提交；隔离干净 worktree）
- 任务规格 SHA256：`8172b456133d1ec3895fb0f6e2e1c84c7efd62bdf55cdd12f8067e1647470e20`
- Unity：2022.3.62f3c1（未升级）；路由 `new-provider/glm-5.3-flash` max，零成本
- 冻结依据：`CODEX-H18-001@5b2b105`（`neuralife.virtual-hand.joint-frame/1.0.0`），CURRENT_SPEC S0.4.0 §4.1

## 1. 前置门确认

- `CODEX-H18-001` 已 ACCEPTED（黑板任务台账）；冻结提交 `5b2b105` 含权威 Python validator（1397 行）、JSON Schema、fixtures 与 golden vectors。
- 派发消息 `MSG-GLM-H18-012-DISPATCH-20261130` 明确：worktree 已就绪、基于 f822f25。

## 2. 交付物（全部新增，零既有源码修改）

| 文件 | 内容 |
|---|---|
| `Scripts/Runtime/Tracking/HandTrackingFrameContract.cs` | ① `Validate(frame, previousFrame)`：忠实镜像 Python 语义 validator——根级 10 键、layout/coordinate 常量、四通道、26 关节（id 1..26 升序、父图无环、name/parent 精确匹配）、`has_pose/valid/measured/confidence/provenance` 四态规则、通道 provenance 固定值（assistance=ASSISTANCE_COMMAND，final=FINAL_OUTPUT）、measured⇒observed provenance、canonical 四元数符号（w 优先，平手 z/y/x）、basis 正交/单位/det±1、前后帧单调性（sequence/timestamp/channel/source 时间、layout/coordinate/clock/origin/source 稳定字段）；② `DeepCopy`：零别名不可变深拷贝；③ `PublicToLegacySlots` / `LegacySlotsToPublic`：显式 26↔27 桥接，slot 0 为显式 Invalid 哨兵，EndMarker 27 永不入 payload；④ `CanonicalBytes`/`CanonicalChecksum`：Neuralife Semantic Canonical Encoding v1（类型标签 + 大端 binary64 + UTF-8 字节序键排序 + signed-zero 归一）；⑤ `ParseJson`：严格 JSON DOM（整数→long，其余→double，拒 NaN/Infinity）；⑥ `BuildConservativeJointsFromSeam`：H03 接缝到公共 v1 的保守映射——`measured` 恒 false（绝不由 IsValid 猜测）、confidence 恒 null、`IsValid=false` 保守映射为 `has_pose=false` + `NO_POSE`、present pose 必须显式声明 provenance、缺失 pose 不伪造为零姿态 |
| `Tests/HandTrackingFrameContractTests.cs` | 18 个 EditMode 测试（见 §4） |
| `Tests/Fixtures/*.json` ×5 | 冻结提交原样 fixture（valid + 4 invalid），供 C# 测试逐字节消费 |
| `evidence/GLM-H18-012-*.xml/log` | targeted/full 测试证据 |

## 3. 跨语言锚定

- 冻结 valid fixture 的 canonical checksum 由权威 Python validator 计算为 `1938019732b357b42d2f006b92d68a72b9439ba7aca34451c5b6e3cadfd875c2`；C# `CanonicalChecksum(ParseJson(fixture))` 测试断言必须复现同一摘要。
- README 三条 golden vectors（`{}`、`{"a":1,"b":1.0,"z":-0.0}`、`{"手":[true,null,"é",1e-7]}`）逐字节十六进制 + SHA-256 断言；`10` vs `10.0` 同摘要。
- 4 个 invalid fixture 的 Python 错误码（`joint.id_range`/`joint.quaternion_norm`/`joint.provenance_conflation`/`channel.timestamp_after_frame`）在 C# 端逐一复现。

## 4. 测试结果

| 套件 | 结果 | 退出码 |
|---|---|---|
| Targeted（`HandTrackingFrameContractTests`，18 项） | `Passed` 18/18 | 0 |
| 全量 EditMode（基线 167 + 新增 18） | 见 §8 终版数据 | 0 |

覆盖：3 条 golden vectors、int/float 语义等价、valid fixture 校验+checksum 跨语言锚定、4 个 invalid fixture 拒绝、14 条变异拒绝路径（schema 常量、负 sequence/timestamp、非法 session id、未知/缺失字段、非单位/非规范符号四元数、NaN 位置、NO_POSE 双向、measured provenance、confidence 越界、通道时间超前）、跨帧时间倒退、session 变更、session 内 layout 变更、DeepCopy 变异防护与 checksum 往返、26↔27 桥接往返与哨兵拒绝、保守 seam 映射（measured 不猜测、NO_POSE 保守、零姿态不伪造）。

## 5. 迭代记录（诚实披露）

- 首轮编译失败 ×2：`DirectoryInfo` 语法、`Rejects` 签名（改为内部先 Validate）、`BuildMinimalFrameJoint` �参。
- 首轮 13/18：最小帧缺 `hands.right`（Python `_keys` 同样要求双手齐全——是测试构造缺陷而非实现缺陷），补双手后 16/18。
- 剩余 2 失败均为测试断言错误：DeepCopy 期望值误用 fixture 数值（应为最小帧的 0.01）；`pose_without_provenance` 变异方式构造错误（应为 has_pose=true + NO_POSE）。修正后 18/18。
- 实现侧全程未因失败而放松：所有拒绝路径与 Python 权威行为逐一对齐。

## 6. 禁令遵守

未安装任何包；未修改 `HandTrackingFrame` 公共字段（validator 消费 JSON DOM，不新增字段）；未 push/merge；未触碰主工作树；无设备能力声明。

## 7. Commit

单一本地提交（本文件写入后 amend 前的 git log 首行）。回滚：`revert` 该孤立提交。

## 8. 终版测试数据（终跑后回填）

- Targeted：`result="Passed" total=18 passed=18 failed=0`，退出码 0（`evidence/GLM-H18-012-targeted.xml`）
- 全量：`result="Passed" total=185 passed=185 failed=0`（基线 167 + 新增 18，零回归），退出码 0（`evidence/GLM-H18-012-full.xml`）
- 提交哈希：见 git log 首行（agent/glm-h18-frame-contract 分支）
