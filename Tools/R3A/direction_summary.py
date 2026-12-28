"""Check the historical joins, then produce an offline viewer without any EEG samples."""
import argparse
import csv
import json
from pathlib import Path

from .contract import obj, sha, write_json, fresh, csv_write
from .diagnose import verify


def read(folder,name):
    with (folder/(name+".csv")).open(encoding="utf-8-sig",newline="") as stream:
        return list(csv.DictReader(stream))


def audit(first, last, prior):
    for folder,field in ((first,"csv_sha256"),(last,"hashes")):
        for f,h in obj(folder/"audit.json")[field].items():
            verify(sha(folder/f)==h, "changed evidence")
    for name in ("trials","segments"):
        old = read(first,name)
        for r in old:
            if r["model"] == "candidate":
                r["model"] = "personal"
        new = read(last,name)
        def index(rows):
            return {(r["subject"],r["trial"],r["model"]):r for r in rows}
        a,b = index(old),index(new)
        verify(len(a)==len(old) and len(b)==len(new) and all(b[k]==v for k,v in a.items()),
               "earlier comparison changed")
        if prior:
            for s in (1,2,4):
                subject = obj(prior/f"S{s:02}.json")
                for model, label in (("original","baseline"),("previous","selected")):
                    if name == "trials":
                        key = subject[label].split("_")[0]
                        rows = read(prior,f"S{s:02}-cued")
                        matched = [r for r in rows if r["model"]==key]
                        fields = ("sample","command","actual")
                    else:
                        key = subject["stream_"+label]
                        rows = read(prior,f"S{s:02}-stream")
                        matched = [r for r in rows if r["model"]+"_"+r["confirmations"]==key]
                        fields = ("commands","starts","actual")
                    verify(len(matched)==36 and all(all(r[f]==b[str(s),r["trial"],model][f] for f in fields)
                                                   for r in matched),"historical replay changed")


def aggregate(rows, subjects, model, fields):
    subset = [r for r in rows if int(r["subject"]) in subjects and r["model"]==model]
    verify(len(subset)==len(subjects), "missing result")
    return {f:sum(int(r[f]) for r in subset) for f in fields}


CUE = "correct open_tp close_tp cross direct rejected rest_active raw_correct".split()
TRACE = "entries rest_hops rest_trials_active OPEN_hit CLOSE_hit correct_start opposite correct_hops".split()


def summarize(first, last, out, prior=None):
    audit(first,last,prior)
    cues, traces = read(last,"cue"),read(last,"trace")
    groups = {"history":[1,2,4], "initial":[1,2,3,4], "extra":[5,6,7,8], "validation":list(range(1,9)),
              "unseen":[9,10,11,12],"total":list(range(1,13))}
    groups.update({f"S{s:02}":[s] for s in range(1,13)})
    result = {}
    for group, ids in groups.items():
        result[group] = dict(n=len(ids),
            cue={name:aggregate(cues,ids,name,CUE) for name in dict.fromkeys(r["model"] for r in cues)},
            trace={name:aggregate(traces,ids,name,TRACE) for name in dict.fromkeys(r["model"] for r in traces)})
    write_json(out/"summary.json", result)
    for table in ("cue","trace"):
        entries = [dict(group=group,subjects=d["n"],model=k,**v)
                   for group,d in result.items() for k,v in d[table].items()]
        csv_write(out/(table+"-summary.csv"),list(entries[0]),entries)
    for name in ("trials","segments"):
        source = read(last,name)
        rows = []
        for r in source:
            if r["model"] in ("original","previous","personal","pooled"):
                rows.append(r)
        csv_write(out/(name+".csv"),list(rows[0]),rows)
    body = json.dumps(result,ensure_ascii=False,allow_nan=False).replace("<","\\u003c")
    view = Path(__file__).with_name("direction_view.html").read_text(encoding="utf8")
    (out/"index.html").write_text(view.replace("/*PAYLOAD*/",body),encoding="utf8")


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for name in ("first","last","out","prior"):
        p.add_argument("--"+name,type=Path,required=name!="prior")
    a=p.parse_args()
    summarize(a.first,a.last,fresh(a.out),a.prior)
