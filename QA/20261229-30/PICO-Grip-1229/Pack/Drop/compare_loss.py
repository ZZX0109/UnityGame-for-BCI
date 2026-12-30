"""Offline audit of ADL5 Pour interruptions. Only reads captured evidence."""
import csv
import hashlib
import json
import math
import re
import xml.etree.ElementTree as ET
from pathlib import Path

OUT = Path(__file__).resolve().parent
ROOT = OUT.parents[1]
RUNS = ("loss1", "loss2")
CASES = {
    "Little": ("LossLittleTip", [25]),
    "Thumb": ("LossThumbTip", [5]),
    "Wrist": ("LossWrist", [0]),
    "Whole": ("LossWholeHand", list(range(26))),
}


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def read(path):
    raw = path.read_bytes()
    return [json.loads(s) for s in raw.decode("utf-8-sig").splitlines()], hashlib.sha256(raw).hexdigest()


def verify_source(src, key, case):
    require(len(src) == 444, f"{key} expected 222 pairs")
    bad = []
    for i, (left, right) in enumerate(zip(src[::2], src[1::2]), 1):
        for s, side in ((left, "Left"), (right, "Right")):
            require(s["side"] == side and s["frame"] == i and len(s["valid"]) == 26
                    and round(s["time"] * 72) == i and s["head"]["position"]["y"] == 0,
                    f"{key} invalid source pair {i}")
        missing = [j for j, valid in enumerate(left["valid"]) if not valid]
        require(all(right["valid"]) and (not missing or missing == CASES[case][1]),
                f"{key} unexpected missing joints at {i}")
        if missing:
            bad.append(i)
    require(bad == [90, 91, 92], f"{key} unexpected interruption {bad}")
    return bad


def peak(rows, start, fn):
    values = [(fn(t), i) for i, t in rows.items() if i >= start]
    require(values and all(math.isfinite(v) for v, _ in values), "missing/nonfinite depth")
    depth, frame = max(values, key=lambda v: v[0])
    return round(depth, 9), frame


