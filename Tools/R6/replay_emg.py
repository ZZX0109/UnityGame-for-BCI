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


def export_local(path, folder=None, net=False):
    """Single licensed local file for the offline viewer. Never commit."""
    import csv

    path = Path(path).resolve()
    if path.is_relative_to(ROOT):
        raise ValueError("local data outside repository")
    if folder:
        data = list(uci(Path(folder) / "uci.zip"))
        rows = [extract(r) for r in data if split(r) == "train"]
        if net:
            from intent_net import train as train_nets

            m = train_nets(rows)["raw"]
        else:
            m = train(rows, list(range(1, 8)))
        r = next(a for a in data if a.person == 31 and a.session == 1)
    else:
        if net:
            raise ValueError("local licensed training data required for --net")
        r = synthetic(7)
        m = fit_fixture()
    if net:
        with path.open("x", newline="") as f:
            w = csv.writer(f, lineterminator="\n")
            m.write(w)
            for t, x in zip(r.t, r.x):
                w.writerow([t, *x])
        return
    z, linear = m.model.steps[0][1], m.model.steps[1][1]
    if list(linear.classes_) != list(range(1, 8)):
        raise ValueError("7 classes required")
    with path.open("x", newline="") as f:
        w = csv.writer(f, lineterminator="\n")
        w.writerow(["r61.local.8x7"])
        w.writerow(z.mean_)
        w.writerow(z.scale_)
        for vec, b in zip(linear.coef_, linear.intercept_):
            w.writerow([*vec, b])
        w.writerow([0.32, 0.27, 1, 0.54])
        for t, x in zip(r.t, r.x):
            w.writerow([t, *x])


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("out")
    p.add_argument("--data")
    p.add_argument("--people", type=int, nargs="+", default=[31])
    p.add_argument("--unity", action="store_true")
    p.add_argument("--net", action="store_true")
    a = p.parse_args()
    if a.net and not a.unity:
        p.error("--net requires --unity")
    if a.unity:
        export_local(a.out, a.data, a.net)
    else:
        build(a.out, a.data, a.people)
