"""Checksummed handoff. B input is read-only; A publishes unique immutable directories."""
from pathlib import Path
import csv
import json
import math
import re
import subprocess
from collections import Counter
from .contract import (VERSION,METHOD,ROOT,FIXTURES,FIELDS,obj,lines,sha,write_json,
                       dump,csv_write,audit,detail,group,key,check)
from .motion import analyse,fixture
from .fusion import run,outcome

OUTPUT={"metrics.csv","quality.json","decisions.ndjson","README.md"}


def regression():
    spec=obj(FIXTURES/"expected.json")
    result={}
    for name,expected in spec["results"].items():
        rows=lines(FIXTURES/name)
        got=fixture(rows) if "motion" in name else outcome(rows)
        for k,v in expected.items():
            if not (math.isclose(got[k],v,rel_tol=0,abs_tol=1e-8) if type(v)==float else got[k]==v):
                raise ValueError(f"{name} {k}: {got[k]} != {v}")
        result[name]=got
    return result


def count(path):
    if path.suffix==".ndjson":
        return len(lines(path))
    if path.suffix==".csv":
        with path.open(encoding="utf-8-sig",newline="") as f:
            return sum(1 for _ in csv.DictReader(f))
    return 1


def verify(folder,producer="B",pending=False):
    if folder.name.endswith(".partial") and not pending:
        raise ValueError("incomplete_snapshot")
    m=obj(folder/"manifest.json")
    batch=folder.name.removesuffix(".partial")
    if (m.get("schema")!=VERSION or m.get("producer")!=producer or m.get("batch_id")!=batch
            or not m.get("source_commit") or not m.get("command") or not m.get("clock")
            or not {"input_batch_id","calibration_generation"}<=m.keys()):
        raise ValueError("manifest_contract")
    names=set()
    for d in m["files"]:
        name=d["path"]
        path=folder/name
        if (not re.fullmatch(r"[A-Za-z0-9_.-]+",name) or path.is_symlink() or
                path.resolve().parent!=folder.resolve() or name in names or not path.is_file()):
            raise ValueError("bad_manifest_path")
        names.add(name)
        if sha(path)!=d["sha256"] or path.stat().st_size!=d["bytes"] or count(path)!=d["records"]:
            raise ValueError("digest_size_or_count")
    if names!={p.name for p in folder.iterdir() if p.name!="manifest.json"}:
        raise ValueError("undeclared_or_missing_file")
    if producer=="A":
        if names!=OUTPUT or obj(folder/"quality.json")["input_batch_id"]!=m["input_batch_id"]:
            raise ValueError("reply_contract")
        decisions=lines(folder/"decisions.ndjson")
        if decisions and (audit(decisions) and any("sequence_gap" in f or "clock_backwards" in f
                                                   for f in audit(decisions).values())):
            raise ValueError("decision_order")
        if len({d["decision_id"] for d in decisions})!=len(decisions):
            raise ValueError("duplicate_decision")
    elif "events.ndjson" not in names:
        raise ValueError("missing_events")
    return m


def read(folder):
    m=verify(folder)
    rows=[]
    for d in m["files"]:
        if d["path"] in ("events.ndjson","motion.ndjson"):
            rows.extend(lines(folder/d["path"]))
    flags=audit(rows)
    if any("sequence_gap" in f or "sequence_reversal" in f or "clock_backwards" in f for f in flags.values()):
        raise ValueError("source_sequence_or_time")
    trials=[(t["session"],t["trial"]) for t in m["trials"]]
    if len(set(trials))!=len(trials) or set(trials)!={key(r)[:2] for r in rows}:
        raise ValueError("trial_link")
    verify(folder)
    return rows,m


def process(rows):
    flags=audit(rows)
    summaries=[]
    decisions=[]
    for trial in group(rows):
        summaries.append(analyse(trial))
        for mode in ("E","G","EG","EGH"):
            decisions.extend(run(trial,mode))
    input_keys={key(r) for r in rows}
    for d in decisions:
        check(d)
        if not all(tuple(k) in input_keys and k[:2]==[d["session"],d["trial"]] for k in d["ref"]):
            raise ValueError("broken_reference")
    metrics=[r for t in summaries for r in t["metrics"]]
    q=detail(rows,flags)
    q.update(method=METHOD,metric_reasons=dict(Counter(m["reason"] for m in metrics if not m["valid"])),
             missing_modalities=[k for k in ("motion","gaze","intent") if not any(r["kind"]==k for r in rows)],
             invalid_metrics=sum(not r["valid"] for r in metrics),preview_only=True)
    return summaries,metrics,decisions,q