def inspect(run, case, attempt, tests):
    key = f"{case}-{attempt}"
    folder = ROOT / run / "daily" / "PicoGrip" / key
    src, sha = read(folder / "synthetic-pair.jsonl")
    trace, trace_sha = read(folder / "trace.ndjson")
    executor, exec_sha = read(folder / "executor.ndjson")
    fields = dict(re.findall(r"(\w+)=(\S+)", (folder / "result.txt").read_text(encoding="utf-8-sig")))
    require(fields["source"] == "SYNTHETIC_REPLAY" and fields["task"] == "Pour"
            and fields["case"] == case and int(fields["run"]) == attempt
            and int(fields["open"]) == 154, f"{folder} wrong replay")
    bad = verify_source(src, key, case)
    loss, recovery, opened = bad[0], bad[-1] + 1, int(fields["open"])
    # Tick.frame is the last usable left timestamp. Do not deduplicate rows by it.
    rows = dict(enumerate(trace, 1))
    require(len(rows) == opened + 65, f"{folder} incomplete trace")
    for i, t in rows.items():
        require(t["frame"] == (loss - 1 if i in bad else i), f"{folder} ambiguous mapping at {i}")
        require(t["protection"] and not t["fault"], f"{folder} mode/fault at {i}")
        require(("bodyPenetrationMm" in t) == ("ccd" in t) == (run == "loss2"), f"{folder} schema")

    def first(fn, start=1):
        return next((i for i, t in rows.items() if i >= start and fn(t)), None)

    def terminal(obj):
        return "/".join(e["terminal"] for e in executor
                        if e["object_id"] == obj and e["terminal"] not in ("", "None"))

    def attaches(obj):
        return sum(e["command_type"] == "Attach" and e["accepted"] and e["object_id"] == obj
                   for e in executor)

    def both(t):
        return t["bound"] and t["owner"] == "Left" and t["other"] and t["secondOwner"] == "Right"

    acquire = first(both)
    require(acquire is not None and acquire < loss, f"{folder} no bilateral baseline")
    base = rows[acquire]
    drop = first(lambda t: not t["bound"], acquire + 1)
    right_end = first(lambda t: not t["other"], acquire + 1)
    rebound = first(lambda t: t["bound"], drop + 1) if drop else None
    after = first(lambda t: t["bound"], max(recovery, drop + 1)) if drop else None
    right_ok = all(t["other"] and t["secondOwner"] == "Right"
                   and t["secondGeneration"] == base["secondGeneration"]
                   for i, t in rows.items() if acquire <= i <= opened)
    pair_ok = all(both(rows[i]) and rows[i]["generation"] == base["generation"]
                  for i in range(acquire, loss))
    mistaken = any(t["released"] for t in trace) or "Released" in terminal(1)
    result = {
        "run": run, "case": case, "attempt": attempt, "source_sha256": sha,
        "trace_sha256": trace_sha, "executor_sha256": exec_sha,
        "test": tests[CASES[case][0]], "source_pairs": len(src) // 2, "ticks": len(rows),
        "first_invalid": loss, "last_invalid": bad[-1], "valid_again": recovery,
        "loss_tick_k": rows[loss]["frame"], "open_input": opened,
        "both_first": acquire, "both_through_pre_loss": pair_ok,
        "both_at_loss": both(rows[loss]), "left_generation": base["generation"],
        "right_generation": base["secondGeneration"], "left_unbound": drop,
        "left_unbound_k": rows[drop]["frame"] if drop else None,
        "left_pre_open_abort": bool(drop and drop < opened and not mistaken),
        "left_terminal": terminal(1), "left_attaches": attaches(1), "first_rebind": rebound,
        "rebind_after_recovery": after is not None, "first_rebind_after_recovery": after,
        "false_normal_release": mistaken, "right_continuous": right_ok, "right_unbound": right_end,
        "right_terminal": terminal(2), "right_attaches": attaches(2),
        "false_task_success": any(t["success"] for t in trace),
        "ccd_logged": "/".join(sorted({t["ccd"] for t in trace})) if run == "loss2" else None,
    }
    metrics = {
        "render": lambda t: t["tablePenetrationMm"],
        "center": lambda t: max(0.0, (-0.355 - t["position"]["y"]) * 1000.0),
    }
    if run == "loss2":
        metrics["body"] = lambda t: t["bodyPenetrationMm"]
    for scope, start in (("full", 1), ("after_unbind", drop)):
        for metric in ("render", "center", "body"):
            depth, index = peak(rows, start, metrics[metric]) if start and metric in metrics else (None, None)
            result[f"{scope}_{metric}_mm"] = depth
            result[f"{scope}_{metric}_input"] = index
    result["event_check"] = (
        result["test"] == "Passed" and pair_ok and not result["both_at_loss"]
        and drop == loss and result["left_pre_open_abort"] and terminal(1) == "Cancelled"
        and rebound is None and not mistaken and right_ok and right_end is not None and right_end > opened
        and terminal(2) == "Released" and attaches(1) == attaches(2) == 1
        and not result["false_task_success"]
    )
    return result


