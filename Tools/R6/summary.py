"""Reconcile trial denominators, rescue / regression counts and failure locations."""

import json
import sys
from collections import Counter
from pathlib import Path
from statistics import mean
from trial import DOC


def get(p):
    return json.loads((DOC / p).read_text())


def summary():
    lines = [
        "# 固定对照与联动复核",
        "",
        "每行是 100 个相同输入配对。以启动为分母，故障中止、无输出、不满足顺序均留在分母。有效输入指完整、有限且未缺失的输入轨迹。策略引发的中止仍是有效失败。这里无丢包注入、无人工接管，故本表有效输入分母等于启动数。故障样例另测。耗时为末次采样相对仿真起点的平均毫秒，非 CPU 或端到端时延。",
        "",
        "| 任务 | 对照成功 | 实验成功 | 成→败 | 败→成 | 未变 | 实验中止 | 实验耗时 ms | 首个失败种子 |",
        "|---|---:|---:|---:|---:|---:|---:|---:|---|",
    ]

    def row(name, rows, start):
        counts = Counter((bool(a["ok"]), bool(b["ok"])) for a, b in rows)
        failures = [start + i for i, (_, b) in enumerate(rows) if not b["ok"]]
        stops = sum(bool(b.get("stop")) for a, b in rows)
        ms = [b.get("ms", b.get("duration_ms")) for a, b in rows]
        duration = round(mean(ms), 2) if all(v is not None for v in ms) else "NA"
        lines.append(
            f"| {name} | {sum(a['ok'] for a, b in rows)} | {sum(b['ok'] for a, b in rows)} | {counts[True, False]} | {counts[False, True]} | {counts[True, True] + counts[False, False]} | {stops} | {duration} | {failures[0] if failures else '—'} |"
        )

    for path in sorted((DOC / "confirm").glob("test-*.json")):
        data = json.loads(path.read_text())
        name = path.stem[5:]
        row(name, [r[:2] for r in data["rows"]], data["first_seed"])
        if name == "F":
            row("F 固定", [[a, c] for a, b, c in data["rows"]], data["first_seed"])
    row("C 海绵", [r["model"] for r in get("C/test.json")["pairs"]], 62000)
    row("C 对折", [r["pair"] for r in get("C/fold.json")["test"]], 64000)
    chains = [
        r
        for f in sorted((DOC / "X").glob("test-*.json"))
        for r in json.loads(f.read_text())["rows"]
    ]
    for i in range(1, 6):
        name = f"x0{i}"
        row(name.upper(), [v[name] for v in chains], 65000)
    lines += [
        "",
        "B 的自由刚体没有锁、刃或螺纹，严格机构完成没有物理定义，表内 0 仅表示没有该事件，不能当作抓握改善。双方均成功持有 100 次。B 的碰撞穿透未独立测量，按 NA 解释。D 的对照为手动速度脚本，提示组无操作员响应，与脚本完全相同。C 对照为较少子步。E 是同源合成数据；公开记录见 E/motion.json。F 默认行比较无辅助与按需。X 的比较定义见 PROTOCOL.md。",
        "",
        "## 中止及分段位置",
        "",
    ]
    for name in ["x02", "x03", "x05"]:
        for i, model in enumerate(["对照", "实验"]):
            vals = [r[name][i] for r in chains]
            stages = {
                k: sum(bool(v.get(k)) for v in vals)
                for k in ["regrasp", "insert", "cut"]
                if k in vals[0]
            }
            reasons = Counter(v["reason"] for v in vals if v["stop"])
            lines.append(
                f"* {name.upper()} {model}，分段计数 {stages or '见 phases'}，中止原因 {dict(reasons) or '无'}。"
            )
    return "\n".join(lines) + "\n"


if __name__ == "__main__":
    Path(sys.argv[1]).write_text(summary(), encoding="utf8")
