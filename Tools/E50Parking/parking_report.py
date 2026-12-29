"""Build the E50 off-line parking comparison from one Unity evidence directory."""
import argparse
import csv
import itertools
import json
import math
from html import escape
from pathlib import Path

AXIS = (-10, -5, 0, 5, 10)
ROUTES = range(385, 389)
LAYERS = (
    ("dock_geometry", "停车几何条件", "假设已持续驻车。检查车尾离门、无阻挡、位置误差不超过 10 cm、航向误差不超过 10°。"),
    ("visible", "看得见 B 杯垫", "初始三杯布局。B 中心在屏幕内且射线先命中 B 上表面。已占用和看不见是不同原因。"),
    ("reach", "够得到取放两端", "中杯起点和 B 静置终点均满足手部可达条件。抬升、搬运、避障和纠错另看连续轨迹。"),
    ("completed", "完成三杯并离桌", "125 个注入姿态没有执行抓放。下方四条连续输入轨迹按实际停车位置单列，不映射到邻近格点。"),
)


def check(ok, why):
    if not ok:
        raise ValueError(why)


def rows(path):
    with path.open(encoding="utf-8-sig", newline="") as source:
        result = list(csv.DictReader(source))
    check(result and all(None not in r and None not in r.values() for r in result), f"Incomplete CSV: {path}")
    return result


def flag(value):
    return {"True": True, "False": False}[value]


def grid(path):
    points = {}
    for row in rows(path):
        xyz = tuple(int(row[name]) for name in ("dx_cm", "dz_cm", "dyaw_deg"))
        check(xyz not in points, f"Duplicate pose {xyz}")
        check(not row["completed"], f"Injected pose cannot prove task completion: {xyz}")
        for name in ("dock_geometry", "visible", "available", "pickup", "rest", "reach"):
            row[name] = flag(row[name])
        check(row["reach"] == (row["pickup"] and row["rest"]), f"Inconsistent reach: {xyz}")
        check(math.isfinite(float(row["tail_m"])), f"Missing tail clearance: {xyz}")
        row["completed"] = None
        points[xyz] = row
    check(set(points) == set(itertools.product(AXIS, repeat=3)), "Expected all 125 unique poses")
    return points


def position(frame):
    p = tuple(float(frame[k]) for k in ("x_m", "z_m", "yaw_deg"))
    check(all(map(math.isfinite, p)), "Non-finite parking pose")
    return p


def journey(base, step):
    path = base / "Approach" / f"center-{step}"
    session = json.loads((path / "session.json").read_text(encoding="utf-8-sig"))
    check(session["chair_profile"]["modelId"] == "E50" and session["motion_source"] == "simulated",
          f"Expected simulated E50: {path}")
    events = rows(path / "events.csv")
    frames = rows(path / "frames.csv")
    check(all(e["trial_id"] == session["trial_id"] for e in events), f"Mixed trials: {path}")
    check(all(int(f["tick"]) == i for i, f in enumerate(frames, 1)), f"Missing frame: {path}")
    check(all(int(a["event_id"]) < int(b["event_id"]) and int(a["t_us"]) <= int(b["t_us"])
              for a, b in zip(events, events[1:])), f"Event ordering: {path}")
    parked = next((f for f in frames if flag(f["docked"]) and flag(f["table"])), None)
    check(parked is not None, f"No docked table frame: {path}")
    x, z, yaw = position(parked)
    placed = set()
    entered = exited = enabled = moved = False
    for e in events:
        kind = e["event_type"]
        if kind == "table_enter":
            check(not entered, f"Unexpected second table task: {path}")
            entered = True
        elif kind == "cup_placed" and entered and not exited:
            fields = dict(kv.split("=", 1) for kv in e["reason"].split(";") if "=" in kv)
            if fields["actual_pad"] == fields["pad"]:
                placed.add((fields["id"], fields["actual_pad"]))
        elif kind == "table_exit" and entered and not e["reason"]:
            exited = True
        elif kind == "drive_enabled" and exited:
            enabled = True
        elif kind == "post_table_motion" and enabled:
            moved = True
    confirmed = placed == {("403", "A"), ("404", "B"), ("405", "C")}
    locked = [f for f in frames if flag(f["table"])]
    still = all(not flag(f["authorized"]) and position(f) == (x, z, yaw) for f in locked)
    angle = math.radians(yaw)
    reverse = any(not flag(f["table"]) and flag(f["authorized"])
                  and (float(f["x_m"])-x)*math.sin(angle)+(float(f["z_m"])-z)*math.cos(angle) < -.0001
                  for f in frames[int(locked[-1]["tick"]):])
    success = confirmed and moved and still and reverse and int(locked[-1]["placed"]) == 3
    last = events[-1]
    at = int(last["t_us"]) / 1e6
    short = last["reason"].split(";")[0]
    detail = last["event_type"] + (" · " + short if short else "")
    state = "完成并倒车" if success else "未完成"
    summary = (f'<tr><th><a href="Approach/center-{step}/frames.csv">{step}</a></th>'
               f'<td>{x:.6f}</td><td>{z:.6f}</td><td>{yaw:.4f}°</td>'
               f'<td>{float(parked["target_error_m"])*100:.2f}</td><td>{len(placed)} / 3</td>'
               f'<td class="{"yes" if success else "no"}">{state}</td>'
               f'<td><a href="Approach/center-{step}/events.csv">{at:.3f} s · {escape(detail)}</a></td></tr>')
    return session, success, summary


