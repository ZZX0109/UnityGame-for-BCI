"""Compare the static three-cup workspace with the original B-pad parking grid."""
import argparse
import json
import math
import sys
from pathlib import Path

sys.dont_write_bytecode = True
from parking_report import AXIS, check, flag, grid, rows

STAGES = {"Pickup": "抓取", "Lift": "抬起", "Transport": "搬运", "Lower": "放低"}
STATES = {
    "Outside": ("停车未达标", "#e5eaec"),
    "Ready": ("三杯路径通过", "#9bdccd"),
    "EndpointOut": ("端点超距", "#ffdb93"),
    "PathOut": ("途中超距", "#ffa89d"),
    "Occluded": ("目标不可见", "#c2ccfb"),
    "Blocked": ("路径受阻", "#d7b7df"),
}


def compare(evidence):
    original = grid(evidence / "parking.csv")
    data = {}
    for row in rows(evidence / "Reach" / "grid.csv"):
        key = tuple(int(row[k]) for k in ("dx_cm", "dz_cm", "dyaw_deg"))
        check(key in original and key not in data, f"Unknown or duplicate pose {key}")
        base = original[key]
        row["old"] = base["dock_geometry"] and base["visible"] and base["reach"]
        clear = flag(row["clear"])
        check(clear == base["dock_geometry"], f"Parking geometry mismatch at {key}")
        state = row["state"]
        check(state in STATES and state != "Outside", f"Unknown result at {key}")
        check(row["stage"] in STAGES and row["slot"] in ("1", "2", "3"), f"Unknown segment at {key}")
        row["result"] = state if clear else "Outside"
        for name in ("margin_mm", "delta_x_mm", "delta_z_mm", "delta_yaw_deg", "better_mm"):
            row[name] = float(row[name])
            check(math.isfinite(row[name]), f"Invalid {name} at {key}")
        margin = row["margin_mm"]
        if state in ("Ready", "PathOut", "EndpointOut"):
            check((margin >= 0) == (state == "Ready"), f"Inconsistent margin at {key}")
        row["hint"] = flag(row["has_suggestion"])
        moved = any(abs(row[k]) > .001 for k in ("delta_x_mm", "delta_z_mm", "delta_yaw_deg"))
        check(row["hint"] == moved, f"Missing or spurious adjustment at {key}")
        if row["hint"]:
            check(clear and state != "Ready" and row["better_mm"] >= 0 and row["better_mm"] > margin,
                  f"Invalid suggestion at {key}")
        data[key] = row
    check(data.keys() == original.keys(), "Expected all 125 matching poses")
    return data


def counts(data):
    points = list(data.values())
    categories = {key: sum(r["result"] == key for r in points) for key in STATES}
    clear = len(points) - categories["Outside"]
    old = sum(r["old"] for r in points)
    ready = categories["Ready"]
    both = sum(r["old"] and r["result"] == "Ready" for r in points)
    hints = sum(r["hint"] for r in points)
    return dict(analysis="static_simulation", poses=len(data), clear=clear, by_state=categories,
                original_B=old, three_routes=ready, both=both, B_only=old-both, routes_only=ready-both,
                suggestions=hints, no_suggestion=clear-ready-hints, completed=None)


def segment(row):
    return "ABC"[int(row["slot"])-1] + " · " + STAGES[row["stage"]]


def delta(v):
    return f"{v:+.1f}" if abs(v) >= .05 else "0"


def plot(data, totals):
    draw = ['''<svg xmlns="http://www.w3.org/2000/svg" width="1550" height="540" viewBox="0 0 1550 540" lang="zh-CN">
<title>E50 三杯静态可达范围与停车调整方向</title>
<style>text{font-family:"Microsoft YaHei",sans-serif;fill:#173542;font-variant-numeric:tabular-nums}</style>
<rect width="100%" height="100%" rx="14" fill="white"/>
<defs><marker id="head" markerWidth="5" markerHeight="5" refX="4" refY="2.5" orient="auto"><path d="M0 0L5 2.5L0 5Z" fill="#173542"/></marker></defs>''']

    def label(x, y, text, size=16, align="middle", bold=400):
        draw.append(f'<text x="{x}" y="{y}" font-size="{size}" text-anchor="{align}" font-weight="{bold}">{text}</text>')

    label(24, 42, "E50　/　三杯路径与停车调整", 27, "start", 700)
    label(1520, 41, f'静态姿态 {len(data)}　·　停车合格 {totals["clear"]}　·　三杯通过 {totals["three_routes"]}　·　有调整建议 {totals["suggestions"]}', 20, "end", 700)
    for i, (key, (name, color)) in enumerate(STATES.items()):
        x = 26 + 210*i
        draw.append(f'<rect x="{x}" y="71" width="19" height="19" rx="4" fill="{color}"/>')
        label(x+29, 87, f'{name}  {totals["by_state"][key]}', 17, "start")
    label(1520, 87, f'●  原 B 条件通过  {totals["original_B"]}', 17, "end")
    for i, yaw in enumerate(AXIS):
        left = 47 + i*306
        label(left+130, 133, f"航向偏差 {yaw:+d}°", 19, bold=700)
        for j, tick in enumerate(AXIS):
            label(left+j*52+26, 436, tick)
            label(left-17, 188+48*j, -tick)
        for j, z in enumerate(reversed(AXIS)):
            for k, x in enumerate(AXIS):
                row = data[x, z, yaw]
                result = row["result"]
                name, color = STATES[result]
                cx, cy = left+k*52+26, 182+j*48
                info = f"X {x} cm / Z {z} cm / {yaw}° · {name}"
                if result != "Outside":
                    info += f' · {segment(row)} · {row["margin_mm"]:+.3f} mm'
                if row["hint"]:
                    dx, dz, turn = (row[key] for key in ("delta_x_mm", "delta_z_mm", "delta_yaw_deg"))
                    info += f' · ΔX {delta(dx)} mm / ΔZ {delta(dz)} mm / {delta(turn)}° → {row["better_mm"]:+.3f} mm'
                draw.append(f'<g><title>{info}</title><rect x="{cx-25}" y="{cy-22}" width="50" height="44" rx="5" fill="{color}"/>')
                if row["old"]:
                    draw.append(f'<circle cx="{cx-19}" cy="{cy-16}" r="3" fill="#173542"/>')
                if result != "Outside":
                    label(cx, cy-1, delta(row["margin_mm"]), 15, bold=700)
                    if row["hint"] and abs(turn) > .01:
                        label(cx, cy+16, f'{"右" if turn>0 else "左"} {abs(turn):.0f}°', 13)
                    elif row["hint"]:
                        length = math.hypot(dx, dz)
                        label_x, label_y = 8*dx/length, -7*dz/length
                        draw.append(f'<path d="M{cx-label_x:.1f} {cy+11-label_y:.1f}l{2*label_x:.1f} {2*label_y:.1f}" stroke="#173542" stroke-width="1.7" marker-end="url(#head)"/>')
                    else:
                        label(cx, cy+16, segment(row), 12)
                draw.append("</g>")
    label(25, 480, "横轴 X 向右、纵轴 Z 向上，单位 cm。格内为限制路径的余量（mm），负值表示超距。箭头表示世界坐标中的调整方向，长度不代表距离。", 17, "start")
    label(25, 515, "黑点只判断停车、B 可见及中杯两端可达。色块按三杯整组判断。假设已驻车，未执行抓放或重新停车，不能据此计算任务成功率。", 17, "start")
    return "\n".join(draw) + "</svg>"


