"""Freeze on R01–08 in one process. A second command compares R09–10 with the original."""
import argparse
from pathlib import Path

import mne
import numpy as np
from threadpoolctl import threadpool_limits

from . import personal as p
from .contract import csv_write, fresh, obj, sha, write_json, lines
from .diagnose import APPROACH, verify
from .experiment import TRAIN, VAL, TEST, THRESHOLD


def signatures():
    return {file.name: sha(file) for file in (Path(__file__), Path(p.__file__))}


def runs(root, subject, split, models, seen):
    packets = []
    for k in split:
        r = p.read_run(root, subject, k)
        verify(r.digest not in seen, "duplicate run")
        seen.add(r.digest)
        grid = np.arange(p.WINDOW, r.fast.shape[1]+1, p.HOP)
        # Decode the whole trace without a cue schedule before indexing reference intervals.
        continuous = p.batches(r, models, grid)
        single = p.batches(r, models, r.ends)
        packets.append((r.trials, single, grid, continuous, r.digest))
    return packets


def classification(packets, family, cut):
    return [dict(row, source_sha256=src) for trials, single, _, _, src in packets
            for row in p.cued(single[family], trials, cut)]


def motion(packets, family, count):
    return [dict(row, source_sha256=src) for trials, _, grid, scores, src in packets
            for row in p.score_stream(p.stream(grid, scores[family], count, THRESHOLD), trials)]


def cue_rank(stats):
    # Same 0.60 for all main arms. One extra cost for emitting motion on REST.
    return stats["correct"]-stats["rest_active"], stats["open_tp"], -stats["open_fp"]


def eligible(s, base):
    # Protect sensitivity, explicit starts, sustained correct evidence and wrong-hand-class rate.
    return (4*s["hits"] >= 3*base["hits"] and 3*s["correct_start"] >= 2*base["correct_start"]
            and 3*s["correct_hops"] >= 2*base["correct_hops"] and s["hits"] > 0
            and s["opposite"] <= base["opposite"] and s["rest_hops"] <= base["rest_hops"]
            and s["entries"] <= base["entries"])


def choose(packets):
    cued = {f: p.score_cued(classification(packets, f, THRESHOLD)) for f in p.FAMILIES}
    family = max(cued, key=lambda name: cue_rank(cued[name]))
    streams = []
    for name, count in [("tangent", 1)]+[(f, n) for f in p.STREAM_FAMILIES for n in (2, 3)]:
        stats = p.stream_stats(motion(packets, name, count))
        streams.append(dict(family=name, count=count, **stats))
    options = [s for s in streams if eligible(s, streams[0])]
    best = min(options or streams[:1], key=lambda s: (8*s["entries"]+s["rest_hops"],
                                                       -s["hits"], -s["correct_start"], s["count"]))
    return dict(cued=family, stream=best["family"], count=best["count"],
                validation_cue=cued, validation_trace=streams)


def calibration(root, subject):
    train = {k: p.read_run(root, subject, k) for k in TRAIN}
    ids = {str(k): r.digest for k, r in train.items()}
    models = p.fit(train)
    del train
    packets = runs(root, subject, VAL, models, set(ids.values()))
    ids.update({str(k): packet[-1] for k, packet in zip(VAL, packets, strict=True)})
    plan = dict(subject=subject, files=ids, weights=p.identities(models), **choose(packets))
    return models, plan


