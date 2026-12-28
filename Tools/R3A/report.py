"""Offline report builder. Do not put raw EEG samples, gaze coordinates or device identifiers in HTML."""
import csv
import json
from pathlib import Path
from .contract import obj,lines,dump,csv_write,write_json,FIELDS,group,sha,aligned
from .examples import examples,rule_table
from .exchange import process,read,regression
from .score import summarize,score

NAMES={"Cup":"干扰取杯","Touch":"触碰返回","PourMilk":"双手倒奶","Cylinder":"圆柱取放","fixture":"协议夹具"}


def trial(rows):
    summaries,metrics,decisions,quality=process(rows)
    info=summaries[0]
    meta=info["context"]
    stage=[dict(t=r["t_us"],name=r["name"],item=r.get("object_id"),reason=r.get("reason"),valid=r["valid"])
           for r in rows if r["kind"]=="event"]
    first=min(r["t_us"] for r in rows)
    end=max(r["t_us"] for r in rows)
    gaze=[]
    for r in rows:
        if r["kind"]=="gaze":
            value=r.get("target_id") if r["valid"] else None
            if not gaze or gaze[-1]["item"]!=value:
                gaze.append(dict(t=r["t_us"],name="gaze",item=value))
    cmds=[dict(t=r["t_us"],name=r["command"],score=r.get("score"),valid=r["valid"])
          for r in rows if r["kind"]=="intent"]
    cues=[r for r in decisions if r["mode"]=="EG"]
    reason=next((r["reason"] for r in cues if r["state"]=="cancelled"),None)
    shape=any(e["valid"] and e["name"]=="verified_grip_mismatch" for e in stage)
    if reason:
        diagnosis="融合拒绝"
    elif shape:
        diagnosis="手型不合适"
    elif info["outcome"]=="Fail":
        diagnosis="执行失败"
    elif (quality["n_invalid"] and not info["tracks"]) or (
            any(e["name"]=="reach_start" for e in stage) and "motion" in quality["missing_modalities"]):
        diagnosis="输入缺失"
    elif info["outcome"]=="Pass":
        diagnosis="宿主通过" if meta["session"]!="fixture-lab" else "模拟完成"
    else:
        diagnosis="仅预览" if cues else "证据不足"
    kind="夹具" if meta["session"].startswith("fixture") else "宿主"
    # Do not include event payloads outside this allowlist or embed personal traces.
    tracks=info["tracks"] if meta["source"]=="sim" else []
    data=dict(**meta,kind=kind,nature=sorted(set(r["nature"] for r in rows)),first=first,end=end,
              title=NAMES.get(meta["task"],meta["task"]),diagnosis=diagnosis,
              outcome=info["outcome"],retry=info["retry"],events=stage,gaze=gaze,commands=cmds,
              action_hand=next((r["hand"] for r in rows if r.get("name")=="reach_start"),meta["hand"]),
              decisions=decisions,metrics=metrics,quality=quality,tracks=tracks,
              support=info["support"],clock=rows[0]["clock"],object_id=info["object_id"],synced=aligned(rows),
              targets=next((r["targets_m"] for r in rows if r.get("targets_m") and kind=="夹具"),{}))
    return data


def historical(folder,actions):
    if actions and not folder:
        raise ValueError("actions_require_eeg")
    if not folder:
        return [],[]
    sdk={}
    if actions:
        with actions.open(encoding="utf-8-sig",newline="") as f:
            for a in csv.DictReader(f):
                if a["trial"] in sdk:
                    raise ValueError("duplicate_action_trial")
                sdk[a["trial"]]=a
    cards=[]
    for r in lines(folder/"trials.ndjson"):
        if r["group"]!="S02_history" or r["model"]!="tangent":
            continue
        action=sdk.pop(r["trial"],None)
        evidence=None
        if action:
            if (int(action["sample"])!=r["sample"] or action["source_hash"]!=r["source_sha256"]
                    or action["weights"]!=r["weights"] or r["command"]!=action["command"]
                    or action["raw"]!=r["prediction"] or abs(float(action["score"])-r["score"])>1e-9
                    or action["label"]!=r["actual"] or int(action["run"][1:])!=r["run"]):
                raise ValueError("action_fingerprint_mismatch")
            evidence={k:action[k] for k in ("demo_ms","contact_ms","grip_ms","lifted_ms","released_ms","dropped_ms","geometry_invalid_ticks")}
        status=("模型拒判" if r["command"]=="REJECT" else "预测错误" if r["actual"]!=r["command"] else "预测一致")
        cards.append(dict(session=f"S02 MI R{r['run']:02}",trial=r["trial"],source="replay",
            hand="R",assist="fixed_wrist + display_hold" if action else "none",kind="历史",
            first=0,end=2500000,title="运动想象",diagnosis=status,clock="GDF · 512 Hz",
            nature=["estimated"],outcome=None,gaze=[],commands=[dict(t=2500000,name=r["command"],score=r["score"])],
            decisions=[],quality={},metrics=[],events=[],tracks=[],sdk=evidence,model=r))
    if sdk or len(cards)!=36:
        raise ValueError("action_or_prediction_count")
    with (folder/"comparison.csv").open(encoding="utf8") as f:
        table=list(csv.DictReader(f))
    return cards,table


