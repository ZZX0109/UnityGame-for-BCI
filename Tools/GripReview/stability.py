"""W02 倒奶场景的独立标注复验。只输出分手汇总，不推断主观意图或实际落地。"""
import argparse
from collections import defaultdict
import hashlib
import json
import math
from pathlib import Path
import sys
from tempfile import TemporaryDirectory

from grip_review import parse, holders

LATE_MS = 120
POLICIES = ("baseline", "pour_guard_1")


def evaluate(log, manifest):
    if not isinstance(manifest, dict) or manifest.get("schema") != "grip-windows/1":
        raise ValueError("需要 grip-windows/1 标注")
    digest = hashlib.sha256(log.read_bytes()).hexdigest()
    if manifest.get("sha256") != digest:
        raise ValueError("日志与标注的 SHA-256 不符")
    groups, _ = parse(log)
    rows = {}
    sources, policies = set(), set()
    for (source, attempt, mode, obj), series in groups.items():
        if mode != 0:
            continue
        sources.add(source)
        rows[attempt, obj] = {r["step"]: r for _, r in series}
        for _, r in series:
            policies.add(r.get("gripPolicy"))
    if len(sources) != 1 or len(policies) != 1 or not policies.issubset(POLICIES):
        raise ValueError("需同一来源、明确记录同一抓取策略的倒奶场次")
    source, policy = sources.pop(), policies.pop()
    labels = manifest.get("labels")
    if labels not in ("synthetic", "observer") or (source == "synthetic/test" and labels != "synthetic"):
        raise ValueError("标注来源无效")
    if source == "XRHands/inferred" and labels != "observer":
        raise ValueError("实际 XR 记录需要独立观察标注")
    windows = manifest.get("windows")
    if not isinstance(windows, list) or not windows:
        raise ValueError("至少需要一个外部标注窗口")
    results = [dict(hand=h, windows=0, unknown=0, unscorable=0, carry=0, missedAcquire=0, broken=0,
                    avoid=0, falseGrab=0, open=0, late=0, neverReleased=0, openP95Ms=None)
               for h in (0, 1)]
    intervals = defaultdict(list)
    delays = [[], []]
    for w in windows:
        keys = ("attempt", "id", "epoch", "hand", "start", "end")
        if not isinstance(w, dict) or any(type(w.get(k)) is not int for k in keys):
            raise ValueError("标注编号及步数必须是整数")
        attempt, obj, epoch, h, start, end = (w[k] for k in keys)
        task = w.get("task")
        if (h not in (0, 1) or not 0 <= start <= end or epoch < 0 or
                task not in ("carry", "avoid", "open", "unknown")):
            raise ValueError("标注类型、手侧、代次或区间无效")
        series = rows.get((attempt, obj))
        if not series:
            raise ValueError("倒奶记录中无此试次或物体")
        intervals[attempt, h].append((start, end))
        report = results[h]
        report["windows"] += 1
        if task == "unknown":
            report["unknown"] += 1
            continue
        # An opening is timed from the first annotated opening step. Verify
        # the preceding owner as well, otherwise there is no release to time.
        first = start - int(task == "open")
        if end-first+1 > len(series):
            report["unscorable"] += 1
            continue
        segment = [series.get(i) for i in range(first, end+1)]
        tracked = ("trackedLeft", "trackedRight")[h]
        if any(not r or r["epoch"] != epoch or not r[tracked] or r["stale"] for r in segment):
            report["unscorable"] += 1
            continue
        times = [r.get("observedAt") for r in segment]
        if any(t is None or t < 0 for t in times) or any(b < a for a, b in zip(times, times[1:])):
            report["unscorable"] += 1
            continue
        held = [h in holders(r) for r in segment]
        if task == "open":
            if not held[0] or times[-1] + 1e-9 < times[1] + LATE_MS / 1000:
                report["unscorable"] += 1
                continue
            if all(held):
                report["late"] += 1
                report["neverReleased"] += 1
            else:
                ms = round((times[held.index(False)]-times[1])*1000, 6)
                delays[h].append(ms)
                report["late"] += int(ms > LATE_MS)
        elif task == "carry":
            report["missedAcquire"] += int(not held[0])
            report["broken"] += int(held[0] and not all(held))
        else:
            report["falseGrab"] += int(any(held))
        report[task] += 1
    for segments in intervals.values():
        ordered = sorted(segments)
        if any(start <= prev for (_, prev), (start, _) in zip(ordered, ordered[1:])):
            raise ValueError("同试次同手的窗口不能重复或重叠")
    for h, samples in enumerate(delays):
        if samples:
            results[h]["openP95Ms"] = sorted(samples)[math.ceil(.95*len(samples))-1]
    return dict(schema="grip-stability/1", source=source, policy=policy, labels=labels,
                lateThresholdMs=LATE_MS, hands=results)


def fixture(log):
    # Anonymous engineering fixture. Do not optimize the algorithm against these labels.
    with log.open("x", encoding="utf-8") as out:
        for step in range(31):
            held = 2 <= step <= 10 or 15 <= step <= 17
            row = dict(schema="tracked-training/1", source="synthetic/test", mode=0, attempt=1, id=4,
                       gripPolicy="pour_guard_1", step=step, epoch=1, observedAt=step*.02,
                       trackedLeft=True, trackedRight=True, owner=0 if held else -1, secondHolder=-1,
                       stale=False, scorePaused=False)
            print(json.dumps(row), file=out)
    return dict(schema="grip-windows/1", sha256=hashlib.sha256(log.read_bytes()).hexdigest(),
                labels="synthetic", windows=[
                    dict(attempt=1, id=4, epoch=1, hand=h, task=task, start=a, end=b)
                    for h, task, a, b in ((0, "carry", 2, 7), (0, "open", 8, 14),
                                          (0, "carry", 15, 21), (0, "unknown", 22, 30),
                                          (1, "avoid", 0, 30))])


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--demo", action="store_true")
    parser.add_argument("log", type=Path, nargs="?")
    parser.add_argument("labels", type=Path, nargs="?")
    args = parser.parse_args()
    if args.demo and (args.log or args.labels) or not args.demo and (not args.log or not args.labels):
        parser.error("使用 --demo 或同时指定日志及标注")
    try:
        if args.demo:
            with TemporaryDirectory() as work:
                log = Path(work) / "synthetic.ndjson"
                result = evaluate(log, fixture(log))
        else:
            result = evaluate(args.log, json.loads(args.labels.read_text(encoding="utf-8-sig")))
        print(json.dumps(result, indent=2, allow_nan=False))
    except (OSError, ValueError) as exc:
        sys.exit(str(exc))


if __name__ == "__main__":
    main()
