"""Offline evaluation of frozen decisions. Neither trains a model nor sends commands."""
import argparse
from collections import Counter
from hashlib import sha256
import json
from math import isfinite, log2
from pathlib import Path


def require(test, msg="invalid evaluation"):
    if not test:
        raise ValueError(msg)


def score(labels, truth, predictions, seconds=None, symmetric=False):
    """Rows are targets, last column is abstention. Reject is never a true class."""
    require(len(truth) == len(predictions) and len(set(labels)) == len(labels) >= 2)
    require(all(isinstance(x, str) and x for x in labels))
    require(type(symmetric) is bool)
    require(seconds is None or type(seconds) in (int, float) and isfinite(seconds) and seconds >= 0)
    matrix = {x: Counter() for x in labels}
    for x, y in zip(truth, predictions):
        require(x in matrix and (y in matrix or y is None))
        matrix[x][y] += 1
    classes = {}
    for x, row in matrix.items():
        support = sum(row.values())
        predicted = sum(r[x] for r in matrix.values())
        classes[x] = dict(support=support, predicted=predicted, correct=row[x],
                          f1=2*row[x]/(support+predicted) if support else None)
    n = len(truth)
    hits = sum(row[x] for x, row in matrix.items())
    usable = n - sum(row[None] for row in matrix.values())
    acc = hits/n if n else None
    k = len(labels)
    itr = None
    # Wolpaw's symmetric channel model does not represent a reject state.
    if (symmetric and seconds and n and usable == n and acc >= 1/k
            and len({v["support"] for v in classes.values()}) == 1):
        term = (1-acc)*log2((1-acc)/(k-1)) if acc < 1 else 0
        itr = max(0, log2(k) + acc*log2(acc) + term)*60*n/seconds
    return dict(n=n, correct=hits, rejected=n-usable, coverage=usable/n if n else None,
                accuracy_all=acc, accuracy_accepted=hits/usable if usable else None,
                labels=labels, columns=[*labels, None], classes=classes,
                matrix=[[matrix[x][y] for y in [*labels, None]] for x in labels],
                elapsed_s=seconds, assume_symmetric=symmetric, bits_min=itr)


def review(doc):
    require(doc["schema"] == "motor-eval/1")
    source = doc["source"]
    expected = {"sim32": (32, 250), "history61": (61, 512)}
    require(source in expected and (doc["channels"], doc["hz"]) == expected[source], "wrong domain")
    mode = doc["mode"]
    require(mode in ("demo", "cued", "async") and (mode != "demo" or source == "sim32"))
    parts = doc["splits"]
    require(set(parts) == {"train", "select", "test"} and parts["train"] and parts["test"])
    ids = [v for p in parts.values() for v in p]
    require(all(isinstance(p, list) for p in parts.values()) and
            all(isinstance(v, str) and v.strip() == v and v for v in ids)
            and len(set(ids)) == len(ids), "split overlap or missing IDs")
    def by_id(rows, field):
        index = {}
        for row in rows:
            require(set(row) == {"recording", "window", field}, "only one role per stream")
            key = row["recording"], row["window"]
            require(key[0] in parts["test"] and type(key[1]) is int and key[1] >= 0 and key not in index)
            index[key] = row[field]
        return index
    predictions = by_id(doc["decisions"], "decision")
    labels = by_id(doc["references"], "target")
    require(predictions.keys() == labels.keys() and {k[0] for k in labels} == set(parts["test"]),
            "incomplete pairing")
    keys = sorted(labels)
    truth = [labels[k] for k in keys]
    pred = [predictions[k] for k in keys]
    names = ["REST", "OPEN", "CLOSE"]
    require(not doc.get("assume_symmetric", False) or mode == "cued")
    metrics = score(names, truth, pred, doc.get("elapsed_s"), doc.get("assume_symmetric", False))
    return dict(source=source, mode=mode, splits=parts, channels=doc["channels"], hz=doc["hz"],
                metrics=metrics, idle_windows=truth.count("REST"),
                false_active_windows=sum(t == "REST" and p in ("OPEN", "CLOSE") for t,p in zip(truth,pred)))


def legacy(folder):
    """Use the project's existing strict PhysioNet key and file validation."""
    import sys
    sys.path.insert(0, str(Path(__file__).resolve().parents[1]/"EEGHand"))
    from legacy_score import _load, INTENTS, check_keys
    results, digests = {}, {}
    for who in ("S001", "S002", "S003"):
        predictions = _load(folder, who, "prediction", digests)
        truth = _load(folder, who, "labels", digests)
        check_keys(predictions, truth)
        keys = sorted(truth)
        results[who] = score(list(INTENTS), [truth[k]["intent"] for k in keys],
                             [predictions[k]["intent"] for k in keys])
    return dict(source="PhysioNet-M0", mode="cued", subjects=results, sha256=digests,
                splits=dict(train=["04","06"], select=["08","10"], test=["12","14"]))


def demo():
    rows = [("REST","OPEN"), ("OPEN","OPEN"), ("CLOSE",None)]
    return dict(schema="motor-eval/1", source="sim32", channels=32, hz=250, mode="demo",
                splits=dict(train=["seed1000"], select=[], test=["seed42"]),
                decisions=[dict(recording="seed42", window=i, decision=y) for i,(_,y) in enumerate(rows)],
                references=[dict(recording="seed42", window=i, target=x) for i,(x,_) in enumerate(rows)])


def main():
    cli = argparse.ArgumentParser(description=__doc__)
    choice = cli.add_mutually_exclusive_group(required=True)
    choice.add_argument("--legacy", type=Path, help="Assets/StreamingAssets/Replays/eeg")
    choice.add_argument("--input", type=Path, nargs="+")
    choice.add_argument("--demo", action="store_true")
    cli.add_argument("--out", type=Path, required=True)
    args = cli.parse_args()
    if args.legacy:
        reports = [legacy(args.legacy)]
    elif args.demo:
        reports = [review(demo())]
    else:
        reports = []
        for path in args.input:
            raw = path.read_bytes()
            reports.append(dict(review(json.loads(raw)), sha256=sha256(raw).hexdigest()))
    with args.out.open("x", encoding="utf-8") as f:
        json.dump(dict(schema="motor-rescore/1", reports=reports), f, allow_nan=False, indent=2)


if __name__ == "__main__":
    main()
