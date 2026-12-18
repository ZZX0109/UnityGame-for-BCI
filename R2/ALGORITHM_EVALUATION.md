# R2 物理与评估
保持接触 FSM 授权。逐帧枚举法线相向的有效指对，用已确认指对建立支撑。跨壁检测在物体局部坐标运行，不能代替连续网格碰撞检测。弱支撑恢复最长 65 ms，停更 45 ms 暂停计分。倾倒时达到目标量仍需回正。拧盖按俯视逆时针累计，松手换握期间不补角。

simH.json 中倒奶流动 1.10 s，入杯 242 mL，洒出 0 mL，偏移反例洒出 242 mL。切片在第 185、279、373 步。拧盖净 3.00055 圈，最大上提 53.87 mm。插入 34.62 mm，末轴偏 0.42 mm。挡笔样本原始代理重叠可达 8 mm 且无得分。托盘第 402 步达到目标，贴桌拖行未得分。

每个 tracked-training/1 对象行用 attempt、mode、step、id 联合标识。owner 与 secondHolder 为 -1、0、1，分别表示无人、左、右。leftPairs 和 rightPairs 位从低到高依次为 01、02、03、04、12、13、14、23、24、34，0 为拇指。逐指距离单位毫米，9999 表示无有效采样。deviceSequence=-1 表示没有相机帧号。

Tools/R2/validate_labels.py 读取独立标注与完整日志。可选 visible_release_step 需紧接先前持有。延迟是 Unity 观察时钟差。缺人标时不报准确率、脱手率、延迟；缺设备时不报 CPU/GPU、GC 和刷新率达标。

training-perf/1 按渲染帧记录 LateUpdate 间隔、Gen0 回收次数变化、接触脚本各 FixedUpdate 累积时间及次数。后者含日志写入，不含 PhysX 求解。FrameTimingManager 的 CPU 与 GPU 帧耗时有延迟，仅作全会话摘要。时间戳不变、无数据或非正的耗时不计，摘要给出有效帧数和 P95。observed_fps 不等于显示面板刷新率。主动松开只考虑第一次失去物权的边沿，失追后恢复不能追认主动释放。
