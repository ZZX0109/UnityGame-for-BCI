"""Independent checks on a completed demo. No re-training, sockets or firmware access."""
import argparse
import csv
import hashlib
import json
import math
from pathlib import Path
from itertools import pairwise


def data(file):
    return json.loads(file.read_text(encoding="utf-8-sig"))


def rows(file):
    with file.open(encoding="utf-8-sig") as f:
        return [json.loads(line) for line in f]


def digest(path):
    with path.open("rb") as stream:
        return hashlib.file_digest(stream,"sha256").hexdigest()


def expect(ok,message):
    if not ok:
        raise ValueError(message)


def verify(d,old=None,host=None,first=None):
    e=d/"eeg"
    run=data(d/"run.json")
    scores=data(e/"scores.json")
    report={"status":"PASS"}
    hist=[r for r in rows(e/"trials.ndjson") if r["group"]=="S02_history" and r["model"]=="tangent"]
    by_id={r["trial"]:r for r in hist}
    expect(len(by_id)==len(hist)==36,"duplicate or missing EEG trial")
    expect(run["status"]=="PASS" and not data(d/"summary.json")["real_fusion"],"unpaired run")
    q=data(e/"audit.json")
    expect(len({x["sha256"] for x in q})==len(q) and len(q) in (20,22),"source overlap")
    expect(all(r["hz"]==512 and r["epoch_shape"]==[18,61,1024] and len(r["names"])==61
               and len(set(r["units"]))==1 and r["window"]==[256,1280] for r in q),"montage or epoch")
    weights=data(e/"freeze.json")["models"]["tangent"]
    expect(weights==data(d/"lsl/model.json")["weights_sha256"],"weight mismatch")
    expect(all(x["command"]==by_id[x["trial"]]["command"] and
               x["source"]=="replay" and "actual" not in x for x in rows(d/"intent.ndjson")),"truth leak")
    expect(len(rows(d/"preview.ndjson"))==36 and all(
        x["mode"]=="E" and x["preview_only"] and x["target_id"] is None
        for x in rows(d/"preview.ndjson")),"E preview")
    deltas=[]
    for s in data(d/"lsl/summary.json"):
        stem=s["kind"]
        timing=rows(d/"lsl"/(stem+"-timing.ndjson"))
        expect(timing[0]["first"]==0 and timing[-1]["stop"]==s["total"],stem)
        expect(all(a["stop"]==b["first"] and a["sampleN_s"]<b["sample0_s"] for a,b in pairwise(timing)),stem)
        expect(all(t["sampleN_s"]<=t["received_s"]<=t["processed_s"] for t in timing),stem)
        expect(sum(t["valid"] for t in timing)==s["valid_samples"] and s["lost"]==0,stem)
        if s["origin"]=="sim":
            expect(s["pulses"]==[7,511,999],"pulse index")
            continue
        pred=rows(d/"lsl"/(stem+"-pred.ndjson"))
        expect(len(pred)==len({p["trial"] for p in pred})==18,stem)
        for p in pred:
            target=by_id[p["trial"]]
            expect(p["quality"]=="ok" and p["origin"]=="replay" and
                   target["source_sha256"]==s["sha256"] and
                   all(p[k]==target[k] for k in ("command","sample","prediction")),stem)
            deltas.append(abs(p["score"]-target["score"]))
    expect(len(deltas)==72 and max(deltas)<1e-9,"scores")
    report.update(files=len(q),unique_trials=len(hist),lsl_comparisons=len(deltas),max_delta=max(deltas))
    if first:
        items=["freeze.json","scores.json","trials.ndjson","comparison.csv","audit.json"]
        for item in items:
            expect(digest(e/item)==digest(first/item),"reproduction "+item)
        report["identical_experiment_files"]=items
    if old:
        check=data(old/"original-validation.json")
        for group,k in [("S01_retrained","S01"),("S02_history","S02")]:
            for model in ("tangent","fbcsp"):
                expect(check[k][model]==scores[group]["validation"][model],"R07/R08 "+group+model)
        baseline=data(old/"baseline/metrics.json")
        for group in ("S02_history","S01_held_out","S01_retrained"):
            rec=baseline[group]
            actual=scores[group]["history"]["tangent"]
            expect(rec["model"]["weights_sha256"]==actual["weights"],"wrong weights "+group)
            for old_name,new_name in [("cued","frozen"),("raw","raw")]:
                expect(all(actual[new_name][k]==v for k,v in rec[old_name].items()),"matrix "+group)
        seen=set()
        for r in (9,10):
            for p in rows(old/("original-R"+str(r))/"pred.jsonl"):
                target=by_id[p["trial"]]
                expect(p["trial"] not in seen and abs(p["score"]-target["score"])<1e-9 and
                       all(p[k]==target[k] for k in ("command","sample","prediction")),"legacy trial")
                seen.add(p["trial"])
        expect(len(seen)==36,"legacy count")
        report.update(legacy_trials=len(seen),validation_reports=4,matched_confusion_matrices=6)
    if host:
        meta=data(host/"manifest.json")
        expect(meta["batch_id"]==data(d/"summary.json")["input_batch"] and
               digest(host/"manifest.json")==data(d/"summary.json")["source_hash"],"wrong host")
        ev=rows(host/"events.ndjson")
        positions=rows(host/"motion.ndjson")
        with (d/"metrics.csv").open(encoding="utf8") as f:
            m={(r["trial"],r["metric"]):r["value"] for r in csv.DictReader(f) if
                r["session"]==meta["batch_id"]}
        checked=[]
        for t in meta["trials"]:
            side=t["hand"]
            key=t["trial"]
            times={r["name"]:r["t_us"] for r in ev if r["trial"]==key}
            if times.keys()>={"first_contact","reach_start"} and side in ("R","L"):
                a,b=times["reach_start"],times["first_contact"]
                pts=[r["p_m"] for r in positions if r["trial"]==key and r["hand"]==side and a<=r["t_us"]<=b]
                expect(pts and all(pts),"missing wrist")
                length=math.fsum(1000*math.sqrt(sum((x-y)**2 for x,y in zip(p,q))) for p,q in pairwise(pts))
                expect(abs(float(m[key,side+"_length_mm"])-length)<1e-7,"wrist")
                expect(float(m[key,"duration_s"])==(b-a)/1e6,"timing")
                if t["task"]=="Touch" and "Return" not in times:
                    expect(m[key,"return_s"]==m[key,side+"_return_length_mm"]=="","false return")
                checked.append(dict(trial=key,active_hand=side,first_segment_samples=len(pts),mm=length,
                                    seconds=(b-a)/1e6,outcome=t["outcome"]))
        report.update(host=meta["batch_id"],checked=checked)
    return report


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    p.add_argument("demo",type=Path)
    p.add_argument("--legacy",type=Path)
    p.add_argument("--input",type=Path)
    p.add_argument("--first",type=Path)
    p.add_argument("--out",type=Path,required=True)
    a=p.parse_args()
    report=verify(a.demo,a.legacy,a.input,a.first)
    with a.out.open("x",encoding="utf8") as output:
        json.dump(report,output,indent=2)
    print(json.dumps(report))