def compare(root, subject, plan, published, out):
    models, repeated = calibration(root, subject)
    verify(plan == repeated, "calibration or validation changed since freeze")
    packets = runs(root, subject, TEST, models, set(plan["files"].values()))
    rows, logs, scores, rates = [], [], {}, {}
    for f in p.FAMILIES:
        for threshold in (0., .5, THRESHOLD):
            key = f+"_"+format(threshold, ".2f")
            decisions = classification(packets, f, threshold)
            scores[key] = p.score_cued(decisions)
            if threshold == THRESHOLD:
                rows.extend(dict(model=f, **r) for r in decisions)
    baseline = "tangent_0.60"
    chosen = plan["cued"]+"_0.60"
    pairs = [(a, b) for a, b in zip(classification(packets, "tangent", THRESHOLD),
                                     classification(packets, plan["cued"], THRESHOLD), strict=True)]
    paired = {"gained": [], "lost": [], "unchanged_correct": [], "unchanged_error": []}
    for a, b in pairs:
        verify(all(a[k] == b[k] for k in ("trial", "sample", "actual", "source_sha256")), "unpaired")
        hit = a["command"] == a["actual"]
        better = b["command"] == b["actual"]
        code = ("unchanged_correct" if hit else "unchanged_error") if hit == better else (
            "gained" if better else "lost")
        paired[code].append(a["trial"])
    for name, count in dict.fromkeys([("tangent", 1), ("tangent", 2), ("tangent", 3),
                                      (plan["stream"], 1), (plan["stream"], plan["count"])]):
        key = f"{name}_{count}"
        events = motion(packets, name, count)
        rates[key] = p.stream_stats(events)
        logs.extend(dict(model=name, confirmations=count, **event) for event in events)
    if subject in APPROACH:
        history = obj(published/"scores.json")[APPROACH[subject]]
        refs = [r for r in lines(published/"trials.ndjson")
                if r["group"] == APPROACH[subject] and r["model"] == "tangent"]
        verify(plan["weights"]["tangent"] == history["history"]["tangent"]["weights"],
               "training weights changed")
        previous = {str(r["run"]): r["sha256"] for r in obj(published/"audit.json")
                    if r["subject"] == subject}
        verify(all(previous[k] == h for k, h in plan["files"].items()), "training input changed")
        for (a, _), ref in zip(pairs, refs, strict=True):
            verify(all(a[k] == ref[k] for k in ("trial", "actual", "prediction", "command",
                                                "sample", "source_sha256"))
                   and abs(a["score"]-ref["score"]) < 1e-9, "published trial changed")
        for name, key in (("entries", "entries"), ("active_windows", "rest_hops")):
            verify(sum(r[name] for r in history["async_rest"].values()) == rates["tangent_1"][key],
                   "published stream changed")
    summary = dict(subject=subject, baseline=baseline, selected=chosen, stream_baseline="tangent_1",
                   stream_selected=f"{plan['stream']}_{plan['count']}", paired=paired,
                   classification=scores, monitoring=rates, origin="replay", measurement="historical MI",
                   matched_to_publication=subject in APPROACH)
    for label, records in (("cued", rows), ("stream", logs)):
        csv_write(out/f"S{subject:02}-{label}.csv", list(records[0]), records)
    write_json(out/f"S{subject:02}.json", summary)
    print("S", subject, chosen, scores[chosen]["matrix"], summary["stream_selected"],
          rates[summary["stream_selected"]], flush=True)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("stage", choices=("freeze", "compare"))
    for arg in ("s1", "s2", "s4", "out", "plan", "published"):
        parser.add_argument("--"+arg, type=Path, required=arg not in ("s4", "plan", "published"))
    a = parser.parse_args()
    subjects = [(1, a.s1), (2, a.s2)]+([(4, a.s4)] if a.s4 else [])
    out = fresh(a.out)
    with mne.use_log_level("ERROR"), threadpool_limits(1):
        if a.stage == "freeze":
            plans = {}
            for subject, root in subjects:
                _, plan = calibration(root, subject)
                plans[str(subject)] = plan
                print("S", subject, plan["cued"], plan["stream"], plan["count"], flush=True)
            write_json(out/"plan.json", dict(train=list(TRAIN), validation=list(VAL), threshold=THRESHOLD,
                                               plans=plans, sources=signatures()))
        else:
            if not (a.plan and a.published):
                parser.error("compare requires --plan and --published")
            settings = obj(a.plan)
            verify(settings["sources"] == signatures() and settings["threshold"] == THRESHOLD
                   and settings["train"] == list(TRAIN) and settings["validation"] == list(VAL)
                   and set(settings["plans"]) == {str(s) for s, _ in subjects}, "changed protocol")
            write_json(out/"inputs.json", dict(plan_sha256=sha(a.plan), prior=sha(a.published/"trials.ndjson")))
            for subject, root in subjects:
                compare(root, subject, settings["plans"][str(subject)], a.published, out)


if __name__ == "__main__":
    main()
