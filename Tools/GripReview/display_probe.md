# V10 与 V11 离线显示几何对照

在 Tools/GripReview 用 Python 3.9+ 运行。默认只读记录及标准输出，`--probes` 可另存尚不存在的测量文件。无需联网。只用合成或已批准的本地工程输入。

```sh
python3 -B display_probe.py --demo
python3 -B display_probe.py --input replay.ndjson --probes regions.ndjson
python3 -B -m unittest test_display_probe -v
```

## V10 双手显示副本

每行表示一根手指，手别 0 左、1 右，指序 0 拇至 4 小。时间单位秒，位置单位毫米，指根到指尖与对侧掌心在同一刚性坐标系。chainMm 依次为同一根指的四个关节。owner 取日志的当前主持有手，−1 表示无持有。合成示例格式如下。

```json
{"schema":"display-probe/1","source":"synthetic/test","step":0,"attempt":1,"id":601,"epoch":1,"hand":0,"finger":1,"timeS":0,"valid":true,"owner":0,"chainMm":[[0,0,0],[25,0,0],[45,0,0],[66,0,0]],"oppositePalmMm":[55,16,0],"fingerRadiusMm":7,"palmRadiusMm":20}
```

用三段带半径的指节与球形掌心代理，求最近点。以指根为轴心，最近点杠杆和分离方向的叉积确定旋转轴。共线时选垂直备用轴。双向逐度搜索，限制在 35° 内。无解时保留最小剩余穿入。分开后按 60 ms 时间常数衰减旧纠正再重新检查碰撞。无效、缺步、代次更换或间隔达到 75 ms 时清空历史。

输出逐步原始与显示关节、轴向、修正角度、前后深度、最大骨段长度误差和超过 20 mm 的跳变步数。验证原始输入摘要及主持有手事件序列在投影前后一致。合成样例的初始代理穿入从 11 mm 降到 0，解除接触后修正从 12° 渐减。该检查只验证显示副本没有写回输入和主手序列。Unity 的实际左／右手轴向、全手网格和持有状态机仍需同轨迹复验。

## V11 薄壁表面独立抽查

选取物理解算前、后对应的相同局部点，保留点序与坐标代次。在该物理步的一行增加 radiusMm、halfHeightMm、wallMm 和 samples。杯轴为局部 Y，原点在杯体中心。下例为 samples 列表中的一项。

```json
{"area":"lip","surface":"mesh","phase":"before","padMm":0,"cupLocalMm":[[36,49,0],[38,50,0]]}
```

- area 可取 lip、palm 或 digits，分别表示杯沿、掌面和指节。surface 区分实际采样顶点 mesh 与带半径代理 proxy。顶点 padMm 必须为零。phase 为 before 或 after。
- 使用有限高圆环侧壁的有符号距离，正值为分离，负值为压入，另减代理半径。相同点在解算前后从外径外侧移至内径内侧或反向，且都在杯高内，计一次跨壁。两帧都可能没有压入，故跨壁另计。演示中 3 个区域、2 类表面和 2 个阶段共 12 组独立记录。
- `--probes` 输出与 [取放复盘](transfer.md) 兼容的 grip-surface/1。请在本地用新文件拼接同试次原日志及测量记录，再更新试验单与标注摘要。每个区域、手和物理步只能有一条同类型同阶段记录。缺测不补零。杯底、未采样网格、掌部真实曲面和两帧间的轨迹未验证。实际解算前后顶点需要本地另行采集。
