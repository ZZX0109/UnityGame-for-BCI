"""Re-evaluate score exports with a declared reject rule. Does not execute the input."""
import argparse
import hashlib
import json
import math
from pathlib import Path
from statistics import mean
from rescore import score, require


def summarize(labels, truth, predictions, seconds, symmetric):
    result = score(labels, truth, predictions, seconds, symmetric)
    supported = [row for row in result["classes"].values() if row["support"]]
    result["macro_f1"] = mean(r["f1"] for r in supported) if supported else None
    result["balanced_accuracy"] = mean(r["correct"]/r["support"] for r in supported) if supported else None
    return result


def probability(value):
    require(type(value) in (int,float) and 0 <= value <= 1 and math.isfinite(value), "bad confidence")
    return value


def evaluate(doc):
    require(doc["schema"] == "confidence-series/1" and doc["origin"] in ("fixture","historical"))
    labels, truth = doc["labels"], doc["truth"]
    require(isinstance(labels,list) and isinstance(truth,list) and len(truth)>0)
    threshold = probability(doc["threshold"])
    methods = doc["methods"]
    require(isinstance(methods,dict) and methods)
    result = {}
    for name, series in methods.items():
        require(isinstance(name,str) and name and isinstance(series,dict))
        preds, conf = series["predicted"],series["confidence"]
        require(isinstance(preds,list) and isinstance(conf,list) and len(preds)==len(conf)==len(truth),
                "incomplete confidence or prediction series")
        require(all(v in labels for v in preds), "unknown class")
        decisions = [p if probability(c)>=threshold else None for p,c in zip(preds,conf)]
        base = summarize(labels,truth,preds,None,False)
        actual = summarize(labels,truth,decisions,doc.get("elapsed_s"),doc.get("symmetric",False))
        accepted = [(x,y) for x,y in zip(truth,decisions) if y is not None]
        selective = summarize(labels,[x for x,_ in accepted],[y for _,y in accepted],None,False)
        result[name] = dict(raw=base, all_windows=actual, accepted_only=selective)
    return dict(schema="confidence-audit/1", origin=doc["origin"],threshold=threshold,methods=result)


if __name__ == "__main__":
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument("input",type=Path)
    cli.add_argument("--out",required=True,type=Path)
    args=cli.parse_args()
    data=args.input.read_bytes()
    report=dict(evaluate(json.loads(data)),input_sha256=hashlib.sha256(data).hexdigest())
    with args.out.open("x",encoding="utf8") as stream:
        json.dump(report,stream,indent=2,allow_nan=False)
