"""Independent local analyst. Running without hardware is the default."""
import argparse
import json
from pathlib import Path
from .contract import lines,fresh,dump,write_json,csv_write,FIELDS
from .exchange import regression,publish,read,process,reconcile


def main():
    p=argparse.ArgumentParser(description=__doc__)
    subs=p.add_subparsers(dest="cmd",required=True)
    descriptions=dict(validate="Check fixed fixtures and optionally B input",publish="Write a new A snapshot",
        reconcile="Recompute an A reply against its exact B input",metrics="Compute per-trial metrics",
        replay="Run all preview conditions on local NDJSON",report="Build an offline viewer (fixtures by default)",
        eeg="Run frozen and validation-only Ofner comparisons",lsl="Local pulse test and optional 1x S02 replays",
        probe="Count local source headers without opening streams",live="Site-approved local read-only diagnostics",
        demo="From empty output: train, replay via LSL, verify, render a self-contained report")
    for name,desc in descriptions.items():
        sub=subs.add_parser(name,help=desc,description=desc)
        if name in ("publish","reconcile"):
            sub.add_argument("--root",type=Path,required=True)
            sub.add_argument("--batch",required=True)
        if name in ("metrics","replay","publish","reconcile","validate","report","demo"):
            sub.add_argument("--input",type=Path,required=name in ("metrics","replay","reconcile"))
        if name not in ("validate","publish","reconcile"):
            sub.add_argument("--out",type=Path,required=True)
        if name in ("eeg","lsl","demo"):
            sub.add_argument("--s2",type=Path,required=name!="lsl")
        if name in ("eeg","demo"):
            sub.add_argument("--s1",type=Path,required=True)
            sub.add_argument("--s3",type=Path)
        if name in ("lsl","probe","live","demo"):
            sub.add_argument("--root",type=Path,required=True)
        if name=="live":
            sub.add_argument("--config",type=Path,required=True)
        if name=="report":
            for option in ("eeg","lsl"):
                sub.add_argument("--"+option,type=Path)
        if name in ("report","demo"):
            sub.add_argument("--actions",type=Path,help="Optional original S21 causal.csv (fingerprints checked)")
            sub.add_argument("--labels",type=Path,help="Optional paired measured labels for scoring only")
    a=p.parse_args()
    if a.cmd=="validate":
        result=regression()
        if a.input:
            result["input_rows"]=len(read(a.input)[0])
    elif a.cmd=="publish":
        result=publish(a.root,a.batch,a.input)
    elif a.cmd=="reconcile":
        result=reconcile(a.root/"A/outbox"/a.batch,a.input)
    else:
        out=fresh(a.out)
        if a.cmd=="demo":
            from .pipeline import demo
            result=demo(a)
        elif a.cmd in ("metrics","replay"):
            rows=read(a.input)[0] if a.input.is_dir() else lines(a.input)
            _,metrics,decisions,result=process(rows)
            csv_write(out/"metrics.csv",FIELDS,metrics)
            dump(out/"decisions.ndjson",decisions)
            write_json(out/"quality.json",result)
        elif a.cmd=="report":
            from .report import build
            result=build(a)
        elif a.cmd=="eeg":
            from .experiment import evaluate
            result=evaluate(a)
        else:
            from .streams import execute
            result=execute(a)
    print(json.dumps(result,ensure_ascii=False,allow_nan=False))


if __name__=="__main__":
    main()
