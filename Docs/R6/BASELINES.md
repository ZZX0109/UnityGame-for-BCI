# 启动核查 2026-12-27 13:49 +08

git ls-remote、status -sb、branch -a、rev-parse、lfs ls-files 与 diff --check 已核。浅克隆，目标分支原不存在。R5 3fae62b12af3772727d4177a7f3d315ff0f29958 干净，独立 detached ../R5 留作 --scope 对照。R3 6ffc1f05d26bfdbc266b8cc251ba869b9bc15cf5 未变。main a73a3a6c 只读。LFS 列表 0，未发现 AGENTS.md。

* R4 Interaction 6f1d0d30 → 0c24fed1e1064d5d15f0176c2826eb5d93633489，13 文件变更含 TraceRules、ClampRules。依据 HandoffChecks 的撤销、重新驻留、单持有方和 stale_step 语义做独立离线映射。
* R4 BCI 89e0d5c1 → 680eb5bb942d3e13d61e5dfdf8fd03461dd5ddd6，5 文件变化。核对 LogicTests 的 seq、tMs、decision、STOP 终止约定。不改 MotorPacket，不接 EEG，无配对融合。两条 R4 都未合入，实际接口联调待验。
* R5 ActivationWindow 要求严格 1 kHz，UCI 首文件间隔 1–12 ms，故仅借鉴去直流。HandRetarget 沿用腕 0 掌 1、26 点与父序。BodyMotion 沿用分段肢长思路，Reach 分解相对位移。TerminalHand 仅映射 M11 开度，RigProfile 的模型限位不能当人体测量。Imagery 只参考时序拒判。PadControl 用原程序复算接触；ArmControl 是六轴工具，无人体肘力矩，不直接移植。
* Debian 13，Xeon Platinum 8573C，配额 4 核 / 16 GiB，初始可用 30 GiB，未发现 NVIDIA 工具。Python 3.12.14 隔离环境，另用 3.11.18 跑 PyBullet 3.2.7 二进制（3.12 编译缺 clang++）。.NET SDK 8.0.428 安装在工作区，Blender 4.3.2。ProjectVersion 2022.3.62f3c1，无 Unity 命令及已核授权。Git HTTPS、UCI、PhysioNet 可读。无真实设备操作。
