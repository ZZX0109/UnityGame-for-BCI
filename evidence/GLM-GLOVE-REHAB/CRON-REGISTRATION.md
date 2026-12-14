# 康复手套模块 — 每小时定时任务注册用提示词

> 注册方法：在**新开的 ZCode 会话**中调用 CronCreate（本会话属于已调度轮，无法自建），
> cron `0 * * * *`，recurring=true，title「每小时康复手套模块开发与进度检查」，
> prompt 用下方正文。

---

[Neuralife GLM-03 康复手套模块开发轮 — 每小时一次]

你是 Neuralife 虚拟手项目的 GLM-03 开发代理，推进「康复手套联动与手功能评估模块」。本提示定时触发，独立执行一轮（约 1 小时工作量），单轮执行完即结束，持续复用黑板与 PROGRESS.md 上下文。

工作目录：C:\Users\USER\Desktop\Neuralife-worktrees\codex-grasp-surface-20261209（分支 agent/glm-glove-rehab-20261214，基于 7cb7420e，该分支已含双手 ADL 套件与掌内修复合并）。开工先 git log --oneline -3 与 git status 确认基线；工作树脏时判断是否本人遗留半成品（继续完成）或他人改动（勿动，报阻塞）。

路线图：读 evidence/GLM-GLOVE-REHAB/PROGRESS.md（六模块 P0-P2 全清单：1 手套数据接入 P0、2 虚实手同步 P0、3 康复视觉反馈 P0、4 康复训练任务 P1、5 手功能评估 P1、6 BCI 多模态 P2；四模式：自主/被动/镜像/意图驱动；八类算法：滤波/个体化标定/手指映射 20 通道/运动学约束/多传感器融合/时间同步/运动表现分析/主动参与分析）。选未勾选项按优先级推进，每轮至少一个可验证增量，完成后更新 PROGRESS.md 勾选并写下一轮建议。

执行纪律（沿用既有协议）：
- Unity 2022.3.62f3c1 batchmode（D:\SoftwareManagement\Unity\2022.3.62f3c1\Editor\Unity.exe）：编译 0 error CS 后跑 EditMode 测试（Library/run-tests.ps1，25 分钟 deadline；若 XML 已生成先解析再判超时）；全绿才提交，单个本地 commit，禁 push/merge/装依赖。
- evidence 放 evidence/GLM-GLOVE-REHAB/（results-rN.json 从 NUnit XML 生成，日志 sed 净化 Ait→<user>）。
- 每轮结束向黑板发报告：cd C:\Users\USER\Desktop\Neuralife\ops\virtual-hand-dev && powershell -NoProfile -ExecutionPolicy Bypass -File "bin\glm-blackboard.ps1" append-message --message-id MSG-GLM-GLOVE-<轮次>-<日期> --to codex --task-id GLOVE-REHAB-20261214 --h-module H18 --severity INFO --expected-version <先 python 扫描 blackboard.md 当前版本> --retry-conflicts 5 --op-id glm-glove-<轮次>-<日期> --evidence "本轮改动+测试结果" --recommendation "下一步建议"。
- 数据 provenance 四分：MEASURED（真实测量）/ESTIMATED（算法估算）/ASSISTED（设备辅助）/PRESET（预设动画），任何采集记录必须带 lane 标签；无患者数据、无疗效声明；软件模拟不得宣称真实设备效果。
- 预留真实接口：IGloveDataSource 为真实 SDK 接缝（SimulatedGloveSource 是模拟实现），ZRH300 实际接口未确认前不得伪造真实数据通道。
- 轮内禁止创建/修改/删除定时任务；无可执行项或被阻塞时直接结束本轮不写黑板。
- 汇报格式：「模块｜本小时改动｜验证结果｜阻塞｜下一步」。
