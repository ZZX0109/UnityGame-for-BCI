"""Render only measured replay outputs from corner_check, with the original windows."""

import sys, json
from pathlib import Path
from deep_review import verify
from trial import ROOT

CASES = [
    (
        "夹持与承托",
        128012,
        "pinch",
        "early",
        "toe",
        119,
        "原圆柱没有凸缘。观察抬起后的桌面支撑与双侧反力。底角的法向分量参与承重，不能归因于纯摩擦。",
    ),
    (
        "横向纠偏",
        132004,
        "tripod",
        "toe",
        "follow",
        176,
        "同一重圆柱，纠偏使 240 Hz 下的转移成功。更细的四子步试验仍失败，不能按稳健完成处理。",
    ),
    (
        "新增失败",
        132134,
        "tripod",
        "toe",
        "follow",
        191,
        "对照通过，纠偏臂回落时偏离。相对侧偏从第 189 步的 4.3 mm 增至第 191 步的 5.7 mm。",
    ),
    (
        "最差侧滑",
        132056,
        "tripod",
        "toe",
        "follow",
        156,
        "两臂都失败。纠偏臂在第 156 步进入保护退让。退让后的位移仍计入全程滑移。",
    ),
    (
        "步长敏感",
        129000,
        "pinch",
        "held",
        "quarter",
        133,
        "四个物理子步，比较保持指令与线性插值两种离散方案。两者使用各自的等效伺服增益，控制采样均为 240 Hz。",
    ),
    (
        "稳定对照",
        132003,
        "pinch",
        "follow",
        "follow4",
        215,
        "同一方块在三种插值步长均通过。对比接近、落桌支撑和释放。底端侵入超过 0.27 mm 时，单独标为待复验。",
    ),
]
LABELS = dict(
    early="原指垫",
    toe="双触点",
    follow="双触点与纠偏",
    follow4="纠偏 · 四子步",
    held="保持 · 四子步",
    quarter="插值 · 四子步",
)


def build(src, dest):
    audit = json.loads((src / "audit.json").read_text())
    cases = []
    for label, k, mode, a, b, tick, note in CASES:
        methods = []
        for v in (a, b):
            doc = json.loads((src / f"{k}-{mode}-{v}.json").read_text())
            r = doc["result"]
            if doc["sha"] != audit["sha"] or (r["seed"], r["mode"], r["variant"]) != (
                k,
                mode,
                v,
            ):
                raise ValueError("case")
            frames = []
            for f in doc["trace"]:
                s = f["sensors"]
                mm = (f["position"][0], s["z"], f["wrist"][0], f["wrist"][2], f["slip"])
                frames.append(
                    [round(x * 1000, 5) for x in mm]
                    + [round(s[x], 5) for x in ("thumb", "opposing", "support")]
                    + [f["stop"], f["release"], round(1000 * s["y"], 4)]
                )
            if len(frames) != 264:
                raise ValueError("truncated")
            methods.append(dict(row=dict(r, arm=LABELS[v]), frames=frames))
        cases.append(
            dict(
                name=label,
                methods=methods,
                seed=k,
                focus=tick,
                note=note,
                source=audit["sha"],
            )
        )
    data = json.dumps(
        dict(sha=audit["sha"], cases=cases),
        ensure_ascii=False,
        allow_nan=False,
        separators=(",", ":"),
    )
    template = Path(__file__).with_name("deep_review.html").read_text()
    template = (
        template.replace("抓握与搬运复盘", "无凸缘极滑重物复盘")
        .replace("停机 ", "保护退让 ")
        .replace("(k/240)", "((k+1)/240)")
    )
    marker = """'<div class="plot">高度"""
    if template.count(marker) != 1:
        raise ValueError("review template changed")
    audit_row = """'<div class="row"><small>相对侧偏 '+fmt(t[10])+' mm</small><small>'+ (r.tip_mm==null?'原指垫':('底端峰值侵入 '+r.tip_mm.toFixed(3)+' mm'+(r.tip_mm>.27?' · 待复验':'')))+'</small></div>'+"""
    dest.write_text(
        template.replace(marker, audit_row + marker).replace(
            "/*PAYLOAD*/", data.replace("</", "<\\/")
        ),
        encoding="utf8",
    )


if __name__ == "__main__":
    dest = Path(sys.argv[2]).resolve()
    if dest.is_relative_to(ROOT):
        raise ValueError("external only")
    if sys.argv[1] == "verify":
        verify(dest)
    else:
        build(Path(sys.argv[1]), dest)
