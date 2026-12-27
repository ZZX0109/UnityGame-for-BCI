"""Build a portable, de-identified trial table and descriptive release comparison."""
import argparse
from collections import Counter, defaultdict
import json
from pathlib import Path
import re
from statistics import median
from review import read, require, check_number, SOURCES, GRIP
from protocol import digest

STRATA = ("source", "rules", "hand", "mode", "assistance", "policy", "task")


def natural(v):
    require(type(v) is int and v >= 0)
    return v


def positive(v):
    require(check_number(v) >= 0)
    return v


def extract(doc):
    require(doc["schema"] == "grip-transfer/1" and doc["source"] in SOURCES)
    require(doc["rules"]["schema"] == "pour-transfer-rules/1")
    runs = set()
    for absent, group in [(False,doc["trials"]), (True,doc["missing"])]:
        for t in group:
            run = natural(t["run"])
            require(run not in runs, "重复试次")
            runs.add(run)
            require(re.fullmatch("[A-Za-z0-9._-]{1,100}", t["build"])
                    and t["build"].lower() not in ("unknown","none","na","-"))
            require(t["mode"] in ("assessment","practice") and natural(t["hand"]) <= 1)
            require(t["policy"] and t["policy"] in GRIP and t["task"] in
                    ("normal","early","negative","obstruction","gap","handoff","drag"))
            row = dict(source=doc["source"], rules=digest(doc["rules"]), build=t["build"],
                       run=run, hand=t["hand"], mode=t["mode"], task=t["task"],
                       policy=t["policy"], assistance="unknown")
            if absent:
                require(t["missing"] in ("absent","device","no_record","not_scheduled"))
                yield dict(row, missing=t["missing"])
                continue
            q = t["quality"]
            require(type(q["verified"]) is bool and type(t["complete"]) is bool)
            require(t["abort"] is None if t["complete"] else
                    isinstance(t["abort"], str) and bool(t["abort"]))
            require(t["assistance"] in ("independent","assisted","mixed"))
            require(re.fullmatch("[a-f0-9]{64}", t["sha256"]))
            require(t["frames"] and all(type(f["valid"]) is bool for f in t["frames"]))
            events = t["events"]
            retries = t.get("retries")
            if retries is None and t["mode"]=="practice" and any(e["kind"]=="retry" for e in events):
                retries = sum(e["kind"]=="retry" for e in events)
            if retries is not None:
                natural(retries)
            slip = t["hold"]["slipP95Mm"]
            if slip is not None:
                positive(slip)
            for key in ("broken","carry","unexpected","late","open","unknown","neverReleased"):
                natural(q[key])
            require(q["broken"] <= q["carry"] and q["late"] <= q["open"])
            yield dict(row, missing=None, assistance=t["assistance"], complete=t["complete"],
                       abort=t["abort"], active=positive(t["activeMs"]), static=positive(t["staticMs"]),
                       slip=slip, retry=retries, unknown=q["unknown"], verified=q["verified"],
                       losses=sum(not f["valid"] and (i==0 or t["frames"][i-1]["valid"])
                                  for i,f in enumerate(t["frames"])),
                       elapsed=(round(sum(positive(f["dt"]) for f in t["frames"])*1000,3)
                                if all(f["dt"] is not None for f in t["frames"]) else None),
                       broken=q["broken"] if q["verified"] else None, carry=q["carry"] if q["verified"] else None,
                       unexpected=q["unexpected"] if q["verified"] else None,
                       late=q["late"] if q["verified"] else None, opens=q["open"] if q["verified"] else None,
                       stuck=q["neverReleased"] if q["verified"] else None,
                       steps=[[natural(e["step"]), str(e["kind"])] for e in events],
                       key=[t["sha256"], natural(t["attempt"]), natural(t["id"]), t["hand"]])


def summarize(rows):
    obs = [r for r in rows if not r["missing"]]
    def middle(field):
        vals = [r[field] for r in obs if r[field] is not None]
        return median(vals) if vals else None
    return dict(planned=len(rows), observed=len(obs), missing=dict(Counter(r["missing"] for r in rows if r["missing"])),
                completed=sum(r["complete"] for r in obs), failures=dict(Counter(r["abort"] for r in obs if r["abort"])),
                medianActiveMs=middle("active"), medianElapsedMs=middle("elapsed"), medianRetries=middle("retry"),
                unknownWindows=sum(r["unknown"] for r in obs), withoutAnnotation=sum(not r["verified"] for r in obs))


def compare(rows, a, b):
    require(a != b)
    groups = defaultdict(lambda: defaultdict(list))
    for r in rows:
        if r["build"] in (a,b):
            groups[tuple(r[k] for k in STRATA)][r["build"]].append(r)
    for key, versions in sorted(groups.items()):
        x,y = [summarize(versions[v]) for v in (a,b)]
        delta = {}
        for metric in ("medianActiveMs","medianElapsedMs","medianRetries"):
            delta[metric] = (y[metric]-x[metric] if x[metric] is not None and y[metric] is not None else None)
        yield dict(**dict(zip(STRATA,key)), before=x, after=y, delta=delta)


def report(documents, builds):
    rows, seen = [], set()
    for batch,doc in enumerate(documents,1):
        for row in extract(doc):
            if "key" in row:
                key = tuple(row.pop("key"))
                require(key not in seen, "同一记录不能重复统计")
                seen.add(key)
            rows.append(dict(row,batch=batch))
    return dict(schema="trial-dashboard/1", rows=rows, builds=builds,
                comparisons=list(compare(rows,*builds)) if builds else [])


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("files", type=Path, nargs="+")
    p.add_argument("--compare", nargs=2)
    p.add_argument("--out", type=Path, required=True)
    a = p.parse_args()
    data = report(map(read,a.files),a.compare)
    encoded = json.dumps(data,ensure_ascii=False,allow_nan=False,indent=2)
    html = Path(__file__).with_suffix(".html").read_text(encoding="utf-8")
    a.out.mkdir(parents=True,exist_ok=False)
    (a.out/"summary.json").write_text(encoded,encoding="utf-8")
    (a.out/"index.html").write_text(html.replace("/*DATA*/null",encoded.replace("<",r"\u003c")),encoding="utf-8")


if __name__ == "__main__":
    main()
