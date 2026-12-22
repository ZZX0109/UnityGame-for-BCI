"""Reconcile each trial with both historical comparators. Offline review only."""
import argparse
import json
from pathlib import Path
import numpy as np
from .contract import obj,sha,csv_write,fresh
from .direction_summary import read
from .diagnose import verify
from .pair_eval import metrics as trace_metrics,COHORT

NAMES={"aligned":"上轮滚动","fused":"本轮组合","previous":"更早个人版","argmax":"上轮取消拒判","repeat":"上轮 + 同向去重",
       "reroute":"仅修正方向","veto":"仅静息否决","erp":"波形核岭","white":"时空白化",
       "rbf":"白化高斯核","cov":"慢波协方差","energy":"分段功率","kernel":"多核岭",
       "svm":"多核 SVM","transfer":"跨人模板","stack":"留轮融合","onset":"含早期信号对照",
       "template":"中段波形模板","late":"末秒功率","duration":"两秒功率","old_spatial":"原频带协方差",
       "old_svm":"原径向基 SVM"}


def index(data,name,model):
    return {(int(r["subject"]),r["trial"]):r for r in data[name] if r["model"]==model}


def bootstrap(report):
    idx=np.random.default_rng(20261222).integers(0,15,(10000,15))
    rows=[]
    for mode,field,denom in (("cue","correct",36),("cue","direct",24),("cue","cross",24),
                             ("trace","OPEN_hit",12),("trace","CLOSE_hit",12),("trace","clean",24),
                             ("trace","entries",.4)):
        def value(i,k):
            return report[f"S{i:02}"][k][mode][field]
        delta=np.array([(value(s,"fused")-value(s,"aligned"))/denom for s in COHORT])
        lo,hi=np.quantile(delta[idx].mean(axis=1),[.025,.975])
        rows.append(dict(field=field,delta=delta.mean(),lower=lo,upper=hi,
                         up=int((delta>0).sum()),down=int((delta<0).sum()),same=int((delta==0).sum())))
    return rows


def main(test,prior,dest,events):
    for folder,key in [(test,"files"),(prior,"outputs")]:
        for name,h in obj(folder/"audit.json")[key].items():
            verify(sha(folder/name)==h,"changed outputs")
    report=obj(test/"summary.json")
    past=obj(prior/"summary.json")
    now={k:read(test,k) for k in ("trials","segments")}
    old={k:read(prior,k) for k in now}
    records={"segments":read(events,"segments")}
    before=index(records,"segments","aligned")
    after=index(records,"segments","repeat")
    existing=index(now,"segments","aligned")
    verify(len(before)==540 and before.keys()==after.keys() and before==existing,"inconsistent baseline")
    for k,r in after.items():
        verify(r["actual"]==before[k]["actual"],"event reference")
        for field in ("hit","carry_in","opposite","correct_start"):
            verify(r[field] in ("True","False"),"invalid boolean")
            r[field]=r[field]=="True"
        for field in ("entries","active","correct_hops"):
            r[field]=int(r[field])
        if r["first_hit_ms"]:
            r["first_hit_ms"]=float(r["first_hit_ms"])
    for name,fields in (("trials",("actual","sample","command","direct")),("segments",("actual","starts","commands"))):
        a,b=index(old,name,"aligned"),index(now,name,"aligned")
        verify(len(a)==len(b)==540 and a.keys()==b.keys() and
               all(a[k][f]==b[k][f] for k in a for f in fields),"reference mismatch")
    changes=[]
    for name in now:
        a,b=index(now,name,"aligned"),index(now,name,"fused")
        for k,x in a.items():
            y=b[k]
            verify(x["actual"]==y["actual"],"different trial")
            key="command" if name=="trials" else "commands"
            if x[key]!=y[key]:
                changes.append(dict(mode=name,subject=k[0],trial=k[1],actual=x["actual"],
                                    previous=x[key],candidate=y[key]))
    for k,r in after.items():
        if r["commands"]!=before[k]["commands"]:
            changes.append(dict(mode="repeat",subject=k[0],trial=k[1],actual=r["actual"],
                                previous=before[k]["commands"],candidate=r["commands"]))
    metrics=[]
    for group,d in report.items():
        ids={"all":COHORT,"history":(1,2,4),"last3":(13,14,15)}.get(group)
        if ids is None:
            ids=(int(group[1:]),)
        d["previous"]=past["held" if group=="last3" else group]["previous"]
        uncensored=[dict(r,command=r["prediction"]) for r in old["trials"]
                    if r["model"]=="aligned" and int(r["subject"]) in ids]
        from .direction_eval import cue_quality
        d["argmax"]=dict(cue=cue_quality(uncensored),trace=d["aligned"]["trace"])
        d["repeat"]=dict(cue=d["aligned"]["cue"],trace=trace_metrics([r for k,r in after.items() if k[0] in ids]))
        for k,v in d.items():
            metrics.append(dict(group=group,model=k,**v["cue"],**v["trace"]))
    for name,data in (("metrics",metrics),("changes",changes),("intervals",bootstrap(report))):
        fields=list(dict.fromkeys(k for r in data for k in r))
        csv_write(dest/f"{name}.csv",fields,data)
    payload=json.dumps(dict(data=report,names=NAMES,guards=obj(test/"guard.json")),
                       ensure_ascii=False,allow_nan=False).replace("<","\\u003c")
    html=Path(__file__).with_suffix(".html").read_text(encoding="utf8")
    (dest/"index.html").write_text(html.replace("/*DATA*/",payload),encoding="utf8")


if __name__=="__main__":
    a=argparse.ArgumentParser(description=__doc__)
    for key in ("test","prior","out","events"):
        a.add_argument("--"+key,type=Path,required=True)
    args=a.parse_args()
    main(args.test,args.prior,fresh(args.out),args.events)
