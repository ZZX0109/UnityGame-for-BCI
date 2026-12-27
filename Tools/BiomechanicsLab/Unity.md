# D02 和 D04 双指夹持对照

两端读取同一份离线输入。Unity 编辑器用独立物理场景，MuJoCo 使用无界面模型。轨迹来自预设双指夹持试验，不接收设备或患者输入。对照只能说明给定几何、控制和求解器下的仿真差异。

## 运行顺序

1. 在本目录按 [README](README.md) 安装物理依赖，选择新目录生成驱动和 MuJoCo 记录。可选的第二条用 .NET 8 编译编辑器源码中的纯 C# 读入器，验证 1,200 步的单位、坐标变换、接触顺序和篡改拒绝。它不运行 Unity。

```sh
python -B lab.py --out run-mj demo --physics
python -B probe_pinch.py
```

2. 保留 `run-mj/simulation.json` 与模型 XML。将 `run-mj/pinch-drive.csv` **按原字节**交给 Unity 编辑器。每行依次为微秒、单垫沿外侧轴的位置命令纳米数、向上命令纳米数。原始文件使用 ASCII 和 LF，不要经过表格软件另存。固定输入 SHA-256 为 `dbf862e5147e1fc70b972038db565eaebea253cc4eacab8785f5e13b4f2b600d`。Python 写入后读回，C# 先核对摘要再转换为秒和米。超出当前规则的输入需要单独版本与验证。
3. 在本分支的 Unity 2022.3.62f3c1 中打开空场景并进入 Play Mode。确认 Default 层允许自身碰撞。选择 **Neuralife → Biomechanics → Export pinch comparison (Play Mode)**，选中上述 CSV，再指定 Assets 以外的新文件，例如 `pinch-unity.json`。程序同步执行 3 × 1,200 步，结束后取消接触回调并卸载临时场景。不改全局重力、固定步长或碰撞层设置，不覆盖旧输出。若未观察到圆柱与地面接触，程序停止导出，避免把失效日志解释为零接触。此功能只在 Editor 运行，不进入 PICO 包。
4. 在本目录读取两份原始输出。第一条保留文件摘要、版本和逐摩擦系数的差异。第二条可选，会另跑一遍 MuJoCo，再在多模态演练的 `index.html` 中显示对照表。不要修改原文件或把旧版几何重叠日志当成物理接触导出。

```sh
python -B lab.py --out pair-01 compare run-mj/simulation.json /path/to/pinch-unity.json
python -B study.py --physics --unity /path/to/pinch-unity.json --out study-pair-01
```

5. 核对三档 0.1、0.4、0.8 的 `pair-01/results.json`。两条命令遇到排除项均返回非零，保留排除原因。几何、重复或缺少的摩擦档、引擎字段、驱动摘要或接触来源不符会排除整组。单档时刻、指令、接触点和计数异常会单列该档。每一帧都与标准驱动核对，不插值，不把缺测置零。旧版导出可保留用于追溯，新版严格对照需重录两端。摘要只能发现字节变化，不能证明执行来源，仍需保管编辑器版本、设置和日志。

## 接触坐标和判据

- 物体初始半径 30 mm、高 100 mm、质量 35 g。两指垫中心位于中线两侧各 40 mm、高 50 mm，单垫质量 40 g。负的外侧轴命令表示夹紧，两指共用竖直命令。位置增益 950 N/m，阻尼 10 N·s/m，附加滑动阻尼 1 N·s/m，指垫自重补偿。Unity 为 48 边凸网格，MuJoCo 采用解析圆柱，求解器及摩擦模型存在差异。
- 每步 1 ms，步号 0 至 1199。物体位置与指垫高度为积分前采样。接触按该次求解步记录。Unity 通过 [Physics.ContactEvent](https://docs.unity3d.com/2022.3/Documentation/ScriptReference/Physics.ContactEvent.html) 的碰撞对统计有接触点的不同指垫，MuJoCo 按接触列表统计。任一求解器都可能保留尚有微小间隙的接触点，计数不等同于有效受力或力闭合。Unity 另存几何重叠数 `overlap_pad_count`，不再用它决定失握。
- 两端每 20 步记录指垫与圆柱的接触点、指向物体的法线和带符号间距。统一位置向量按右、纵深、上排列，Unity 的 (x, y, z) 变换为 (x, z, y)，长度单位米。1 号指垫在负 X 侧，2 号在正 X 侧。采样点用于复核，首次接触以每步计数为准。
- 先分看单垫或双垫首次接触与双垫首次同时接触。0.30 s 启动抬升，0.85 s 开始释放。出现过双侧接触后，抬升阶段首次不足两垫记为失去双侧接触。同时保留首次恢复双侧接触的时间，并统计抬升至释放前不足双垫的步数。释放后失去接触单列。抬高至少 25 mm 后又在释放前降至 5 mm 以下才算提前掉落，从未抬高不能判为成功持稳。
- 保持窗为 [0.60, 0.85) s。全窗峰差给出两垫平均抬升与圆柱抬升的最大绝对差，可能包含未夹住或已离手的阶段。`peak_dual_hold_slip_m` 只在双垫接触时计算，无对应步则为空。两个值都不是表面微观滑动的直接测量。
- 差值方向为 Unity 减 MuJoCo。检查 `first_pad_count_difference_step`、`pad_count_difference_steps`、`overlap_disagreement_steps` 及 `event_discrepancies`，回看同一时刻的两端轨迹。对照程序不判定哪一端更准确。

## 云端实跑范围

本版 MuJoCo 3.17.0 在 0.1、0.4、0.8 三档均于 162 ms 首次双侧接触。0.1 档在 348 ms 首次失去双侧接触，349 ms 恢复。抬升至释放前共有 41 步不足双垫。保持窗内虽有双侧接触，但指垫与物体抬升峰差约 34.92 mm，圆柱未达到 25 mm。0.4 和 0.8 两档均达到 25 mm，分别于 887、891 ms 失去双侧接触，晚于预定释放。C# 读入器与 Python 的 1,200 个 SI 命令完全一致。执行 `python -B -m unittest -v test_physics test_pinch_drive` 可复跑物理与协议反例。协议测试中的双端样例均为合成夹具，Unity 编译、PhysX 求解和实际跨引擎差异仍需上述 Editor 复验。
