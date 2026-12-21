"""Full local run with an explicit cross-transport check, independent of rendering."""
from argparse import Namespace
from .contract import dump,write_json,lines,obj,sha,fresh
from .fusion import run


def compare(eeg,stream,out):
    history=[r for r in lines(eeg/"trials.ndjson")
             if r["group"]=="S02_history" and r["model"]=="tangent"]
    checks=[]
    intents=[]
    weights=obj(eeg/"freeze.json")["models"]["tangent"]
    if obj(stream/"model.json")["weights_sha256"]!=weights or any(r["weights"]!=weights for r in history):
        raise ValueError("model_fingerprint_mismatch")
    for k in (9,10):
        expected=[r for r in history if r["run"]==k]
        if len(expected)!=18 or len({r["trial"] for r in expected})!=18:
            raise ValueError("trial_count")
        for chunk in (32,157):
            name=f"R{k:02}-{chunk}"
            metadata=obj(stream/(name+".json"))
            rows=lines(stream/(name+"-pred.ndjson"))
            if (metadata["status"]!="PASS" or metadata["origin"]!="replay" or metadata["lost"]
                    or metadata["rejected"]!={9:0,10:4}[k]):
                raise ValueError("lsl_quality")
            for ref,got in zip(expected,rows,strict=True):
                delta=abs(ref["score"]-got["score"])
                if (not delta<=1e-9 or got["quality"]!="ok" or ref["source_sha256"]!=metadata["sha256"]
                        or any(ref[j]!=got[j] for j in ("sample","prediction","command","trial"))
                        or not got["replay_due_s"]<=got["arrived_s"]<=got["computed_s"]<=got["sent_to_analysis_s"]):
                    raise ValueError(f"wrong LSL decision {name} {ref['trial']}")
                checks.append(dict(stream=name,trial=ref["trial"],sample=ref["sample"],score_delta=delta,
                                   predicted=got["prediction"],command=got["command"],status="PASS"))
        # A single replay source, not four copies of the same subject. Truth excluded.
        for r in expected:
            clock=f"Ofner-S02-R{k:02}-samples"
            intents.append(dict(v="r3/1",session=clock,trial=r["trial"],kind="intent",seq=0,
                stream="S02_tangent",clock=clock,source="replay",nature="estimated",assist="none",
                hand="R",ref=None,valid=True,t_us=round(r["sample"]*1e6/512),model=r["weights"],
                raw_time=r["sample"],raw_unit="sample",raw_clock=clock,alignment="single_stream",
                command=r["command"],score=r["score"],source_sha256=r["source_sha256"]))
    dump(out/"transport.ndjson",checks)
    dump(out/"intent.ndjson",intents)
    dump(out/"preview.ndjson",[d for r in intents for d in run([r],"E")])
    return dict(checks=len(checks),trials=len(intents),max_delta=max(c["score_delta"] for c in checks),
                frozen_sha256=sha(eeg/"freeze.json"),historical_sha256=sha(eeg/"trials.ndjson"),
                lsl_sha256=sha(stream/"summary.json"))


def demo(a):
    from .experiment import evaluate
    from .streams import execute
    from .report import build
    a.eeg=fresh(a.out/"eeg")
    a.lsl=fresh(a.out/"lsl")
    experiments=evaluate(Namespace(s1=a.s1,s2=a.s2,s3=a.s3,out=a.eeg))
    signals=execute(Namespace(cmd="lsl",root=a.root,s2=a.s2,out=a.lsl))
    verified=compare(a.eeg,a.lsl,a.out)
    view=build(a)
    result=dict(status="PASS",eeg=experiments,loopback=signals,crosscheck=verified,view=view)
    write_json(a.out/"run.json",result)
    return result
