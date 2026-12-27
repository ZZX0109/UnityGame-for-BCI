"""Self-contained, offline replay of actual simulator traces."""

import gzip
import base64
import json
import sys
from pathlib import Path
import emg
import mechanism
import soft
import dexterity
import body
import exo
import links
import fold
from trial import replay, revision


def cases():
    yield "A", "肌电开合", emg.demo, "单窗线性"
    for name, title in zip(
        mechanism.JOINTS, ["门把手", "抽屉", "钥匙插槽", "剪刀", "螺丝刀"]
    ):
        yield (
            "B",
            title,
            lambda fault, base: mechanism.run(name, fault, base),
            "自由刚体代理",
        )
    for name, title in zip(
        ["sponge", "towel", "page", "rope"], ["海绵", "毛巾", "翻页", "绳子"]
    ):
        yield (
            "C",
            title,
            lambda fault, base: soft.simulate(name, fault, base)[0],
            "单子步",
        )
    yield "C", "双角对折", lambda f, b: fold.run(f, b)[0], "双子步"
    for name, title in zip(dexterity.GOAL, ["掌内钥匙", "翻硬币", "转笔", "扣纽扣"]):
        yield (
            "D",
            title,
            lambda fault, base: dexterity.run(
                name,
                "no_thumb" if fault else "",
                "manual" if base else "plan",
                error=0.16,
            ),
            "预设手控",
        )
    yield "E", "坐姿估计", body.demo, "双骨 IK"
    yield "F", "辅助伸手", exo.demo, "无辅助"
    yield (
        "F",
        "固定辅助",
        lambda f, b: exo.simulate("none" if b else "fixed", fault="axis" if f else "")[
            0
        ],
        "无辅助",
    )
    for fn, title, failure, base in [
        (links.x01, "肌电开合＋辅助腕轨迹", "loss", "单窗线性"),
        (links.x02, "同一钥匙换姿与插入", "drop", "预设手控"),
        (links.x03, "纸带与扣眼代理", "support", "固定板"),
        (links.x04, "坐姿辅助", "axis", "无辅助"),
        (links.x05, "坐姿取钥匙", "loss", "无辅助＋预设手控"),
    ]:
        yield (
            fn.__name__.upper(),
            title,
            lambda fault, b: fn(failure if fault else "", b),
            base,
        )


def build(path, logs=None):
    content = []
    if logs:
        logs.mkdir(parents=True, exist_ok=True)
    for m, title, fn, base in cases():
        row = dict(id=m, title=title, base=base, variants=[])
        for b in [False, True]:
            for f in [False, True]:
                tr = fn(f, b)
                frames = list(replay(tr.frames))
                if logs:
                    tr.save(logs / f"{m}-{title}-{int(b)}-{int(f)}.jsonl")
                row["variants"].append(frames)
        content.append(row)
    payload = base64.b64encode(
        gzip.compress(
            json.dumps(
                content, separators=(",", ":"), ensure_ascii=False, allow_nan=False
            ).encode(),
            mtime=0,
        )
    ).decode()
    page = Path(__file__).with_name("overview.html").read_text(encoding="utf8")
    Path(path).write_text(
        page.replace("PAYLOAD", payload).replace("REVISION", revision()),
        encoding="utf8",
    )
    print(len(content), "tasks", len(payload), "encoded bytes")


if __name__ == "__main__":
    build(sys.argv[1], Path(sys.argv[2]) if len(sys.argv) > 2 else None)
