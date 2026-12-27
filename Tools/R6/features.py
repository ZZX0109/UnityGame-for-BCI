"""Secondary, offline-only UCI ablation. Fit and rank on original train/dev people."""

import sys
from pathlib import Path
import numpy as np
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler
from sklearn.linear_model import LogisticRegression
import study, emg
from temporal import stats, gate
from trial import dump, revision, ROOT


def transform(x, arm):
    if arm == "raw":
        return x
    z = np.log(np.maximum(x, 1e-12))
    if arm == "log":
        return z
    mean = z.reshape(len(z), 3, 8).mean(2)
    if arm == "relative":
        return np.c_[z, z[:, :8] - mean[:, 0, None]]
    if arm == "ratio":
        return np.c_[z[:, :8], z[:, 16:] - z[:, :8], mean]
    if arm == "log_raw":
        return np.c_[z, x]
    raise ValueError(arm)


class Candidate:
    def __init__(self, rows, arm):
        self.arm = arm
        x = np.concatenate([r["x"][r["train"]] for r in rows])
        y = np.concatenate([r["y"][r["train"]] for r in rows])
        self.model = make_pipeline(
            StandardScaler(), LogisticRegression(max_iter=1000, class_weight="balanced")
        ).fit(transform(x[y > 0], arm), y[y > 0])

    def infer(self, x):
        p = self.model.predict_proba(transform(x, self.arm))
        return self.model.classes_[p.argmax(1)], p.max(1)


def run(folder, out):
    rows = [study.extract(r) for r in emg.uci(Path(folder) / "uci.zip")]
    train, dev, test = (
        [r for r in rows if a <= r["person"] <= b]
        for a, b in [(1, 24), (25, 30), (31, 36)]
    )
    if list(map(len, [train, dev, test])) != [48, 12, 12]:
        raise ValueError("incomplete archive")
    labels = list(range(1, 8))
    report = {}
    method = lambda r, m: gate(r, m, 0.32, 0.27, 1, 0.54)
    for name in ["raw", "log", "relative", "ratio", "log_raw"]:
        model = Candidate(train, name)
        s = study.score(dev, model, labels, method)
        report[name] = {
            k: s[k] for k in ("macroF1", "missed", "rest_starts", "rejected")
        }
    best = max(
        report,
        key=lambda a: (
            -report[a]["rest_starts"],
            -report[a]["missed"],
            report[a]["macroF1"],
        ),
    )
    dump(
        out,
        dict(
            sha=revision(),
            dev=report,
            chosen=best,
            test=stats(test, Candidate(train, best), labels, method),
        ),
    )


if __name__ == "__main__":
    run(*sys.argv[1:])
