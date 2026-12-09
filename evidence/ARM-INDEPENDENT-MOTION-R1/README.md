# Game03 — R1 双臂独立碰撞限幅

## 范围

本轮只验证双侧上肢和手。使用裸露手臂与手部骨骼；`bodySpace` 和躯干胶囊代理固定不动，只作为参考坐标与几何限幅对象，不实现躯干、腿或全身运动。

共享守卫先分别计算单侧安全进度，再检查组合后的双臂路径。单侧躯干代理限制不应降低另一侧的安全运动；两臂之间的共享碰撞约束仍作用于组合路径。

Game03 与 Game04 使用同一份嵌入式 `com.neuralife.upper-limb-core` 0.5.0；本轮确认两边 25 个文件逐文件 SHA-256 一致，聚合哈希为 `b28f2082054478ed8a0fe95c2be1835b7fba69f8745ad9219e75cfcdfeddd609`。

## 回归结果

Unity 2022.3.62f3c1，Game03 arm-only prefab，软件模拟。

| 验证 | 结果 |
| --- | ---: |
| 双臂守卫 EditMode | 8/8 通过 |
| 单侧停止保留对侧运行状态 EditMode | 11/11 通过 |
| 实际骨骼 PlayMode：右臂碰撞限幅时左臂继续 | 1/1 通过 |

PlayMode 中左臂到达安全目标，左侧没有 `CollisionMotionLimited` 事件；右臂收到该事件且没有到达更深的代理穿透目标。每帧读取两侧运行帧，并校验手腕 FK 残差、上臂/前臂长度和静态锚点。

| 读回指标 | 结果 |
| --- | ---: |
| 左手腕位移 | 0.0918 m |
| 右侧目标剩余关节差 | 13.02° |
| 最小左/右代理间隙 | 0.0872 m / −0.00498 m |
| 最大腕部 FK 残差 | 2.14×10⁻⁷ m |
| 最大上臂/前臂长度残差 | 2.24×10⁻⁷ m |
| bodySpace 位移/转角漂移 | 0 m / 0° |

当前代理策略允许 5 mm 分类容差内的小幅负间隙（Contact）；这项几何软件回归不表示零重叠、Unity 物理接触、真实组织接触或临床安全结论。

## 证据

- [`game03-bilateral-collision-independence-runtime.json`](game03-bilateral-collision-independence-runtime.json)：目标、事件、骨骼残差、代理间隙和锚点读回。
- [`game03-independent-bilateral-playmode.xml`](game03-independent-bilateral-playmode.xml) 与 `.log`：实际骨骼回归，1/1 通过。
- [`game03-independent-guard-final.xml`](game03-independent-guard-final.xml) 与 `.log`：双臂守卫回归，8/8 通过。
- [`game03-independent-runtime-editmode.xml`](game03-independent-runtime-editmode.xml) 与 `.log`：运行时单侧停止回归，11/11 通过。

此 Game03 原型单独提交并推送到 `codex/upper-limb-game03-shared-motion-runtime-r2-20261209`。它没有合并到 Game03-Repair 或发布基线。
