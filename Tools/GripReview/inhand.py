"""G05. Compare paired in-hand proxy measurements without inferring physical success."""
import argparse
from collections import defaultdict
import json
from pathlib import Path

from transfer_comparison import require
from w02 import number, rows_from

TASKS=("rotate_cylinder","rotate_box","regrasp","finger_walk","grip_switch")


def compare(rows):
    pairs=defaultdict(dict)
    source=set()
    for r in rows:
        require(r["schema"]=="inhand-probe/1" and r["task"] in TASKS and r["variant"] in ("A","B")
                and type(r["hand"]) is int and r["hand"] in (0,1)
                and type(r["step"]) is int and r["step"]>=0
                and type(r["attempt"]) is int and r["attempt"]>=0
                and type(r["object"]) is int and r["object"]>=0
                and type(r["valid"]) is bool and type(r["completed"]) is bool
                and type(r["supported"]) is bool
                and number(r["t"]) and r["t"]>=0 and isinstance(r["inputMm"],list)
                and len(r["inputMm"])==15 and all(number(x) for x in r["inputMm"])
                and (not r["valid"] or number(r.get("gapMm"))), "bad in-hand probe")
        source.add(r["source"])
        pair=pairs[r["task"], r["hand"], r["attempt"], r["object"]]
        series=pair.setdefault(r["variant"],[])
        require(not series or (r["step"]>series[-1]["step"] and r["t"]>series[-1]["t"]), "nonmonotonic replay")
        series.append(r)
    require(len(source)==1 and source.issubset({"synthetic/test","Unity/batch-simulation","XRHands/inferred"}),
            "missing or mixed input source")
    report=[]
    for (task,h,attempt,obj),p in pairs.items():
        require(p.keys()=={"A","B"} and len(p["A"])==len(p["B"]), "unpaired trace")
        for a,b in zip(p["A"],p["B"]):
            require(all(a[k]==b[k] for k in ("step","t","inputMm")), "input mismatch")
        d=dict(task=task,hand=h,attempt=attempt,object=obj)
        for key,seq in p.items():
            first=seq[0]["step"]
            missing=seq[-1]["step"]-first+1-len(seq)
            measured=[r for r in seq if r["valid"]]
            bad=[r["step"] for r in measured if r["gapMm"]<0]
            weak=[r["step"] for r in measured if not r["supported"]]
            d[key]=dict(firstIntrusion=bad[0] if bad else None, firstUnsupported=weak[0] if weak else None,
                        missing=missing,invalid=len(seq)-len(measured), completed=seq[-1]["completed"],
                        contactValid=False if bad or weak else None if missing or len(seq)!=len(measured) else True,
                        trace=[[r["step"],r.get("gapMm") if r["valid"] else None,
                                r["supported"] if r["valid"] else None] for r in seq])
        report.append(d)
    return dict(schema="inhand-review/1",source=source.pop(),trials=report,
                missingTasks=sorted(set(TASKS)-{r["task"] for r in report}))


def demo():
    for i,task in enumerate(TASKS):
        for j in range(12):
            for v in ("A","B"):
                yield dict(schema="inhand-probe/1",source="synthetic/test",task=task,variant=v,
                           hand=i%2,attempt=i+1,object=100+i,t=j*.02,step=j,
                           inputMm=[j+i,float(i),0.]*5, valid=True, completed=j==11 and i!=3,
                           gapMm=-.8 if j==i+2 and v=="A" else .2,
                           supported=not (j==i+4 and (v=="A" or i==2)))


if __name__=="__main__":
    p=argparse.ArgumentParser(description=__doc__)
    args=p.add_mutually_exclusive_group(required=True)
    args.add_argument("--demo",action="store_true")
    args.add_argument("--input",type=Path)
    opts=p.parse_args()
    try:
        print(json.dumps(compare(demo() if opts.demo else rows_from(opts.input)),allow_nan=False))
    except (KeyError,ValueError,TypeError,OSError) as e:
        p.error(str(e))