def build(a):
    regress=regression()
    rules=rule_table()
    csv_write(a.out/"rules.csv",list(rules[0]),rules)
    report=[]
    source=[]
    for i,rows in enumerate(examples()):
        if rows[0]["trial"]=="C01" and len(rows)<5:
            for r in rows:
                r["session"]="fixture-gap"
        report.append(trial(rows))
        source.extend(rows)
    dump(a.out/"examples.ndjson",source)
    host=None
    if a.input:
        rows,host=read(a.input)
        report.extend(trial(t) for t in group(rows))
    cases=[]
    event_rows=[]
    for record in report:
        base={k:record[k] for k in ("session","trial","task","source","hand","action_hand","assist",
                                  "object_id","retry","clock","synced","outcome","diagnosis")}
        quality=record["quality"]
        cases.append(dict(base,n_valid=quality["n_valid"],n_total=quality["n_total"],
            valid_rate=quality["n_valid"]/quality["n_total"],missing="|".join(quality["missing_modalities"]),
            frames="|".join(sorted({track["frame"] for track in record["tracks"]})),
            nature="|".join(record["nature"]),invalid_reasons="|".join(quality["reasons"])))
        for e in record["events"]:
            event_rows.append(dict(session=base["session"],trial=base["trial"],**e))
    csv_write(a.out/"cases.csv",list(cases[0]),cases)
    csv_write(a.out/"events.csv",list(event_rows[0]),event_rows)
    metrics=[m for d in report for m in d["metrics"]]
    evidence=[dict(session=m["session"],trial=m["trial"],metric=m["metric"],hand=m["hand"],
                   available=m["valid"],reason=m["reason"]) for m in metrics]
    csv_write(a.out/"availability.csv",list(evidence[0]),evidence)
    decisions=[m for d in report for m in d["decisions"]]
    csv_write(a.out/"metrics.csv",FIELDS,metrics)
    agg=list(summarize(metrics))
    csv_write(a.out/"strata.csv",list(agg[0]),agg)
    dump(a.out/"decisions.ndjson",decisions)
    cards,table=historical(a.eeg,a.actions)
    streams=[]
    if a.lsl:
        for r in obj(a.lsl/"summary.json"):
            streams.append({k:r.get(k) for k in ("kind","origin","valid_rate","status","total","lost",
                "max_backlog_samples","rejected","score_max_delta","mismatches","release_lag_ms","duration_s","elapsed_s",
                "quality","compute_ms","sample_to_analysis_ms","decisions")})
    sync=score([], {})
    if getattr(a,"labels",None):
        labels={}
        for d in lines(a.labels):
            k=d["session"],d["trial"]
            if k in labels:
                raise ValueError("duplicate_truth")
            labels[k]=d
        if not host:
            raise ValueError("no_input")
        sync=score(group(rows),labels)
        write_json(a.out/"paired.json",sync)
    summary=dict(fixtures=regress,rule_checks=len(rules),trials=len(report),history=len(cards),
                 async_rest={k:v["async_rest"] for k,v in obj(a.eeg/"scores.json").items()} if a.eeg else {},
                 input_batch=host["batch_id"] if host else None,real_fusion=sync or None,
                 lsl=streams,source_hash=sha(a.input/"manifest.json") if a.input else None)
    write_json(a.out/"summary.json",summary)
    write_json(a.out/"quality.json",[dict(session=t["session"],trial=t["trial"],**t["quality"]) for t in report])
    dump(a.out/"trial-summary.ndjson",report+cards)
    payload=dict(summary=summary,records=report+cards,comparison=table,rules=rules)
    text=json.dumps(payload,ensure_ascii=False,allow_nan=False).replace("<",r"\u003c")
    page=Path(__file__).with_name("view.html").read_text(encoding="utf8")
    (a.out/"index.html").write_text(page.replace("/*PAYLOAD*/",text),encoding="utf8")
    return dict(report=str(a.out/"index.html"),trials=len(report+cards),checks=len(rules))