def page(data, totals):
    body = ['''<!doctype html><html lang="zh-CN"><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>悦享 E50 · 三杯静态可达范围</title><style>
body{max-width:1550px;margin:auto;padding:3vw;background:#f1f4f5;color:#173542;font:16px/1.7 "Microsoft YaHei",sans-serif}
div{overflow:auto;border-radius:12px}svg{display:block;width:100%;min-width:1220px;height:auto}a{color:#13625b}
table{border-collapse:collapse;width:100%;text-align:right;background:white;font-variant-numeric:tabular-nums}
th,td{padding:8px 14px;white-space:nowrap;border-bottom:1px solid #e3e9ea}th{background:#1d4e56;color:white}tr:hover{background:#e8f5f1}
</style><div>''', plot(data, totals), "</div>",
            f'<p>两种条件均通过 <b>{totals["both"]}</b> 个，仅原 B 条件通过 <b>{totals["B_only"]}</b> 个，仅三杯条件通过 <b>{totals["routes_only"]}</b> 个。'
            '两种分析的检查目标不同，不能将差值解读为性能变化。</p>',
            '<p>停车条件含位置、航向、车尾过门和车身无碰撞，未测连续驻车时长。三杯按各自目标杯垫检查可见性、路径遮挡、杯心及侧握点余量。'
            '以限制杯的最小余量标示阶段，遮挡和受阻优先显示。静态路径不包含错垫纠正、离桌或倒车。</p>',
            '<a href="grid.csv">三杯原始数据</a>　<a href="../parking.csv">原 B 数据</a>　<a href="workspace.svg">下载图表</a>　<a href="workspace-summary.json">汇总</a>',
            f'<h2>建议调整的 {totals["suggestions"]} 个停车姿态</h2>',
            f'<p>另有 {totals["no_suggestion"]} 个停车合格但三杯未通过的姿态，在本次搜索范围内未找到建议。'
            '坐标为相对目标的世界坐标偏移。正角向右，负角向左。调整量用于重新选择停车点，横向偏移不能直接作为轮椅平移指令。</p>',
            '<div><table><thead><tr><th>X / Z (cm)</th><th>航向偏差</th><th>原因</th><th>限制阶段</th><th>原余量 (mm)</th>'
            '<th>ΔX (mm)</th><th>ΔZ (mm)</th><th>Δ航向</th><th>预计余量 (mm)</th></tr></thead><tbody>']
    for (x, z, yaw), row in sorted(data.items(), key=lambda item: (item[0][2], -item[0][1], item[0][0])):
        if row["hint"]:
            cells = (f"{x} / {z}", f"{yaw}°", STATES[row["result"]][0], segment(row), f'{row["margin_mm"]:+.2f}',
                     delta(row["delta_x_mm"]), delta(row["delta_z_mm"]), delta(row["delta_yaw_deg"])+"°", f'{row["better_mm"]:+.2f}')
            body.append("<tr>"+"".join(f"<td>{v}</td>" for v in cells)+"</tr>")
    return "".join(body) + "</tbody></table></div></html>"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("evidence", type=Path, help="NEURALIFE_CHAIR_REPORT directory")
    args = parser.parse_args()
    root = args.evidence / "Reach"
    data = compare(args.evidence)
    totals = counts(data)
    (root / "workspace.svg").write_text(plot(data, totals), encoding="utf-8")
    (root / "workspace.html").write_text(page(data, totals), encoding="utf-8")
    (root / "workspace-summary.json").write_text(json.dumps(totals, indent=2)+"\n", encoding="utf-8")
    print(json.dumps(totals))


if __name__ == "__main__":
    main()
