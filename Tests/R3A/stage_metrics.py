"""Measure preview behavior on controlled inputs and optional CPU costs on Ofner S02."""
import argparse
from pathlib import Path
from statistics import median
from time import perf_counter_ns
import math
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[2]))
from Tools.R3A.contract import csv_write, fresh, write_json
from Tools.R3A.examples import demo
from Tools.R3A.fusion import run


def scenarios():
    yield "normal", demo()
    yield "switch", demo(fault="switch")
    yield "no_wrist", demo(fault="missing")
    away = demo()
    next(r for r in away if r["stream"] == "wrist" and r["t_us"] == 750000)["p_m"] = [-1, 0, 0]
    yield "moving_away", away
    yield "watch", [r for r in demo() if r["kind"] != "intent"]
    yield "blink", [r for r in demo() if r["kind"] != "gaze" or r["t_us"] < 780000]
    yield "no_eye", [r for r in demo() if r["kind"] != "gaze"]
    yield "bad_clock", [dict(r, clock="other") if r["kind"] == "gaze" else r for r in demo()]


def contrast():
    # Expected counts, not ground-truth successes. No trial label participates in inference.
    expected = {"normal": (1, 1, 1, 1), "switch": (1, 0, 0, 0),
                "no_wrist": (1, 1, 1, 0), "moving_away": (1, 1, 1, 0),
                "watch": (0, 1, 0, 0), "blink": (1, 0, 0, 0),
                "no_eye": (1, 0, 0, 0), "bad_clock": (1, 1, 0, 0)}
    rows = []
    for case, inputs in scenarios():
        for mode, count in zip(("E", "G", "EG", "EGH"), expected[case], strict=True):
            decisions = run(inputs, mode)
            selected = [d for d in decisions if d["state"] in ("requested", "selected", "confirmed")]
            if len(selected) != count or any(not d["preview_only"] for d in decisions):
                raise ValueError((case, mode, decisions))
            if selected:
                hit = selected[0]
                if (hit["t_us"] != (780000 if mode == "E" else 800000)
                        or hit["target_id"] != (None if mode == "E" else "cupA")
                        or hit["command"] != ("SELECT" if mode == "G" else "CLOSE")):
                    raise ValueError((case, mode, hit))
            rows.append({"source": "sim", "case": case, "mode": mode, "outputs": len(selected),
                         "first_us": selected[0]["t_us"] if selected else None,
                         "reason": decisions[-1]["reason"] if decisions else "no_output"})
    return rows


def timing(source):
    from Tools.R3A.experiment import load, old, TRAIN, TEST, METHODS, fingerprint, mne, threadpool_limits
    from Tools.R3A.contract import sha

    seen, checks = set(), []
    report = {"origin": "replay", "subject": "S02", "unit": "ms", "threads": 1,
              "repeats": 5, "test_runs": list(TEST), "models": {}}
    with mne.use_log_level("ERROR"), threadpool_limits(1):
        start = perf_counter_ns()
        train = load(source, 2, TRAIN, seen, checks)
        loaded = perf_counter_ns()
        models = old.fit(train)
        fitted = perf_counter_ns()
        test = load(source, 2, TEST, seen, checks)
        ready = perf_counter_ns()
        report.update(train_load_ms=(loaded-start)/1e6, all_legacy_fit_ms=(fitted-loaded)/1e6,
                      test_load_ms=(ready-fitted)/1e6, loader_sha256=sha(Path(old.__file__)))
        for name in METHODS:
            cost = []
            deltas = []
            for k in TEST:
                batch, bands, features, _ = test[k]
                batch_out = old.predict(name, models[name], batch.windows, bands, features)
                for i, (cls, score) in enumerate(batch_out):
                    x = batch.windows[i:i+1]
                    bank = [b[i:i+1] for b in bands]
                    # Feature extraction/classification only, once warmed per window.
                    for rep in range(6):
                        start = perf_counter_ns()
                        prediction = old.predict(name, models[name], x, bank, {})
                        end = perf_counter_ns()
                        label, confidence = prediction[0]
                        if label != cls or not abs(score-confidence) < 1e-9:
                            raise ValueError((name, k, i, "batch_mismatch"))
                        if rep:
                            cost.append((end-start)/1e6)
                            deltas.append(abs(score-confidence))
            if len(cost) != 180:
                raise ValueError("timing_count")
            report["models"][name] = dict(n=len(cost), median_ms=median(cost),
                p95_ms=sorted(cost)[math.ceil(.95*len(cost))-1], max_delta=float(max(deltas)),
                weights_sha256=fingerprint(models[name], name))
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--s2", type=Path)
    args = parser.parse_args()
    out = fresh(args.out)
    rows = contrast()
    csv_write(out/"conditions.csv", list(rows[0]), rows)
    print("PASS", len(rows), "synthetic condition checks")
    if args.s2:
        stats = timing(args.s2)
        write_json(out/"timing.json", stats)
        print(stats)