def layer(points, key, title):
    # All plots use the same X/Z orientation. No interpolation or nearest-bin labels.
    pieces = [f'<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 1140 256" role="img" '
              f'aria-label="{title}" font-family="sans-serif" text-anchor="middle" fill="#24425a">',
              f'<title>{title}</title><rect width="1140" height="256" fill="#fff"/>']
    for col, yaw in enumerate(AXIS):
        origin = 45 + col * 227
        pieces.append(f'<text x="{origin+85}" y="23" font-weight="bold">Δθ {yaw:+d}°</text>')
        for i, value in enumerate(AXIS):
            pieces.append(f'<text x="{origin+i*34+17}" y="228" font-size="13">{value}</text>')
            pieces.append(f'<text x="{origin-18}" y="{192-i*34}" font-size="13">{value}</text>')
        for i, x in enumerate(AXIS):
            for j, z in enumerate(reversed(AXIS)):
                p = points[x, z, yaw]
                value = p[key]
                left, top = origin + i*34, 35 + j*34
                color, symbol, label = {True: ("#106b66", "✓", "符合"),
                                        False: ("#fbe4d5", "×", "不符合"),
                                        None: ("#fff", "", "未执行")}[value]
                ink = "#fff" if value else "#98421a"
                border = "#c7d0db" if value is None else color
                tooltip = f"ΔX {x} cm · ΔZ {z} cm · Δθ {yaw}° / {label}"
                if key == "visible":
                    tooltip += f' / {p["ray_hit"] or "未命中"} / ' + ("空闲" if p["available"] else "占用")
                elif key == "reach":
                    tooltip += " / 起点" + ("可达" if p["pickup"] else "够不到") + " / 终点" + ("可达" if p["rest"] else "够不到")
                elif key == "dock_geometry":
                    tooltip += f' / 车尾余量 {float(p["tail_m"]):.3f} m / {p["obstruction"] or "无阻挡"}'
                pieces.append(f'<g><title>{escape(tooltip)}</title>'
                              f'<rect x="{left+1}" y="{top+1}" width="31" height="31" rx="4" fill="{color}" stroke="{border}"/>'
                              f'<text x="{left+17}" y="{top+23}" font-size="18" fill="{ink}">{symbol}</text></g>')
    pieces.append('<text x="570" y="251" font-size="13">ΔZ (cm) ↑　　ΔX (cm) →</text></svg>')
    return "\n".join(pieces)


STYLE = """
body{margin:0 auto;padding:32px 3vw;max-width:1200px;font:16px/1.6 'Microsoft YaHei',sans-serif;
color:#183651;background:#f0f4f7;font-variant-numeric:tabular-nums}
section{margin:22px 0;background:white;border:1px solid #d2e0e8;border-radius:14px;padding:20px;break-inside:avoid}
h1,h2,p{margin:0 0 10px}h1{font-size:32px}h2{font-size:21px}p,small{color:#476075}
a{color:#116660;text-underline-offset:3px}b,.yes{color:#106b66}.no{color:#98421a}strong{float:right}
.scroll{overflow-x:auto}svg,table{display:block;width:100%;min-width:880px}
table{display:table;border-collapse:collapse;font-size:14px}td,th{text-align:left;padding:9px;border-bottom:1px solid #dfe6eb}
code{overflow-wrap:anywhere}thead{background:#f2f6fa}footer{font-size:14px}
@media print{body{padding:0;background:#fff}svg,table{min-width:0}table{font-size:10px}section{margin:8px 0;padding:12px}h2{font-size:17px}p{font-size:13px}}
"""


