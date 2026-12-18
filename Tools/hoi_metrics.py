"""Aggregate captured rows. Never synthesize events or treat missing device data as zero."""
import csv,json,sys,math,gzip
from pathlib import Path
from collections import Counter,defaultdict

def q(xs,p):
    return round(sorted(xs)[max(0,math.ceil(len(xs)*p)-1)],5) if xs else 'N/A'
def rate(n,total):
    return f"{n}/{total}" if total else "N/A"

def run(folder):
    path=folder/'events.ndjson'
    stream=path.open(encoding="utf8") if path.exists() else gzip.open(str(path)+".gz","rt",encoding="utf8")
    rows=[]
    # A complete three-turn trial spans thousands of fixed steps. Keep only
    # the scalar measurements used below, never the full mesh/input snapshots.
    with stream:
        for line in stream:
            if not any(token in line for token in ('"kind":"skin"','"kind":"input"','"kind":"render"',
                        '"kind":"overlay_draw"','"kind":"ui_repaint"','"RecordKind":"grasp_transition"',
                        '"RecordKind":"surface_observation"')):
                continue
            r=json.loads(line)
            if r.get("kind")=="skin":
                for field in ("finger","normal","surface"):
                    r.pop(field,None)
            if r.get("RecordKind")=="surface_observation" and r.get("ContactEvent")!="Touch":
                continue
            if r.get("kind")=="input":
                r.pop("input",None)
            rows.append(r)
    ref=folder/'reference.csv'
    checks=[]
    if ref.exists():
        with ref.open() as fp: checks=list(csv.DictReader(fp))
    allocations=[r["previousFrameGcBytes"] for r in rows if r.get("kind")=="render" and r.get("previousFrameGcBytes",-1)>=0]
    overlays=[r for r in rows if r.get("kind")=="overlay_draw"]
    signals=defaultdict(list)
    for r in rows:
        if r.get("kind")=="skin":
            signals[(r["id"],r["hand"])].append(r)
    paints=[r for r in rows if r.get("kind")=="ui_repaint"]
    inputs=[r for r in rows if r.get("kind")=="input"]
    for (id,hand),all_rows in signals.items():
        side=("Left","Right")[hand]
        subset=[r for r in checks if id==int(r.get("object_id","601")) and r["hand"]==side]
        air=[r for r in subset if r["verdict"]=="air"]
        touch=[r for r in subset if r["verdict"]=="touch"]
        pos=lambda r:-2<=float(r["online_mm"])<=1
        good=[r for r in all_rows if r["valid"]]
        frames=[r for r in good if r["digit"]==0]
        starts=[r for r in rows if r.get("RecordKind")=="surface_observation" and r["Hand"]==hand and r["ObjectId"]==id and r["ContactEvent"]=="Touch"]
        latency=[]
        draws=[]
        for event in starts:
            end=next((r["t"] for r in overlays if r["step"]==event["FixedStepIndex"] and r["t"]>=event["ReceivedTime"]),None)
            if end is not None: draws.append(1000*(end-event["ReceivedTime"]))
        for r in starts:
            ts=next((p["t"] for p in paints if p["step"]>=r["FixedStepIndex"] and p["t"]>=r["ReceivedTime"]),None)
            if ts is not None: latency.append(1000*(ts-r["ReceivedTime"]))
        depth=[max(0,-r["gap"]*1000) for r in good]
        whole=[max(0,-r["minimumFullSkinM"]*1000) for r in frames if "minimumFullSkinM" in r and math.isfinite(r["minimumFullSkinM"])]
        held=[r for r in frames if r["held"]]
        slide=[r["tangentMps"]*1000 for r in good if r["velocityValid"]]
        gens=[r["generation"] for r in held]
        transitions=[r for r in rows if r.get("RecordKind")=="grasp_transition" and r.get("ObjectId")==id and r.get("Hand")==hand]
        acquired=[r for r in transitions if r.get("GraspTransition")=="GraspAcquired"]
        # Both stamps are on the realtime clock only on the manual path.
        ages=[]
        late_cancels=[]
        for event in transitions:
            if event.get("SourceType")!="MANUAL" or not event.get("HasSourceObservation"):
                continue
            ms=(event["DecisionTime"]-event["SourceTimestamp"])*1000
            if not math.isfinite(ms) or ms<0:
                raise ValueError(f"invalid host clock in {folder}")
            ages.append(ms)
            if ms>250 and event["GraspTransition"]=="GraspCancelled":
                late_cancels.append(event["FixedStepIndex"])
        yield dict(session=folder.name,platform="WinEditor",source=all_rows[0]["source"],object_id=id,hand=side,
            decision_n=len(ages),decision_ms_p95=q(ages,.95),decision_ms_max=q(ages,1),
            cancellations_over_250ms=json.dumps(late_cancels) if ages else "N/A",
            frames=len(frames),first_contacts=len(starts),invalid=len(all_rows)-len(good),
            fp=rate(sum(pos(r) for r in air),len(air)),fn=rate(sum(not pos(r) for r in touch),len(touch)),
            uncertain=sum(r["verdict"] in ("uncertain","unmatched") for r in subset),
            held_steps=len(held),generations=len(set(gens)),held_no_support=sum(r["mask"]==0 for r in held),
            air_hold="N/A" if not subset else sum(r["held"] and all(c["verdict"]=="air" for c in subset if int(c["step"])==r["step"]) for r in frames if any(int(c["step"])==r["step"] for c in subset)),
            duplicate_acquires=max(0,len(acquired)-len(set(gens))),loss_residue="N/A",
            full_skin_steps=len(whole),full_depth_mm_max=q(whole,1),full_depth_mm_p95=q(whole,.95),
            deep_refused_steps=sum(r.get("refusal")=="skin_penetration_over_2mm" for r in frames),
            depth_mm_max=q(depth,1),depth_mm_p95=q(depth,.95),slip_mm_p95=q([r["slipM"]*1000 for r in held],.95),
            tangent_mmps_p95=q(slide,.95),tangent_count=len(slide),ui_ms_p50=q(latency,.5),ui_ms_p95=q(latency,.95),
            overlay_draw_n=len(draws),overlay_draw_ms_p50=q(draws,.5),overlay_draw_ms_p95=q(draws,.95),
            frame_gc_n=len(allocations),frame_gc_bytes_p50=q(allocations,.5),frame_gc_bytes_p95=q(allocations,.95),
            manual_ms_p50=q([r["contactAndPhysicsMs"] for r in inputs],.5),
            manual_ms_p95=q([r["contactAndPhysicsMs"] for r in inputs],.95),
            step_alloc_bytes_p95=q([r["contactAndPhysicsBytes"] for r in inputs],.95) if any(r["contactAndPhysicsBytes"] for r in inputs) else "N/A")
if __name__=="__main__":
    data=[item for name in sys.argv[1:] for item in run(Path(name))]
    if not data:
        raise SystemExit("No skin evidence")
    with Path("evidence/HOI/metrics.csv").open("w",newline="") as fp:
        w=csv.DictWriter(fp,fieldnames=data[0].keys())
        w.writeheader()
        w.writerows(data)
