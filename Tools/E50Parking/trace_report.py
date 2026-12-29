"""Offline analysis of C's synthetic PlayMode steps. Never score pose injection."""
from __future__ import annotations

import argparse
import csv
import html
import json
import math
from pathlib import Path


STAGES = {"grasp": "抓取", "lift": "抬起", "transport": "搬运", "lower": "放低"}
LIMITS = ("cup_margin_m", "grip_margin_m", "request_margin_m", "request_grip_margin_m")
LABELS = dict(zip(LIMITS, ("杯体实位", "握点实位", "杯体请求", "握点请求")))


def read(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        for row in csv.DictReader(stream):
            if None in row or None in row.values():
                raise ValueError(f"Wrong column count in {path}")
            yield row


def write(path, rows):
    if not rows:
        return
    with path.open("w", encoding="utf-8-sig", newline="") as stream:
        writer = csv.DictWriter(stream, fieldnames=rows[0])
        writer.writeheader()
        writer.writerows(rows)


def minimum(rows):
    # Blank samples indicate that the request was not made or the phase never ran.
    vals = ((float(r[key]), key, r) for r in rows for key in LIMITS if r[key])
    return min(vals, key=lambda v: v[0], default=(None, "", {}))


def mm(value):
    if value is None:
        return ""
    return round(value * 1000, 4) or 0.0


def at(row):
    return int(row["t_us"])


def verified_placements(log, required):
    # Recycling a cup, using the wrong pad, or counting the same placement twice
    # must not turn a failed batch into a completed one.
    confirmed = set()
    for event in log:
        if event["event_type"] == "cup_placed":
            fields = dict(x.split("=", 1) for x in event["reason"].split(";") if "=" in x)
            if required == 1 or fields.get("actual_pad") == fields.get("pad"):
                confirmed.add((fields.get("id"), fields.get("actual_pad")))
    expected = {("403","A"), ("404","B"), ("405","C")} if required == 3 else {("404",None)}
    return len(confirmed & expected)


def measure(folder):
    group, steps = folder.name.rsplit("-", 1)
    session = json.loads((folder / "session.json").read_text(encoding="utf-8-sig"))
    trial = session["trial_id"]
    samples = list(read(folder / "steps.csv"))
    events = list(read(folder / "events.csv"))
    drive = list(read(folder / "drive.csv"))
    if not samples or not events or not drive:
        raise ValueError(f"{folder}: missing records")
    if any(r["trial_id"] != trial for part in (samples, events, drive) for r in part):
        raise ValueError(f"{folder}: mixed trial ids")
    if session["provenance"] != "Synthetic" or session["chair_profile"]["modelId"] != "E50":
        raise ValueError(f"{folder}: expected synthetic E50 recording")
    if any(int(a["event_id"]) >= int(b["event_id"]) or at(a) > at(b) for a,b in zip(events, events[1:])):
        raise ValueError(f"{folder}: event order mismatch")
    # Physical steps use the trial clock, not wall time or frame count.
    if len(samples) != len(drive):
        raise ValueError(f"{folder}: {len(samples)} observations versus {len(drive)} drive rows")
    for tick, (row, original) in enumerate(zip(samples, drive)):
        if tick != int(row["tick"]) or at(row) != at(original) or (tick and at(samples[tick-1]) >= at(row)):
            raise ValueError(f"{folder}: step/time mismatch at {tick}")
        if any(not abs(float(row[k])-float(original[k])) <= 1e-5 for k in ("x_m", "z_m", "yaw_deg")):
            raise ValueError(f"{folder}: pose mismatch at {tick}")
        if any(not math.isfinite(float(row[k])) for k in LIMITS if row[k]):
            raise ValueError(f"{folder}: non-finite margin")
    visits = [at(e) for e in events if e["event_type"] == "table_enter"]
    if not visits:
        raise ValueError(f"{folder}: no table entry")
    phases, trials = [], []
    for idx, t0 in enumerate(visits, 1):
        t1 = visits[idx] if idx < len(visits) else at(samples[-1])+1
        log = [e for e in events if t0 <= at(e) < t1]
        rows = [r for r in samples if t0 <= at(r) < t1 and r["locked"] == "True"]
        if not rows or any(r["authorized"] == "True" or r["docked"] != "True" for r in rows):
            raise ValueError(f"{folder}: invalid table lock {idx}")
        first = rows[0]
        if any(abs(float(row[k])-float(first[k])) > 1e-5 for row in rows for k in ("x_m", "z_m", "yaw_deg")):
            raise ValueError(f"{folder}: chair moved while locked")
        names = [e["event_type"] for e in log]
        if "cup_attempt" not in names:
            raise ValueError(f"{folder}: no attempt in visit {idx}")
        failed = [e for e in log if e["event_type"] == "cup_failed"]
        error = next((e for e in failed if not e["reason"].startswith("wrong_pad;")), None)
        bad = next((r for r in rows if error and at(r) == at(error)), {})
        req = 3 if group in {"batch", "retry", "visible"} or "pad_start" in names else 1
        depart = next((at(e) for e in log if e["event_type"] == "post_table_motion"), None)
        exit_at = next((at(e) for e in log if e["event_type"] == "table_exit"), None)
        enabled = next((at(e) for e in log if e["event_type"] == "drive_enabled" and exit_at is not None and at(e) >= exit_at), None)
        angle = math.radians(float(first["yaw_deg"]))
        reverse = any(depart is not None and depart <= at(x) < t1 and x["authorized"] == "True" and float(x["actual_v"]) < -1e-5
                      and (float(x["x_m"])-float(first["x_m"])) * math.sin(angle)
                      + (float(x["z_m"])-float(first["z_m"])) * math.cos(angle) < -.0001
                      for x in drive)
        placed = verified_placements(log, req)
        clean_exit = any(e["event_type"] == "table_exit" and not e["reason"] for e in log)
        ok = (placed == req and clean_exit and enabled is not None and depart is not None and depart >= enabled and reverse)
        tag = dict(group=group, steps=int(steps), visit=idx, trial_id=trial)
        result = dict(tag, source_sha=session["build_sha"], table_enter_us=t0,
                      **{k:first[k] for k in ("seat_m","table_m","reach_m","x_m","z_m","yaw_deg","parked","docked",
                                              "dock_error_m","heading_error_deg")},
                      requested=req, placed=placed, held=names.count("cup_held"), lifted=names.count("cup_lifted"),
                      wrong_pad=sum(e["reason"].startswith("wrong_pad;") for e in failed),
                      exit_us=exit_at, departure_us=depart, reversed=reverse, completed=ok,
                      first_error_us=at(error) if error else "", failure=error["reason"].split(";")[0] if error else "",
                      failure_stage=bad.get("stage",""), failure_id=bad.get("id",""),
                      failure_request_mm=mm(minimum_request(bad)), failure_body_mm=mm(minimum_body(bad)))
        gates = [at(e) for e in log if e["event_type"]=="cup_attempt"]
        for i, time in enumerate(gates):
            end = gates[i+1] if i+1 < len(gates) else t1
            cycle = [r for r in rows if time <= at(r) < end]
            if not cycle:
                raise ValueError(f"{folder}: missing press at {time}")
            for stage in STAGES:
                block = [r for r in cycle if r["stage"] == stage]
                if not block:
                    continue
                value, limiting, worst = minimum(block)
                phases.append(dict(tag, grip=i+1, object_id=block[0]["id"], assigned_pad=block[0]["assigned_pad"],
                                   stage=stage, phase_start_us=at(block[0]), phase_end_us=at(block[-1]),
                                   frames=len(block), min_mm=mm(value), limiting=limiting,
                                   min_at_us=worst.get("t_us",""), over_pad=worst.get("over_pad",""),
                                   cup_sight_on_press=cycle[0]["cup_sight"], pad_sight_on_press=cycle[0]["pad_sight"],
                                   cup_blocked_frames=sum(r["cup_sight"].startswith("blocked_by_") for r in block),
                                   pad_blocked_frames=sum(r["pad_sight"].startswith("blocked_by_") for r in block),
                                   **{k[:-2]+"_mm":mm(min((float(r[k]) for r in block if r[k]),default=None)) for k in LIMITS}))
        pressed = [r for r in rows if at(r) in gates]
        result["cup_rays"] = "|".join(r["cup_sight"] for r in pressed)
        result["pad_rays"] = "|".join(r["pad_sight"] for r in pressed)
        for stage in STAGES:
            value, _, _ = minimum([r for r in rows if r["stage"]==stage])
            result[stage+"_mm"] = mm(value)
        worst, key, _ = minimum([r for r in rows if r["stage"] in STAGES])
        result["min_mm"] = mm(worst)
        result["limiting"] = key
        trials.append(result)
    return trials, phases


def minimum_request(row):
    return min((float(row[k]) for k in LIMITS[2:] if row.get(k)), default=None)


def minimum_body(row):
    return min((float(row[k]) for k in LIMITS[:2] if row.get(k)), default=None)


def paired(rows):
    for before in rows:
        if before["group"] != "retry" or before["visit"] != 1:
            continue
        after = next((r for r in rows if r["trial_id"] == before["trial_id"] and r["visit"] == 2), None)
        if not after:
            continue
        yaw = math.radians(float(before["yaw_deg"]))
        dx, dz = (float(after[k])-float(before[k]) for k in ("x_m","z_m"))
        yield dict(steps=before["steps"], trial_id=before["trial_id"],
                   forward_mm=mm(dx*math.sin(yaw)+dz*math.cos(yaw)), right_mm=mm(dx*math.cos(yaw)-dz*math.sin(yaw)),
                   yaw_delta_deg=round((float(after["yaw_deg"])-float(before["yaw_deg"])+180)%360-180, 4),
                   before_mm=before["min_mm"],after_mm=after["min_mm"],
                   before_placed=before["placed"],after_placed=after["placed"],
                   before_completed=before["completed"],after_completed=after["completed"])

def report(rows, changes):
    def number(mm_value):
        if mm_value == "":
            return "<td>—</td>"
        style = ' class="refused"' if mm_value < 0 else ""
        return f"<td{style}>{mm_value:+.2f}</td>"

    def table(items):
        parts = ["<div><table><thead><tr><th>直行步数</th><th>任务</th><th>位置误差</th><th>座高 / 桌高</th>"
                 "<th>抓取</th><th>抬起</th><th>搬运</th><th>放低</th><th>放稳</th><th>结果</th><th>记录</th></tr></thead><tbody>"]
        for r in items:
            phase = STAGES.get(r["failure_stage"],"")
            result = ("已倒车" if r["completed"] else ("超距 · "+phase if r["failure"]=="out_of_reach"
                      else html.escape(r["failure"]) or "未完成"))
            if r["group"] == "retry":
                phase = "原停车" if r["visit"] == 1 else "重停后"
            elif r["group"].startswith("turn"):
                phase = f'右转 {int(r["group"][4:])} 步'
            else:
                phase = "单杯" if r["requested"] == 1 else "三杯"
            url = f'{html.escape(r["group"])}-{r["steps"]}/'
            parts.append(f'<tr><th>{r["steps"]}</th><td>{phase}</td><td>{float(r["dock_error_m"])*1000:.2f}</td>'
                         f'<td>{float(r["seat_m"])*100:.0f} / {float(r["table_m"])*100:.0f}</td>'
                         + "".join(number(r[stage+"_mm"]) for stage in STAGES)
                         + f'<td>{r["placed"]} / {r["requested"]}</td><td>{result}</td>'
                         f'<td><a href="{url}phases.csv">分段</a> · <a href="{url}steps.csv">逐帧</a></td></tr>')
        return "".join(parts)+"</tbody></table></div>"

    def line(r):
        outcome = "完成并倒车" if r["after_completed"] else "未完成"
        return (f'<p><b>{r["steps"]} 步</b>　沿原车头方向 {r["forward_mm"]:+.2f} mm，向右 {r["right_mm"]:+.2f} mm，'
                f'航向变化 {r["yaw_delta_deg"]:+.2f}°。最小观测余量 {r["before_mm"]:+.2f} → {r["after_mm"]:+.2f} mm，'
                f'放稳 {r["before_placed"]} → {r["after_placed"]} 杯，重停后{outcome}。</p>')

    def refusal(r):
        if r["failure"] != "out_of_reach" or r["failure_request_mm"] == "" or r["failure_body_mm"] == "":
            return ""
        sight = "各次抓取时两条中心射线均可见。" if set((r["cup_rays"]+"|"+r["pad_rays"]).split("|")) == {"clear"} else ""
        label = LABELS.get(r["limiting"], "未记录")
        return (f'<p><b>{r["steps"]} 步 · {r["first_error_us"]/1e6:.3f} 秒</b>　'
                f'首次超距时，请求余量 {r["failure_request_mm"]:+.2f} mm，物理步后实际余量 {r["failure_body_mm"]:+.2f} mm。'
                f'最小值来自{label}。{sight}</p>')

    out = ['''<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>悦享 E50 · 停车与取物</title><style>
body{margin:0 auto;max-width:1220px;padding:4vw;background:#f1f4f5;color:#173542;font:16px/1.7 "Microsoft YaHei",sans-serif}
small{font:bold 13px Consolas;letter-spacing:1px;color:#16665d}h1{font-size:clamp(26px,4vw,42px);line-height:1.25}
h2{margin:36px 0 10px;font-size:21px}p{max-width:86ch}div{overflow:auto;border-radius:10px}
table{width:100%;border-collapse:collapse;background:white;font-size:15px;text-align:right;font-variant-numeric:tabular-nums}
td,th{padding:11px 10px;border-bottom:1px solid #e3e9ea;white-space:nowrap}thead{color:white;background:#1d4e56}
tr:hover td{background:#e8f5f1}td.refused{background:#ffe9db;color:#913512;font-weight:700}a{color:#13625b}
</style><small>NEURALIFE　/　C　·　E50　·　UNITY　/　未标定</small>
<h1>停稳后，四个取物阶段还剩多少距离？</h1>
<p>仅含合成鼠标连续驾驶与物理取杯。位置误差和各段最小余量单位为毫米，座高和桌高单位为厘米。正值是剩余距离，负值是超出的距离。空白横线表示未测到该阶段。</p>
<a href="summary.csv">试次表</a>　<a href="phases.csv">各次抓取的最小余量与射线</a>''']
    for title, groups in (("原始四个接近起点", {"single","batch"}), ("同一试次先失败，再重停", {"retry"}),
                          ("座高和桌高组合", {r["group"] for r in rows if r["group"].startswith("seat")}),
                          ("斜向接近 · 单杯", {"turn127","turn131"}),
                          ("指向变体", {"visible"})):
        selected = [r for r in rows if r["group"] in groups]
        if not selected:
            continue
        out.append(f"<h2>{title}</h2>")
        if "retry" in groups:
            out.extend(line(r) for r in changes)
            if changes:
                out.append('<a href="paired.csv">车体坐标调整记录</a>')
        if "batch" in groups:
            for mode, name in (("single","单杯"),("batch","三杯")):
                tests = [r for r in selected if r["group"] == mode]
                if tests:
                    out.append(f'<b>　{name}完成并倒车 {sum(r["completed"] for r in tests)} / {len(tests)}　</b>')
        out.append(table(selected))
        if "batch" in groups:
            out.extend(refusal(r) for r in selected if r["group"] == "batch")
    out.append('''<h2>测量口径</h2><p>余量按原肩部参考点到杯体中心和侧握点的距离分别从虚拟半径中扣除，同时观察物理步后杯体和控制器请求，两者取较小值。请求越界时，真实杯体可能仍在范围内。第一次因超距中断时仅比较已经发生的阶段。拒绝下降到已占垫时，下降尚未执行。</p>
<p>抓取含手靠近杯体的过程。抬起从升高请求开始，到首次达到提升阈值。搬运含举杯等待和错垫纠正。放低从有效下降请求开始，到松手前。成功以对应杯数放稳、离桌后恢复运动和实际倒车共同确认。三杯任务包含一次刻意错放，若纠正成功会单列错放记录。</p>
<p>射线按杯体或杯垫中心检查首个碰撞面。握持或落杯后，杯体本身可能遮住杯垫，需结合操作阶段与实际命中判断。余量不代表视线、机械可行性或临床能力。静态注入姿态不计入本页。</p></html>''')
    return "".join(out)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("evidence", type=Path, help="NEURALIFE_CHAIR_REPORT directory")
    parser.add_argument("--partial",action="store_true",help="allow individual development trials")
    parser.add_argument("--require-retries",action="store_true",help="require both before/after pairs, regardless of outcome")
    args = parser.parse_args()
    root = args.evidence / "Reach"
    paths = sorted(root.glob("*/steps.csv"))
    if not paths:
        parser.error(f"No steps.csv under {root}")
    rows, phases, by_folder = [], [], {}
    for p in paths:
        a, b = measure(p.parent)
        rows.extend(a)
        phases.extend(b)
        by_folder[p.parent] = b
    entries = {(r["group"], r["steps"]) for r in rows}
    missing = {(g,n) for g in ("batch","single") for n in range(385,389)} - entries
    if missing and not args.partial:
        parser.error(f"Missing original approaches {sorted(missing)}")
    rows.sort(key=lambda r:(r["steps"],r["requested"],r["group"],r["visit"]))
    changes = list(paired(rows))
    if args.require_retries and {r["steps"] for r in changes}!={385,388}:
        parser.error("Missing a second locked table visit at 385 or 388")
    for folder, block in by_folder.items():
        write(folder / "phases.csv", block)
    write(root / "summary.csv", rows)
    write(root / "phases.csv", phases)
    write(root / "paired.csv", changes)
    (root / "index.html").write_text(report(rows,changes),encoding="utf-8")
    print(f"{len(paths)} synthetic trials, {len(rows)} table visits, {len(changes)} retries -> {root / 'index.html'}")


if __name__=="__main__":
    main()