def publish(root,batch,folder=None):
    if not re.fullmatch("A[A-Za-z0-9_-]+",batch):
        raise ValueError("invalid_batch")
    if folder:
        rows,meta=read(folder)
        incoming=meta["batch_id"]
        clock=meta["clock"]
    else:
        rows=lines(FIXTURES/"01_motion_ok.ndjson")+lines(FIXTURES/"03_eg_ok.ndjson")+lines(FIXTURES/"04_eg_switch.ndjson")
        incoming=None
        clock="fixture_us"
    summaries,metrics,decisions,q=process(rows)
    q.update(input_batch_id=incoming,fixtures=regression(),
             input_digest=sha(folder/"manifest.json") if folder else None)
    box=root/"A/outbox"
    box.mkdir(parents=True,exist_ok=True)
    if incoming:
        for p in box.glob("*/manifest.json"):
            if not p.parent.name.endswith(".partial") and obj(p).get("input_batch_id")==incoming:
                raise ValueError("duplicate_input_batch")
    dst=box/batch
    if dst.exists():
        raise FileExistsError(dst)
    temp=box/(batch+".partial")
    temp.mkdir()
    csv_write(temp/"metrics.csv",FIELDS,metrics)
    dump(temp/"decisions.ndjson",decisions)
    write_json(temp/"quality.json",q)
    cmd=f"python -m Tools.R3A publish --root ROOT --batch {batch}"+(f" --input ROOT/B/outbox/{incoming}" if folder else "")
    (temp/"README.md").write_text(
        f"R3 A · {batch} · input {incoming or 'shared fixtures'}\n\n{cmd}\n\n"
        "仅离线预览。空 decisions 表示未提供意图与有效注视输入。任务结果保留宿主定义。"
        "duration_s 为 reach_start 至 first_contact，return_s 为 first_contact 至 Return。"
        "路径效率为直线距离除以腕轨迹长度。缺失保留空值与原因。"
        "请提供同钟逐帧 wrist、p_m、frame、hz、hand、nature、valid、实际辅助及准确事件边界。"
        "独立的 sim、replay 数据不可视为真人同步结果。\n",encoding="utf8")
    files=[dict(path=p.name,bytes=p.stat().st_size,sha256=sha(p),records=count(p)) for p in sorted(temp.iterdir())]
    commit=subprocess.check_output(["git","rev-parse","HEAD"],cwd=ROOT,text=True).strip()
    write_json(temp/"manifest.json",dict(schema=VERSION,producer="A",source_commit=commit,
        batch_id=batch,input_batch_id=incoming,files=files,clock=clock,
        calibration_generation=meta["calibration_generation"] if folder else None,command=cmd))
    verify(temp,"A",True)
    temp.rename(dst)
    verify(dst,"A")
    return dict(batch=batch,trials=len(summaries),metrics=len(metrics),decisions=len(decisions))


def reconcile(reply,folder):
    m=verify(reply,"A")
    rows,source=read(folder)
    if m["input_batch_id"]!=source["batch_id"] or obj(reply/"quality.json")["input_digest"]!=sha(folder/"manifest.json"):
        raise ValueError("unlinked_input")
    _,metrics,decisions,_=process(rows)
    with (reply/"metrics.csv").open(encoding="utf8",newline="") as stream:
        actual=list(csv.DictReader(stream))
    canonical=[{k:"" if v is None else str(v) for k,v in r.items()} for r in metrics]
    if actual!=canonical or lines(reply/"decisions.ndjson")!=decisions:
        raise ValueError("reply_mismatch")
    return dict(status="PASS",source=source["batch_id"],reply=m["batch_id"],metrics=len(metrics),decisions=len(decisions))
