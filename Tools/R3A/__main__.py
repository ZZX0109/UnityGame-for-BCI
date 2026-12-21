"""Independent local analyst. Running without hardware is the default."""
import argparse
import json
from pathlib import Path
from .contract import lines,fresh,dump,write_json,csv_write,FIELDS
from .exchange import regression,publish,read,process,reconcile


def main():
    p=argparse.ArgumentParser(description=__doc__)
    subs=p.add_subparsers(dest="cmd",required=True)
    for name in ("validate","publish","reconcile","metrics","replay","report","eeg","lsl","probe","live"):
        sub=subs.add_parser(name)
        if name in ("publish","reconcile"):
            sub.add_argument("--root",type=Path,required=True)
            sub.add_argument("--batch",required=True)
        if name in ("metrics","replay","publish","reconcile","validate","report"):
            sub.add_argument("--input",type=Path,required=name in ("metrics","replay","reconcile"))
        if name not in ("validate","publish","reconcile"):
            sub.add_argument("--out",type=Path,required=True)
        if name in ("eeg","lsl"):
            sub.add_argument("--s2",type=Path,required=name=="eeg")
        if name=="eeg":
            sub.add_argument("--s1",type=Path,required=True)
            sub.add_argument("--s3",type=Path)
        if name in ("lsl","probe","live"):
            sub.add_argument("--root",type=Path,required=True)
            sub.add_argument("--config",type=Path,required=name=="live")
        if name=="report":
            for option in ("eeg","lsl","actions"):
                sub.add_argument("--"+option,type=Path)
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
        if a.cmd in ("metrics","replay"):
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