def report(pairs, xml):
    def window(row, scope, metric):
        field = f"{scope}_{metric}"
        n = row[field + "_input"]
        return f"{row[field + '_mm']:.6f} @ {n}" if n is not None else "未采集"

    def worst(index, scope, metric):
        row = max((pair[index] for pair in pairs), key=lambda r: r[f"{scope}_{metric}_mm"])
        return f"{row['case']}-{row['attempt']} {window(row, scope, metric)}"

    def arrow(a, b, fn):
        return f"{fn(a)} → {fn(b)}"

    def display(value):
        return ("是" if value else "否") if isinstance(value, bool) else str(value)

    lines = [
        "# ADL5 倒奶场景失追回放对照", "",
        "证据来自 Unity 合成双手回放。每项 3 次，左手失追，右手持续有效。没有头显或真人数据。",
        f"按原始字节核对 synthetic-pair.jsonl，{sum(a['same_source'] for a, b in pairs)}/12 对 SHA-256 相同。"
        "完整哈希、命令终态及峰值索引见 [loss.csv](loss.csv)。", "",
    ]
    for run in RUNS:
        tests = xml[run]
        bad = [k for k, v in tests.items() if v != "Passed"]
        lines.append(f"- {run} 的原始 XML 通过 {len(tests)-len(bad)}/{len(tests)} 项。"
                     + ("未通过 " + "、".join(bad) + "。" if bad else "")
                     + "以下只列两轮均执行的四项失追用例。")
    lines += [
        "", "## 中断与物权", "",
        "所有箭头按 loss1 → loss2 排列。输入编号从 1 开始，每一对左右手为一个输入。"
        "左手 90–92 无效，93 恢复，154 开始张手。"
        "输入 89–92 的左手时间戳 k 均为 89，故用经过帧数和有效性校验的行号，保留重复行。"
        "提前中止表示在主动张手前撤销绑定，与正常松手分开统计。"
        "任务误报读取 success，scoredSteps 属于运行步数。",
        "", "|用例|双持首帧|失追首帧|左手解绑|提前中止|恢复后重吸|误判正常放开|任务误报|右手连续|右手解绑|",
        "|---|---|---|---|---|---|---|---|---|---|",
    ]
    for a, b in pairs:
        cells = [f"{a['case']}-{a['attempt']}"]
        for k in ("both_first", "first_invalid", "left_unbound", "left_pre_open_abort",
                  "rebind_after_recovery", "false_normal_release", "false_task_success",
                  "right_continuous", "right_unbound"):
            cells.append(arrow(a, b, lambda r: display(r[k])))
        lines.append("|" + "|".join(cells) + "|")
    ccd = ", ".join(sorted({b["ccd_logged"] for a, b in pairs}))
    lines += [
        "", "## 杯与桌面", "",
        "每格为毫米 @ 首次取得峰值的输入序号。插值列来自原 tablePenetrationMm。"
        "中心列取 max(0, −355 − 1000 × position.y)，代表杯底中心低于桌面的距离。"
        "position 是刚体原点，杯底下表面中心位于该原点。倾斜时中心值不能代替杯缘深度。"
        "刚体列来自按刚体位姿还原各子碰撞体的 bodyPenetrationMm，只有 loss2 采集。"
        f"loss2 记录的 CCD 为 {ccd}，loss1 未记录。"
        "这些是回放采样峰值，不能推断两个采样点之间的峰值。", "",
    ]
    for scope, title in (("full", "全程"), ("after_unbind", "从左手解绑当帧至结束")):
        lines += [f"### {title}", "",
                  "|用例|插值 loss1 → loss2|中心 loss1 → loss2|刚体 loss2|", "|---|---|---|---|"]
        for a, b in pairs:
            cells = [f"{a['case']}-{a['attempt']}"]
            for m in ("render", "center"):
                cells.append(arrow(a, b, lambda r: window(r, scope, m)))
            cells.append(window(b, scope, "body"))
            lines.append("|" + "|".join(cells) + "|")
        lines += ["", f"- 插值最大值为 {worst(0,scope,'render')} → {worst(1,scope,'render')}。",
                  f"- 中心最大值为 {worst(0,scope,'center')} → {worst(1,scope,'center')}。",
                  f"- loss2 刚体最大值为 {worst(1,scope,'body')}。", ""]
    lines += ["输入相同也可能遇到不同的固定物理步相位。峰值对照只适用于这些合成轨迹，"
              "不能证明短时失追能够继续持杯。可在本目录执行 python -B compare_loss.py 重算。"]
    return "\n".join(lines) + "\n"


def main():
    tests = {run: {t.get("name"): t.get("result")
                   for t in ET.parse(ROOT / run / "tests.xml").iter("test-case")} for run in RUNS}
    pairs = []
    for case in CASES:
        for attempt in (1, 2, 3):
            a, b = [inspect(run, case, attempt, tests[run]) for run in RUNS]
            a["same_source"] = b["same_source"] = a["source_sha256"] == b["source_sha256"]
            pairs.append((a, b))
    rows = [r for pair in pairs for r in pair]
    md = report(pairs, tests)
    with (OUT / "loss.csv").open("w", newline="", encoding="utf-8-sig") as stream:
        writer = csv.DictWriter(stream, fieldnames=list(rows[0]))
        writer.writeheader()
        writer.writerows(rows)
    (OUT / "README.md").write_text(md, encoding="utf-8-sig")
    print(f"{sum(a['same_source'] for a,b in pairs)}/12 matching inputs, "
          f"{sum(r['event_check'] for r in rows)}/24 expected event sequences")
    for line in md.splitlines():
        if line.startswith("- ") and "最大值" in line:
            print(line)
    return int(any(not r["event_check"] or not r["same_source"] for r in rows))


if __name__ == "__main__":
    raise SystemExit(main())
