"""Train-only electrode gain perturbations. Original features, gate and label policy."""

import sys
from pathlib import Path
import numpy as np
from sklearn.neural_network import MLPClassifier
from sklearn.preprocessing import StandardScaler
from intent_net import Decoder, CUT, LABELS, classify
import study, temporal, emg
from trial import ROOT, dump, revision


def models(rows):
    if len(rows) != 48 or {(r["person"], r["session"]) for r in rows} != {
        (p, s) for p in range(1, 25) for s in (1, 2)
    }:
        raise ValueError("split")
    masks = [r["train"] & r["ok"] & np.isin(r["y"], LABELS) for r in rows]
    x = np.vstack([r["x"][mask] for r, mask in zip(rows, masks)])
    y = np.concatenate([r["y"][mask] for r, mask in zip(rows, masks)])
    session = np.repeat(np.arange(len(rows)), [mask.sum() for mask in masks])
    z = StandardScaler().fit(x)
    for name, spread in [("raw", 0), ("jitter", 0.12), ("wide", 0.24)]:
        group = []
        for seed in (61, 71, 81):
            rng = np.random.default_rng(seed + 511)
            net = MLPClassifier(
                hidden_layer_sizes=(48,), random_state=seed, max_iter=1, batch_size=256
            )
            for epoch in range(48):
                # Hold the same channel gains across the three feature groups and
                # every window of a session. Never augment validation or test.
                gains = np.exp(rng.normal(0, spread, (len(rows), 8)) - 0.5 * spread**2)
                u = z.transform(x * np.tile(gains[session], (1, 3)))
                net.partial_fit(u, y, classes=LABELS)
            group.append(net)
            if seed == 61:
                yield name, Decoder(z, group)
        yield name + "3", Decoder(z, group)
    # Match both hidden widths understood by Causal.cs. No export for 144 units.
    for width in (48, 96):
        net = MLPClassifier(
            hidden_layer_sizes=(width,), random_state=61, max_iter=1, batch_size=256
        )
        u = z.transform(x)
        for epoch in range(72):
            net.partial_fit(u, y, classes=LABELS)
            if epoch + 1 in (24, 48, 72) and (width, epoch + 1) != (48, 48):
                yield f"relu{width}x{epoch+1}", Decoder(z, [net])


def select(rows, *, refine=False):
    if len(rows) != 60 or {(r["person"], r["session"]) for r in rows} != {
        (p, s) for p in range(1, 31) for s in (1, 2)
    }:
        raise ValueError("dev split")
    dev = [r for r in rows if r["person"] > 24]
    scores = {}
    nets = {}
    for name, m in models([r for r in rows if r["person"] <= 24]):
        q = study.score(dev, m, LABELS, classify)
        score = {
            k: q[k]
            for k in (
                "macroF1",
                "missed",
                "rest_starts",
                "rejected",
                "switch_p50_p95_ms",
            )
        }
        score["utility"] = (
            q["macroF1"]
            - 0.006 * q["missed"]
            - 0.05 * q["rest_starts"]
            - 0.00002 * q["switch_p50_p95_ms"][1]
            - 0.03 * q["rejected"] / q["windows"]
        )
        scores[name] = score
        nets[name] = m
        print(name, score, flush=True)
    choice = max(
        (
            k
            for k in scores
            if scores[k]["rest_starts"] <= scores["raw"]["rest_starts"]
            and scores[k]["missed"] <= scores["raw"]["missed"]
        ),
        key=lambda k: scores[k]["utility"],
    )
    return choice, (nets["raw"], nets[choice]) if refine else nets[choice], scores


def noncommand(old, new):
    # Preserve every old reject, rest, close, and open decision exactly.
    return np.where(np.isin(old, [3, 4, 5, 6]) & np.isin(new, [3, 4, 5, 6]), new, old)


def refine_only(row, pair):
    return noncommand(*(classify(row, m) for m in pair))


def run(folder, dest, split):
    path = Path(dest).resolve()
    if path.is_relative_to(ROOT) or path.exists():
        raise ValueError("new external file")
    records = list(emg.uci(Path(folder) / "uci.zip"))
    choice, m, scores = select(
        [study.extract(r) for r in records if r.person <= 30], refine=split == "refine"
    )
    result = dict(
        sha=revision(), cmd=sys.argv, dev=scores, selected=choice, thresholds=CUT
    )
    if split in ("regression", "refine"):
        test = [study.extract(r) for r in records if r.person > 30]
        if len(test) != 12 or {(r["person"], r["session"]) for r in test} != {
            (p, s) for p in range(31, 37) for s in (1, 2)
        }:
            raise ValueError("regression split")
        result["test"] = temporal.stats(
            test, m, LABELS, refine_only if split == "refine" else classify
        )
        if split == "refine":
            baseline = temporal.stats(test, m[0], LABELS, classify)
            result["baseline"] = baseline
            if any(
                result["test"][key] != baseline[key]
                for key in ("rest_starts", "rejected")
            ):
                raise ValueError("command mismatch")
    elif split != "dev":
        raise ValueError(split)
    dump(path, result)


if __name__ == "__main__":
    run(*sys.argv[1:])
