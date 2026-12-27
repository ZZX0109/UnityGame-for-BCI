# 七入口离线核对

Python 3.10+，标准库。外部验收表和日志放在仓库外。不会写回宿主、更新验收状态或重新打包。

```sh
python -B -m unittest -v
python -B entry.py --matrix /path/V5_ACCEPTANCE.csv --revision <40位提交号> --out review.json
python -B entry.py --trace /path/one-round.json --out round.json
```

入口表校验 61 个唯一编号、模块和既有通过凭证引用。revision 是调用人核实的外部文件版本，sha256 针对实际输入字节。历史状态、待测 P0 与本轮证据分开。不能靠旧路径给当前构建签字。

每个 host-trace/1 文件只放一个回合。输入范例见 test_entry.py 的 trace 和 event 函数。source 用 fixture（合成）或 export（已核实来源的导出），seed 为原种子。ms 是同一单调时钟，input 是 mouse、keyboard、host、bci 或 system。host 不默认为脑控。菜单选择不计入操作渠道，游戏中的接管归 mixed。只有正常结束、无异常、仅脑控操作的导出才标记 eligible_bci，仍需复核原日志。暂停冻结有效时间，失焦清除方向。

- pointer 只允许鼠标选模式，分别检查 aim 的 shot 和 pursuit 的 sample。按屏幕物理像素减窗口原点后除以缩放，核对同帧逻辑坐标。坐标对齐不代表击中靶心。
- rhythm 计算去掉暂停的按住时长。traffic 依据已记录的同车道投影区间重算碰撞采样数、停止延迟和终点采样数。不是重建交通引擎。头向不补眼动，末尾未停的危险保留 open_hazard。
- claw 检查提前泄露、确认与取消。其余三类按前后状态摘要检查非法推进、撤销及重装。legal 由独立规则或人工复核提供，此工具不证明关卡几何可行。

尚需真实宿主日志映射、每关回归、DPI/输入链和发布回退实测。任一 issues、未结束、未解决危险均须回查该行，不能作为宿主通过证据。
