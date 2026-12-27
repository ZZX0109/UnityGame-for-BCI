"""Regenerate six paired trajectory reviews. No serialized models or human frames."""

import json, sys
from pathlib import Path
from trial import ROOT, revision
from deep_review import verify

CASES = [
    (
        "重物恢复",
        123238,
        "wrap",
        "reduced",
        194,
        "braked",
        "early",
        "原低摩擦物体。约 259 g，回落时对照超过 8 mm，提前闭合方案通过。",
    ),
    (
        "新增失败",
        123385,
        "wrap",
        "reduced",
        196,
        "braked",
        "early",
        "原低摩擦物体。提前闭合仍有代价，这件约 250 g 的重物由通过变成超限。",
    ),
    (
        "两组失抓",
        123404,
        "pinch",
        "reduced",
        93,
        "braked",
        "early",
        "原低摩擦物体。两次均在起升时超限。保护触发后按承托情况退让，不能计作成功。",
    ),
    (
        "光滑极限",
        122000,
        "tripod",
        "slick",
        52,
        "braked",
        "cradle",
        "原极滑物体。无凸缘，改用双列拇指也未抬起。对侧接触不代表有足够的竖向支撑。",
    ),
    (
        "凸缘支撑",
        122000,
        "tripod",
        "slick",
        180,
        "registered",
        "gentle",
        "另造的带凸缘训练物。相同有噪声的高度估计。单列垫发生侧向漂移，双列加闭合限幅通过。",
    ),
    (
        "凸缘拒抓",
        122174,
        "pinch",
        "slick",
        56,
        "lateral",
        "gentle",
        "带凸缘训练物。相同双列指垫，增加闭合限幅后触发牵引保护，未起升。",
    ),
]
LABELS = dict(
    braked="单列限幅",
    early="提前闭合",
    cradle="双列指垫",
    registered="单列预定位",
    lateral="双列预定位",
    gentle="双列预定位与限幅",
)


def replay(root, dest):
    import cradle, early_load
    from carriage import p

    rows = []
    p.connect(p.DIRECT)
    try:
        for name, k, mode, cond, focus, first, second, note in CASES:
            study, folder = (
                (early_load, "payload") if k >= 123000 else (cradle, "cradle")
            )
            old = json.loads((root / folder / f"{k}.json").read_text())
            if old["config"] != study.HASH:
                raise ValueError("protocol mismatch")
            group = next(
                g
                for g in old["rows"]
                if g[0]["mode"] == mode and g[0]["condition"] == cond
            )
            methods = []
            for arm in (first, second):
                trace = []
                result = study.single(k, mode, cond, arm, trace)
                ref = next(r for r in group if r["variant"] == arm)
                if len(trace) != 264 or any(
                    result[a] != ref[a] for a in ref if a != "cpu_ms"
                ):
                    raise ValueError((k, arm))
                frames = []
                for v in trace:
                    s = v["sensors"]
                    values = [
                        v["position"][0],
                        s["z"],
                        v["wrist"][0],
                        v["wrist"][2],
                        v["slip"],
                    ]
                    frames.append(
                        [round(x * 1000, 5) for x in values]
                        + [round(s[x], 5) for x in ("thumb", "opposing", "support")]
                        + [v["stop"], v["release"]]
                    )
                methods.append(dict(row=dict(result, arm=LABELS[arm]), frames=frames))
            rows.append(
                dict(
                    name=name,
                    methods=methods,
                    seed=k,
                    focus=focus,
                    note=note,
                    source=old["sha"],
                )
            )
    finally:
        p.disconnect()
    dest.parent.mkdir(parents=True, exist_ok=True)
    data = json.dumps(
        dict(sha=revision(), cases=rows),
        ensure_ascii=False,
        allow_nan=False,
        separators=(",", ":"),
    )
    template = Path(__file__).with_name("deep_review.html").read_text()
    dest.write_text(
        template.replace("抓握与搬运复盘", "重物与极滑抓握复盘")
        .replace("停机 ", "保护退让 ")
        .replace("/*PAYLOAD*/", data.replace("</", "<\\/")),
        encoding="utf8",
    )


if __name__ == "__main__":
    target = Path(sys.argv[2]).resolve()
    if target.is_relative_to(ROOT):
        raise ValueError("external file")
    if sys.argv[1] == "verify":
        verify(target)
    else:
        replay(Path(sys.argv[1]), target)
