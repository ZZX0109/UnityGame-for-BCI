"""Build an offline report from paired decisions. Contains no raw EEG."""
import argparse
import csv
from pathlib import Path
from .contract import obj, sha, write_json, csv_write, fresh, lines


def load(path):
    with path.open(encoding="utf-8-sig", newline="") as stream:
        return list(csv.DictReader(stream))


def auc(rows):
    yes = [float(r["score_OPEN"]) for r in rows if r["actual"] == "OPEN"]
    no = [float(r["score_OPEN"]) for r in rows if r["actual"] != "OPEN"]
    return sum((x > y)+.5*(x == y) for x in yes for y in no)/(len(yes)*len(no))


def paired(records, left, right):
    def keyed(predicate):
        rows = [r for r in records if predicate(r)]
        index = {r["trial"]: r for r in rows}
        if len(index) != len(rows) or len(index) != 36:
            raise ValueError("expected 36 distinct trials")
        return index
    before, after = keyed(left), keyed(right)
    for key in before:
        old, new = before[key], after[key]
        if any(old.get(field) != new.get(field) for field in ("source_sha256","actual","sample")):
            raise ValueError("unpaired evidence")
        yield old, new


def state(row):
    return {k: row[k] for k in ("prediction", "score", "command", "OPEN")}


def trace(row):
    return {k: row[k] for k in ("commands", "starts", "active", "hit", "correct_start", "entries")}


def build(root, dest, published):
    plan = sha(root/"frozen/plan.json")
    replay = obj(root/"replay/replay.json")
    evidence = root/"comparison"
    inputs = obj(evidence/"inputs.json")
    if plan != replay["plan"] or plan != inputs["plan_sha256"] or sha(published/"trials.ndjson") != inputs["prior"]:
        raise ValueError("mismatched frozen plan")
    previous = lines(published/"trials.ndjson")
    cued, continuous, reports = [], [], []
    for f in sorted(evidence.glob("S??.json")):
        item = obj(f)
        stem = f.stem
        base, after = (item["classification"][item[k]] for k in ("baseline", "selected"))
        m0, m1 = (item["monitoring"][item[k]] for k in ("stream_baseline", "stream_selected"))
        model = item["selected"].split("_")[0]
        def mode(row):
            return row["model"]+"_"+row["confirmations"]
        for a, b in paired(load(evidence/(stem+"-cued.csv")), lambda r:r["model"] == "tangent",
                           lambda r:r["model"] == model):
            cued.append(dict(subject=stem, trial=a["trial"], actual=a["actual"], end=int(a["sample"]),
                              **{"old_"+k:v for k,v in state(a).items()}, **{"new_"+k:v for k,v in state(b).items()}))
        for a, b in paired(load(evidence/(stem+"-stream.csv")), lambda r:mode(r) == item["stream_baseline"],
                           lambda r:mode(r) == item["stream_selected"]):
            continuous.append(dict(subject=stem, trial=a["trial"], actual=a["actual"],
                                   **{"old_"+k:v for k,v in trace(a).items()},
                                   **{"new_"+k:v for k,v in trace(b).items()}))
        diagnostic = {}
        alternate = None
        if stem in ("S01", "S02"):
            group = {"S01": "S01_retrained", "S02": "S02_history"}[stem]
            check = [r for r in previous if r["group"] == group and r["model"] == "fbcsp"]
            current = {(r["trial"], r["end"], r["actual"]) for r in cued if r["subject"] == stem}
            pairs = {(r["trial"], r["sample"], r["actual"]) for r in check}
            if len(check) != 36 or pairs != current:
                raise ValueError("unaligned FBCSP")
            alternate = dict(correct=sum(r["actual"] == r["command"] for r in check),
                             opened=sum(r["actual"] == r["command"] == "OPEN" for r in check),
                             wrong=sum(r["actual"] != "OPEN" and r["command"] == "OPEN" for r in check))
            scores = load(root/("diagnosis/"+stem+"-scores.csv"))
            diagnostic = {k:auc([r for r in scores if r["mode"] == k])
                          for k in ("train","leave_run_out","val","test")}
        reports.append(dict(id=stem, cue=model, stream=item["stream_selected"], cued=[base,after],
                            continuous=[m0,m1], auc=diagnostic, fbcsp=alternate))
    csv_write(dest/"paired-cued.csv", list(cued[0]), cued)
    csv_write(dest/"paired-stream.csv", list(continuous[0]), continuous)
    payload = dict(plan=plan, replay=replay, subjects=reports, cued=cued, frames=continuous)
    write_json(dest/"summary.json", payload)
    html = Path(__file__).with_name("personal_view.html").read_text(encoding="utf8")
    body = (dest/"summary.json").read_text(encoding="utf8").replace("<", "\\u003c")
    (dest/"index.html").write_text(html.replace("/*PAYLOAD*/", body), encoding="utf8")
    print(len(reports), "historical subjects", len(cued), "paired trials")


if __name__ == "__main__":
    arg = argparse.ArgumentParser(description=__doc__)
    arg.add_argument("root", type=Path)
    arg.add_argument("--published", type=Path, required=True)
    arg.add_argument("--out", type=Path, required=True)
    args = arg.parse_args()
    build(args.root, fresh(args.out), args.published)
