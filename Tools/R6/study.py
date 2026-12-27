"""Run only on local, licensed files. No raw samples in summary."""

import hashlib
import time
import sys
from pathlib import Path
import numpy as np
from sklearn.metrics import confusion_matrix, f1_score
from emg import Linear, Hand, windows, uci, grab
from trial import dump, revision


def split(r):
    if r.x.shape[1] == 28:
        return "train" if r.session == 1 else "test"
    return "train" if r.person <= 24 else "dev" if r.person <= 30 else "test"


def extract(r):
    indices = []
    x = []
    valid = []
    for i, v in windows(r):
        indices.append(i)
        valid.append(not isinstance(v, str))
        x.append(v if valid[-1] else np.zeros(3 * r.x.shape[1]))
    i = np.array(indices, dtype=int)
    y = r.y[i]
    # Use complete, stationary windows only in training. Test includes transitions.
    starts = np.r_[0, 1 + np.flatnonzero(np.diff(r.y))]
    onset = starts[np.searchsorted(starts, i, side="right") - 1]
    return dict(
        x=np.array(x),
        t=r.t[i],
        y=y,
        onset=r.t[onset],
        ok=np.array(valid),
        person=r.person,
        session=r.session,
        train=(r.t[i] - r.t[onset] >= 200) & np.array(valid),
        source=r.name,
        rest_min=float(
            np.sum(
                np.where(
                    (r.y[:-1] == 1) & (np.diff(r.t) > 0) & (np.diff(r.t) <= 20),
                    np.diff(r.t),
                    0,
                )
            )
            / 60000
        ),
        segments=[(int(r.y[k]), float(r.t[k])) for k in starts if r.y[k]],
    )


def train(rows, classes):
    x = np.concatenate([r["x"][r["train"]] for r in rows])
    y = np.concatenate([r["y"][r["train"]] for r in rows])
    mask = np.isin(y, classes)
    return Linear(x[mask], y[mask])


def predict(r, m, method):
    if callable(method):
        return method(r, m)
    x = r["x"]
    h = Hand(m)
    if method == "rms":
        decisions = np.where(x[:, : m.channels].mean(1) > (m.rest + m.active) / 2, 2, 1)
    else:
        pred, confidence = m.infer(x)
        if method == "linear":
            decisions = np.where(confidence >= 0.6, pred, 0)
        else:
            decisions = np.zeros(len(x), dtype=int)
            for j, (p, c, v) in enumerate(zip(pred, confidence, x)):
                if r["ok"][j]:
                    decisions[j] = h.apply(int(p), c, v)["decision"]
                else:
                    h.reset()
    return np.where(r["ok"], decisions, 0)


def score(rows, m, classes, method):
    starts = miss = false = 0
    delay = []
    minutes = 0
    y = []
    p = []
    people = []
    per_trial = []
    for r in rows:
        out = predict(r, m, method)
        active = False
        for a, c, ok in zip(out, r["y"], r["ok"]):
            if not ok or a in (1, 7):
                active = False
            if a == 2:
                false += int(not active and c == 1)
                active = True
        minutes += r["rest_min"]
        for c, on in r["segments"]:
            if c not in classes:
                continue
            starts += 1
            hit = np.flatnonzero((r["onset"] == on) & (out == c))
            if hit.size:
                delay.append(r["t"][hit[0]] - on)
            else:
                miss += 1
        keep = np.isin(r["y"], classes)
        target = r["y"][keep]
        pred = out[keep]
        per_trial.append(
            [int((target == pred).sum()), int(keep.sum()), int((pred == 0).sum())]
        )
        y.extend(target)
        p.extend(pred)
        people.extend([r["person"]] * len(target))
    y, p, people = map(np.array, (y, p, people))
    cm = confusion_matrix(y, p, labels=[0, *classes])[1:]
    by_person = []
    for s in np.unique(people):
        take = people == s
        by_person.append(
            float(
                f1_score(
                    y[take],
                    p[take],
                    labels=np.unique(y[take]),
                    average="macro",
                    zero_division=0,
                )
            )
        )
    return dict(
        subjects=len(by_person),
        files=len(rows),
        windows=len(y),
        macroF1=float(np.mean(by_person)),
        personF1=by_person,
        trial_correct_n_reject=per_trial,
        confusion_true_by_prediction_reject_first=cm,
        recall=[
            float(row[i + 1] / sum(row)) if sum(row) else None
            for i, row in enumerate(cm)
        ],
        rejected=int(sum(p == 0)),
        rest_starts=false,
        rest_min=minutes,
        starts_per_min=false / minutes if minutes else None,
        switch_p50_p95_ms=np.percentile(delay, [50, 95]) if delay else None,
        missed=miss,
        segments=starts,
    )


def evaluate(records, groups):
    parts = {k: [] for k in ["train", "dev", "test"]}
    stats = []
    t = time.perf_counter()
    read = 0
    for r in records:
        read += time.perf_counter() - t
        stats.append(r.stats())
        part = split(r)
        parts[part].append(extract(r))
        print(part, len(stats), flush=True)
        t = time.perf_counter()
    if len(stats) > 4 and (
        len(stats) != 72 or len({(x["person"], x["session"]) for x in stats}) != 72
    ):
        raise ValueError("incomplete archive")
    report = dict(
        stats=stats,
        read_s=read,
        without7=len(
            {r["person"] for r in stats}
            - {r["person"] for r in stats if 7 in r["labels"]}
        ),
    )
    for group in groups:
        m = train(parts["train"], group)
        t = time.perf_counter()
        report[str(group)] = {
            k: {
                method: score(part, m, group, method)
                for method in ["rms", "linear", "stable"]
            }
            for k, part in parts.items()
            if k != "train" and part
        }
        report[str(group)]["inference_scoring_s"] = time.perf_counter() - t
    return report


def run(folder, dest):
    folder = Path(folder)
    dest = Path(dest)
    dest.mkdir(parents=True, exist_ok=True)
    files = [
        folder / "uci.zip",
        *sorted(folder.glob("session*_participant1_gesture1[67]_trial1.*")),
    ]
    manifest = {
        f.name: [f.stat().st_size, hashlib.sha256(f.read_bytes()).hexdigest()]
        for f in files
    }
    if (
        manifest["uci.zip"][1]
        != "e82247b6478e5a1c5ad621c1f2cc1bb878547c51f01f4e6226abb2a4819ce4ee"
    ):
        raise ValueError("archive SHA256")
    dump(dest / "manifest.json", manifest)
    for key, records, groups in [
        ("UCI", uci(files[0]), [[1, 2], list(range(1, 8))]),
        ("GRAB", (grab(folder, s, g) for s in [1, 2] for g in [16, 17]), [[1, 2]]),
    ]:
        t = time.perf_counter()
        result = evaluate(records, groups)
        dump(
            dest / (key + ".json"),
            dict(sha=revision(), total_s=time.perf_counter() - t, **result),
        )


if __name__ == "__main__":
    run(*sys.argv[1:])
