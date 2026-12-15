"""Build a self-contained Chinese M3c review page from one verified Lee S2 score split."""
import argparse
import json
import math
from pathlib import Path
import sys

sys.path.insert(0, str(Path(__file__).resolve().parent))
import uhd_score as uhd
import uhd_trace


OUTPUTS = {"pilot": "pilot.html", "development": "development.html", "test": "index.html"}
TEMPLATE = Path(__file__).with_name("uhd_view.html")
TOKEN = "__M3C_DATA__"


def read_json(path):
    def reject(value):
        raise ValueError(f"Non-finite value in {path.name}: {value}")
    return json.loads(path.read_text(encoding="utf-8-sig"), object_pairs_hook=uhd.unique_object,
                      parse_constant=reject)


def canonical(obj):
    return json.dumps(obj, ensure_ascii=False, sort_keys=True, separators=(",", ":"), allow_nan=False)


def probability(value):
    return type(value) in (int, float) and math.isfinite(value) and 0 <= value <= 1


def mi_summary(root, group=1):
    """Optional separate OpenNeuro summary. Check arithmetic without claiming an MI rescore."""
    if group not in (1, 2, 3):
        raise ValueError("Unexpected MI group")
    confirm = group == 3
    path = root/"Scalp"/("confirmation" if confirm else f"group{group}/test")/"scores.json"
    if not path.is_file():
        return None
    info = read_json(path)
    subjects = info["subjects"]
    expected = tuple(f"sub-{i:02}" for i in range(4*group+1, 21 if confirm else 4*group+5))
    if (not isinstance(subjects, list) or not subjects or not all(s in expected for s in subjects)
            or len(set(subjects)) != len(subjects)):
        raise ValueError(f"Invalid OpenNeuro group {group} subjects")
    selected = info["selected"]
    baseline = "broadband" if confirm else info["baseline"]
    if (not isinstance(selected, str) or not selected or
            (confirm and (selected != "spatial" or set(info["excluded"]) != set(expected)-set(subjects)))
            or (not confirm and baseline != "relative_bands")):
        raise ValueError("Unknown OpenNeuro analysis")
    methods = {}
    for name in dict.fromkeys((selected, baseline, "precue")):
        row = info["methods"][name]
        n, correct = row["n"], row["correct"]
        hits = row["hits_per_subject"]
        if (type(n) is not int or n != 75*len(subjects) or type(correct) is not int
                or not isinstance(hits, list) or len(hits) != len(subjects)
                or not all(type(x) is int and 0 <= x <= 75 for x in hits) or sum(hits) != correct
                or not probability(row["accuracy"]) or abs(row["accuracy"] - correct/n) > 1e-12
                or not probability(row["p_greater"])):
            raise ValueError("Inconsistent OpenNeuro counts")
        methods[name] = {k: row[k] for k in ("n", "correct", "accuracy", "p_greater", "hits_per_subject")}
    return dict(subjects=subjects, selected=selected, baseline=baseline, methods=methods)


def traces(root, split, trials):
    """Only display the executed model. Bind each measured trace to a verified playback."""
    folder = root/("Unity-"+split)
    if not (folder/"isolation.json").exists():
        return None
    result = uhd_trace.evaluate(root, split)
    times = {p["trial_id"]: p["stop_sample_exclusive"]/600 for p in trials}
    samples = {k: [] for k in times}
    for run in result["runs"]:
        path = folder/("LeeUHD-"+run)/"control_trace.jsonl"
        with path.open(encoding="utf8") as f:
            for line in f:
                event = json.loads(line)
                if not event["seq"] or event["kind"] not in ("applied", "sample"):
                    continue
                key = event["trial_id"]
                ms = round((event["playback_s"] - times[key])*1000)
                if not 0 <= ms < 2000 or samples[key] and ms <= samples[key][-1][0]:
                    raise ValueError("Invalid Unity step timing")
                values = event["applied20"]
                samples[key].append([ms, *(round(sum(values[i:i+3])/3, 5) for i in range(0, 20, 4))])
    if any(not v for v in samples.values()):
        raise ValueError("Missing Unity samples")
    return samples


def payload(root, split):
    if split not in OUTPUTS:
        raise ValueError("Expected pilot, development or test")
    directory = root/"UHD"/split
    scores, _ = uhd.evaluate(root/"UHD", split)
    if canonical(read_json(directory/"scores.json")) != canonical(scores):
        raise ValueError("Saved Lee scores differ from independent recomputation")
    trials = []
    predictions, phash = uhd.read_rows(directory/"predictions.jsonl", uhd.RUNS[split], True)
    references, rhash = uhd.read_rows(directory/"reference.jsonl", uhd.RUNS[split], False)
    if scores["input_sha256"] != {"predictions.jsonl": phash, "reference.jsonl": rhash}:
        raise ValueError("Inputs changed during rendering")
    for p, r in zip(predictions, references, strict=True):
        if any(p[k] != r[k] for k in uhd.CLOCK):
            raise ValueError("Mismatched reference")
        trials.append(dict(p, cue=r["cue"]))
    return dict(split=split, trials=trials, scores=scores, mi=mi_summary(root), mi2=mi_summary(root, 2),
                mi3=mi_summary(root, 3), traces=traces(root, split, trials))


def build(root, split):
    data = payload(Path(root), split)
    template = TEMPLATE.read_text(encoding="utf-8")
    if template.count(TOKEN) != 1:
        raise ValueError("Invalid report template")
    encoded = canonical(data).replace("&", r"\u0026").replace("<", r"\u003c").replace(">", r"\u003e")
    target = Path(root) / OUTPUTS[split]
    target.write_text(template.replace(TOKEN, encoded), encoding="utf-8")
    return target


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, required=True)
    parser.add_argument("--split", choices=OUTPUTS, default="test")
    args = parser.parse_args()
    print(build(args.root, args.split))


if __name__ == "__main__":
    main()
