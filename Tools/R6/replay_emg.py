"""Build a private offline viewer. Export only synthetic records to version control."""

import argparse
import json
import copy
from pathlib import Path
from emg import uci, fit_fixture, synthetic, stream
from study import extract, train, split
from trial import ROOT


def build(out, folder=None, people=(31,)):
    out = Path(out).resolve()
    if folder:
        if out.is_relative_to(ROOT):
            raise ValueError("keep human inputs outside repository")
        records = list(uci(Path(folder) / "uci.zip"))
        m = train(
            [extract(r) for r in records if split(r) == "train"], list(range(1, 8))
        )
        selected = [r for r in records if r.person in people and split(r) == "test"]
        if not selected:
            raise ValueError("select 31–36")
    else:
        m = fit_fixture()
        selected = [synthetic(1), synthetic(2, (1, 2, 3, 4, 5, 6, 7, 1))]
    data = {}
    for r in selected:
        for bad in [False, True]:
            rec = copy.deepcopy(r)
            if bad:
                rec.x[len(rec.t) // 2 :, 2] = 0
            rows = []
            for i, o in stream(rec, m):
                rows.append([int(rec.t[i]), rec.x[i].tolist(), o, int(rec.y[i])])
                if "stop" in o:
                    break
            data[r.name + (" · CH3 平线" if bad else " · 原输入")] = rows
    template = Path(__file__).with_name("signal.html").read_text(encoding="utf8")
    out.write_text(
        template.replace(
            "/*DATA*/", json.dumps(data, ensure_ascii=False).replace("</", "<\\/")
        ),
        encoding="utf8",
    )


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("out")
    p.add_argument("--data")
    p.add_argument("--people", type=int, nargs="+", default=[31])
    a = p.parse_args()
    build(a.out, a.data, a.people)