def report(base):
    points = grid(base / "parking.csv")
    runs = [journey(base, step) for step in ROUTES]
    check(len({s["trial_id"] for s, _, _ in runs}) == len(runs), "Repeated trial")
    session = runs[0][0]
    for other, _, _ in runs[1:]:
        for key in ("build_sha", "unity", "fixed_dt_s", "dock_xz_m", "input_source", "visual_revision", "motion_revision", "chair_profile"):
            check(other[key] == session[key], f"Different run conditions: {key}")
    dock = session["dock_xz_m"]
    count = sum(success for _, success, _ in runs)
    overlap = sum(p["dock_geometry"] and p["visible"] and p["reach"] for p in points.values())
    html = ['<!doctype html><html lang="zh-CN"><meta charset="UTF-8"><meta name="viewport" content="width=device-width,initial-scale=1">',
            f'<title>E50 · 停车与取放</title><style>{STYLE}</style><body>',
            f'<small>NEURALIFE　/　E50　/　{escape(base.parent.name)}　/　Unity 合成输入</small>',
            '<h1>停车位置与取杯结果</h1>',
            f'<p>三项几何条件同时满足 <b>{overlap} / 125</b>　·　连续驾驶后完成三杯并离桌 <b>{count} / 4</b></p>',
            f'<p>坐标以室内停车目标 X {dock["x"]:.2f} m、Z {dock["y"]:.2f} m、航向 90° 为基准。按偏航差从左至右排列，横轴为 ΔX，纵轴为 ΔZ。</p>',
            '<b>✓ 符合</b>　<span class="no">× 不符合</span>　□ 未执行　·　悬停查看单点条件　·　<a href="parking.csv">原始几何表</a>']
    for i, (key, title, note) in enumerate(LAYERS, 1):
        svg = layer(points, key, title)
        name = f"parking-{i}-{key}.svg"
        (base / name).write_text(svg, encoding="utf-8")
        outcome = f'{sum(bool(p[key]) for p in points.values())} / 125' if key != "completed" else "125 点未执行"
        html.append(f'<section><h2><strong>{outcome}</strong>0{i}　{title}</h2><p>{note}　<a href="{name}">SVG</a></p>'
                    f'<div class="scroll">{svg}</div></section>')
    html.append('<section><h2>连续驾驶实测 · 原始中心瞄准</h2><p>记录首个已停稳且进入桌面的车轴坐标。点击步数查看帧日志，点击末事件查看原试次。错放后允许纠正。</p>'
                '<div class="scroll"><table><thead><tr><th>直行步数</th><th>X / m</th><th>Z / m</th><th>航向</th><th>误差 / cm</th><th>已放杯</th><th>结果</th><th>末事件 · 物理时钟</th></tr></thead><tbody>')
    html.extend(item for _, _, item in runs)
    html.append('</tbody></table></div><p>完成要求三杯各归对应杯垫、桌面全程锁车、正常离桌、重新授权、出现离桌运动事件及倒车位移。末事件仅用于定位，未必是首个失败原因。</p></section>')
    label = "　·　".join(str(session[k]) for k in ("unity", "visual_revision", "motion_revision", "input_source"))
    html.append(f'<footer>{escape(label)}　·　{session["fixed_dt_s"]*1000:.1f} ms / 步　·　未做实车标定<br>'
                f'会话声明的构建 SHA　<code>{escape(session["build_sha"])}</code>　·　工作区差异另见构建清单</footer></body></html>')
    (base / "parking.html").write_text("\n".join(html), encoding="utf-8")
    print(f"{base / 'parking.html'} | geometry intersection {overlap}/125 | continuous runs {count}/4")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("evidence", type=Path, help="One run's NEURALIFE_CHAIR_REPORT directory")
    report(parser.parse_args().evidence.resolve())
