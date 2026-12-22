"""Replay the published personal tangent model. Labels and time masks are score-only."""
import argparse
from pathlib import Path

import mne
import numpy as np
from threadpoolctl import threadpool_limits

from .contract import csv_write, fresh, lines, obj, write_json
from .experiment import FS, THRESHOLD, TRAIN, VAL, TEST, File, engine, fingerprint, old

APPROACH = {1: "S01_retrained", 2: "S02_history"}
ACTIVE = {"OPEN", "CLOSE"}


def verify(condition, issue):
    if not condition:
        raise ValueError(issue)


def decisions_stats(rows):
    positives = [r for r in rows if r["actual"] == "OPEN"]
    return dict(n=len(rows), raw=sum(r["actual"] == r["prediction"] for r in rows),
                correct=sum(r["actual"] == r["command"] for r in rows),
                open_n=len(positives), open_raw=sum(r["prediction"] == "OPEN" for r in positives),
                open=sum(r["command"] == "OPEN" for r in positives),
                mean_open_score=float(np.mean([r["score_OPEN"] for r in positives])),
                rejected=sum(r["command"] == "REJECT" for r in rows))


def inspect_rest(src, model, path, run):
    decoded = list(engine.decisions(src, model, None, 157, False, {}))
    log = []
    for idx, (cue, code) in enumerate(engine.events(path), 1):
        if code != 1542:
            continue
        for i, row in enumerate(decoded):
            sample = row["sample"]
            if not cue+256 < sample <= cue+1280:
                continue
            before = decoded[i-1]
            verify(i > 0 and sample-before["sample"] == 128 and
                   before["quality"] == row["quality"] == "ok", "bad rest window")
            active = row["command"] in ACTIVE
            count = 0
            for after in decoded[i:]:
                if after["quality"] != "ok" or after["command"] not in ACTIVE:
                    break
                count += 1
            log.append(dict(run=run, trial=f"{run:03}-{idx:03}", end=sample,
                            cue=cue, offset_s=(sample-cue)/FS,
                            seconds_before_cue=max(0, cue+1024-sample)/FS,
                            seconds_before_scored_span=(cue+1280-sample)/FS,
                            prev=before["command"], prev_score=before["score"],
                            prediction=row["prediction"], score=row["score"], command=row["command"],
                            entry=active and before["command"] not in ACTIVE,
                            active=active, consecutive_active_hops=count))
    return log


def inspect(root, s, published, out):
    paths = old.gdf.discover(root, s, "MI")
    audit = {r["run"]: r for r in obj(published/"audit.json") if r["subject"] == s}
    refs = {r["trial"]: r for r in lines(published/"trials.ndjson")
            if r["model"] == "tangent" and r["subject"] == s and
            r["group"] in (APPROACH[s], "validation")}
    prior = old.prior
    data, hashes = {}, set()
    for k in TRAIN+VAL+TEST:
        src = File(paths[k], s, k)
        verify(src.sha256 == audit[k]["sha256"] and src.sha256 not in hashes, "recording changed")
        hashes.add(src.sha256)
        data[k] = old.gdf.extract(old.gdf.EEG, src.data, FS, engine.events(paths[k]), k, {})
        verify(data[k].windows.shape == (18, 61, 1024), "window shape")
    model = prior.fit_model("tangent", data, TRAIN)
    expected = obj(published/"scores.json")[APPROACH[s]]
    verify(fingerprint(model, "tangent") == expected["history"]["tangent"]["weights"], "weights changed")
    rows = []
    for mode, runs in (("train", TRAIN), ("leave_run_out", TRAIN), ("val", VAL), ("test", TEST)):
        for k in runs:
            _, net, w = (prior.fit_model("tangent", data, tuple(j for j in TRAIN if j != k))
                         if mode == "leave_run_out" else model)
            X = prior.tangent_features(prior.covariances(data[k].windows), w)
            scores = net.predict_proba(X)
            for tr, probs in zip(data[k].trials, scores, strict=True):
                label, confidence = str(net.classes_[probs.argmax()]), float(probs.max())
                cmd = label if confidence >= THRESHOLD else "REJECT"
                if k in VAL+TEST:
                    ref = refs[tr.trial_id]
                    verify((ref["sample"], ref["source_sha256"], ref["actual"], ref["prediction"]) ==
                           (tr.sample+1280, audit[k]["sha256"], tr.action, label)
                           and abs(confidence-ref["score"]) < 1e-9, "unmatched prediction")
                    if k in TEST:
                        verify(cmd == ref["command"], "unmatched command")
                rows.append(dict(subject=s, mode=mode, run=k, trial=tr.trial_id, actual=tr.action,
                                 end=tr.sample+1280, prediction=label, score=confidence, command=cmd,
                                 **{"score_"+str(c): float(p) for c, p in zip(net.classes_, probs, strict=True)}))
    result = {name: decisions_stats([t for t in rows if t["mode"] == name])
              for name in ("train", "leave_run_out", "val", "test")}
    result["by_run"] = {k: decisions_stats([t for t in rows if t["run"] == k and t["mode"] != "train"])
                        for k in TRAIN+VAL+TEST}
    test = [t for t in rows if t["mode"] == "test"]
    result["open_relax"] = [dict(cut=cut, tp=sum(r["actual"] == "OPEN" for r in test
                                                       if r["prediction"] == "OPEN" and r["score"] >= cut),
                                 fp=sum(r["actual"] != "OPEN" for r in test
                                        if r["prediction"] == "OPEN" and r["score"] >= cut)) for cut in (.6, .5, 0)]
    logs = []
    for k in TEST:
        events = inspect_rest(File(paths[k], s, k), model, paths[k], k)
        legacy = expected["async_rest"][str(k)]
        verify(len(events) == 48 and sum(r["entry"] for r in events) == legacy["entries"]
               and sum(r["active"] for r in events) == legacy["active_windows"], "async mismatch")
        logs.extend(events)
    entries = [r for r in logs if r["entry"]]
    result["rest"] = dict(entries=len(entries), active=sum(r["active"] for r in logs),
                          from_reject=sum(r["prev"] == "REJECT" for r in entries),
                          before_cue=sum(r["seconds_before_cue"] > 0 for r in entries),
                          isolated=sum(r["consecutive_active_hops"] == 1 for r in entries),
                          trials_with_entry=len({r["trial"] for r in entries}))
    for filename, records in (("scores", rows), ("rest", logs)):
        csv_write(out/f"S{s:02}-{filename}.csv", list(records[0]), records)
    print(s, {k:v for k,v in result.items() if k != "by_run"}, flush=True)
    return result


def main():
    args = argparse.ArgumentParser(description=__doc__)
    for field in ("s1", "s2", "published", "out"):
        args.add_argument("--"+field, type=Path, required=True)
    a = args.parse_args()
    dest = fresh(a.out)
    with mne.use_log_level("ERROR"), threadpool_limits(1):
        write_json(dest/"diagnosis.json", {s: inspect(root, s, a.published, dest)
                                           for s, root in ((1, a.s1), (2, a.s2))})


if __name__ == "__main__":
    main()
