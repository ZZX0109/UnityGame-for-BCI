"""Offline UCI action classification. No labels or recordings exported with results."""

import sys
from pathlib import Path
import numpy as np
from sklearn.neural_network import MLPClassifier
from sklearn.preprocessing import StandardScaler
from sklearn.utils.class_weight import compute_sample_weight
from trial import ROOT, dump, revision
import temporal, study, emg

CUT = (0.32, 0.27, 1, 0.54)
LABELS = list(range(1, 8))


class Decoder:
    def __init__(self, z, networks):
        self.z = z
        self.w = np.concatenate([m.coefs_[0] for m in networks], axis=1)
        self.b = np.concatenate([m.intercepts_[0] for m in networks])
        self.head = np.concatenate([m.coefs_[1] for m in networks]) / len(networks)
        self.bias = np.mean([m.intercepts_[1] for m in networks], axis=0)

    def logits(self, x):
        return (
            np.maximum(0, self.z.transform(x) @ self.w + self.b) @ self.head + self.bias
        )

    def infer(self, x):
        logits = self.logits(x)
        pred = logits.argmax(1) + 1
        return pred, 1 / np.exp(logits - logits.max(1, keepdims=True)).sum(1)

    def write(self, writer):
        writer.writerow(["r61.local.relu", len(self.b)])
        writer.writerow(self.z.mean_)
        writer.writerow(self.z.scale_)
        for layer, bias in [(self.w, self.b), (self.head, self.bias)]:
            for w, b in zip(layer.T, bias):
                writer.writerow([*w, b])
        writer.writerow(CUT)


def train(rows):
    if len(rows) != 48 or {(r["person"], r["session"]) for r in rows} != {
        (p, s) for p in range(1, 25) for s in (1, 2)
    }:
        raise ValueError("training split")
    masks = [r["train"] & r["ok"] & np.isin(r["y"], LABELS) for r in rows]
    x = np.concatenate([r["x"][mask] for r, mask in zip(rows, masks)])
    y = np.concatenate([r["y"][mask] for r, mask in zip(rows, masks)])
    z = StandardScaler().fit(x)
    u = z.transform(x)
    balanced = np.sqrt(compute_sample_weight("balanced", y))
    models = []
    for seed, wt in [(61, None), (62, balanced)]:
        net = MLPClassifier(
            hidden_layer_sizes=(48,), random_state=seed, max_iter=1, batch_size=256
        )
        for _ in range(48):
            net.partial_fit(u, y, classes=LABELS, sample_weight=wt)
        models.append(net)
    return {
        k: Decoder(z, grp)
        for k, grp in zip(
            ("raw", "balanced", "mean"), ([models[0]], [models[1]], models)
        )
    }


def classify(row, model):
    return temporal.gate(row, model, *CUT)


def select(rows):
    if set(r["person"] for r in rows) != set(range(1, 31)) or len(rows) != 60:
        raise ValueError("development split")
    nets = train([r for r in rows if r["person"] <= 24])
    dev = [r for r in rows if r["person"] > 24]
    scores = {}
    for name, net in nets.items():
        q = study.score(dev, net, LABELS, classify)
        scores[name] = {
            k: q[k]
            for k in (
                "macroF1",
                "missed",
                "rest_starts",
                "rejected",
                "switch_p50_p95_ms",
            )
        }
        scores[name]["utility"] = (
            q["macroF1"]
            - 0.006 * q["missed"]
            - 0.05 * q["rest_starts"]
            - 0.00002 * q["switch_p50_p95_ms"][1]
            - 0.03 * q["rejected"] / q["windows"]
        )
    best = max(scores, key=lambda name: scores[name]["utility"])
    return best, nets[best], scores


def run(folder, out, mode):
    out = Path(out).resolve()
    if out.is_relative_to(ROOT):
        raise ValueError("outside repository")
    records = list(emg.uci(Path(folder) / "uci.zip"))
    name, model, dev = select([study.extract(r) for r in records if r.person <= 30])
    result = dict(sha=revision(), split=mode, dev=dev, selected=name, thresholds=CUT)
    if mode == "regression":
        test = [study.extract(r) for r in records if r.person > 30]
        if len(test) != 12 or len({(r["person"], r["session"]) for r in test}) != 12:
            raise ValueError("test split")
        result["test"] = temporal.stats(test, model, LABELS, classify)
    elif mode != "dev":
        raise ValueError(mode)
    dump(out, result)
    print(name, dev[name])


if __name__ == "__main__":
    run(*sys.argv[1:])
