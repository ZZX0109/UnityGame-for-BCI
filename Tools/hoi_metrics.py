"""Aggregate captured rows. Never synthesize events or treat missing device data as zero."""
import csv,json,sys,math,gzip
from pathlib import Path
from collections import Counter,defaultdict

def q(xs,p):
    return round(sorted(xs)[max(0,math.ceil(len(xs)*p)-1)],5) if xs else 'N/A'
def rate(n,total):
    return f"{n}/{total}" if total else "N/A"

def skin_intervals(rows,dt_by_step=None):
    """One observation per hand/object/step, regardless of how many digits touched.
    Report simulation steps only. Source timestamps are not physics durations.
    """
    by_step=defaultdict(dict)
    for row in rows:
        if "step" not in row or "digit" not in row:
            continue
        key=(row.get("epoch"),row["step"])
        digits=by_step[key]
        if row["digit"] in digits:
            raise ValueError(f"duplicate skin sample {key} digit {row['digit']}")
        digits[row["digit"]]=row
    complete=negative=blind=longest=length=0
    previous=peak=None
    held_depth=[]
    last_deep=deep_start=worst_run=None
    deep_count=0
    held_angles=[]
    seconds=0.0
    for key,digits in by_step.items():
        if digits.keys()!=set(range(5)) or not all(r["valid"] and math.isfinite(r["gap"])
                and math.isfinite(r.get("minimumFullSkinM",math.nan)) for r in digits.values()):
            previous=None
            continue
        full=digits[0]["minimumFullSkinM"]
        if any(r["minimumFullSkinM"]!=full for r in digits.values()):
            raise ValueError(f"inconsistent full skin measurement {key}")
        complete+=1
        if any(r.get('held')!=digits[0].get('held') for r in digits.values()):
            raise ValueError(f"inconsistent held state {key}")
        if digits[0].get('held'):
            held_depth.append(max(0.0,-full*1000))
            if held_depth[-1]>.35:
                if last_deep!=(key[0],key[1]-1):
                    deep_start=key[1]
                last_deep=key
                deep_count+=1
                size=key[1]-deep_start+1
                if worst_run is None or size>worst_run['steps']:
                    worst_run=dict(epoch=key[0],first=deep_start,last=key[1],steps=size)
            angle=digits[0].get('angularErrorDeg')
            if angle is not None and math.isfinite(angle) and 0<=angle<=180:
                held_angles.append(angle)
        if full>=0:
            previous=None
            continue
        negative+=1
        dt=(dt_by_step or {}).get(key[1])
        if seconds is not None:
            seconds=seconds+dt if dt and dt>0 and math.isfinite(dt) else None
        closest=min(r["gap"] for r in digits.values())
        blind+=closest>0.001
        if peak is None or full<peak[0]:
            peak=(full,key[1],closest)
        length=length+1 if previous==(key[0],key[1]-1) else 1
        longest=max(longest,length)
        previous=key
    return dict(complete_skin_steps=complete,incomplete_skin_steps=len(by_step)-complete,
                held_complete_steps=len(held_depth),
                held_depth_mm_p95=q(held_depth,.95),held_depth_mm_max=q(held_depth,1),
                held_over_035mm_steps=deep_count if held_depth else 'N/A',
                longest_held_over_035mm=worst_run,
                held_angle_n=len(held_angles),held_angle_deg_p95=q(held_angles,.95),
                held_angle_deg_max=q(held_angles,1),
                intersecting_fixed_s=round(seconds,6) if complete and seconds is not None else 'N/A',
                intersecting_steps=negative if complete else 'N/A',
                without_digit_proximity_steps=blind if complete else 'N/A',
                longest_intersection_steps=longest if complete else 'N/A',
                deepest_complete_step=peak[1] if peak else 'N/A',
                closest_digit_at_peak_mm=round(1000*peak[2],5) if peak else 'N/A')

def render_intervals(rows):
    """LateUpdate wall intervals, not GPU or headset display times."""
    last=None
    periods=[]
    active=[]
    single=[]
    catchup=[]
    captures=[]
    mesh=[]
    gaps=0
    for row in rows:
        if row.get('kind')=='capture_cost':
            start,end,obj=row['begin'],row['end'],row['meshMs']
            elapsed=1000*(end-start)
            if (not all(math.isfinite(v) for v in (start,end,obj)) or
                    start<0 or elapsed<0 or not 0<=obj<=elapsed+1e-6):
                raise ValueError('invalid capture timing')
            captures.append(elapsed)
            mesh.append(obj)
            continue
        if row.get('kind')!='render':
            continue
        t,frame,step=row['t'],row['frame'],row['step']
        if not math.isfinite(t) or t<0:
            raise ValueError('invalid LateUpdate time')
        if last is not None:
            if t<last[0] or frame<=last[1] or step<last[2]:
                raise ValueError('nonmonotone render clock')
            if frame==last[1]+1:
                ms=(t-last[0])*1000
                periods.append(ms)
                if step>last[2]:
                    active.append(ms)
                    (single if step-last[2]==1 else catchup).append(ms)
            else:
                gaps+=frame-last[1]-1
        last=t,frame,step
    return dict(late_intervals=len(periods),missing_render_frames=gaps if last else 'N/A',
                late_ms_p95=q(periods,.95),late_ms_max=q(periods,1),
                single_step_n=len(single),single_step_ms_p95=q(single,.95),
                catchup_n=len(catchup),catchup_ms_p95=q(catchup,.95),
                capture_count=len(captures),capture_ms_p95=q(captures,.95),
                capture_mesh_ms_p95=q(mesh,.95),
                capture_images_ms_p95=q([max(0,c-m) for c,m in zip(captures,mesh)],.95),
                late_with_physics_n=len(active),late_with_physics_ms_p95=q(active,.95),
                late_over_20ms=sum(ms>20+1e-6 for ms in periods) if periods else 'N/A',
                late_over_20ms_wall_pct=round(100*sum(ms for ms in periods if ms>20+1e-6)
                    /sum(periods),3) if sum(periods)>0 else 'N/A')


def paired_command_costs(before,after):
    """Pair exact joint targets by command occurrence and local tick, never by outcome.
    Compare only like-for-like scenes. Physics states need not be identical.
    """
    def read(rows):
        keys={}
        costs={}
        occurrences=Counter()
        previous=max_step=None
        for r in rows:
            if r.get('kind')=='input':
                step=r['step']
                if step in keys or (keys and step!=max_step+1):
                    raise ValueError('discontinuous input')
                dt=r['dt']
                if not math.isfinite(dt) or dt<=0:
                    raise ValueError('invalid step period')
                pose=r['input'].copy()
                pose.pop('savedAtUtc',None)
                command=json.dumps([r['source'],dt,r['targets'],r['origin'],r['left'],r['right'],pose],
                                   allow_nan=False,sort_keys=True)
                if command!=previous:
                    occurrences[command]+=1
                    tick=0
                keys[step]=((command,occurrences[command],tick),dt)
                previous=command
                max_step=step
                tick+=1
            elif r.get('kind')=='step_cost':
                if r['step'] in costs: raise ValueError('duplicate timing')
                costs[r['step']]=r
        if not keys or keys.keys()!=costs.keys():
            raise ValueError('incomplete timing coverage')
        return {key:(costs[i],dt) for i,(key,dt) in keys.items()}

    a,b=read(before),read(after)
    common=a.keys() & b.keys()
    if not common: raise ValueError('no common command ticks')
    def summary(source):
        paired=[source[k] for k in common]
        result=step_costs([r for r,_ in paired],{r['step']:dt for r,dt in paired})
        result.update(manual_ms_p95=q([r['manualMs'] for r,_ in paired],.95),
                      unmatched_steps=len(source)-len(paired))
        return result
    return dict(before=summary(a),after=summary(b))


def step_costs(rows,dt_by_step):
    spans={}
    for row in rows:
        if row.get("kind")!="step_cost":
            continue
        step=row['step']
        if step in spans or step not in dt_by_step:
            raise ValueError(f"unmatched or duplicate timing at step {step}")
        costs=tuple(row[key] for key in ("armMs","manualMs","observerMs"))
        if not all(math.isfinite(t) and t>=0 for t in costs):
            raise ValueError(f"invalid timing at step {step}")
        spans[step]=costs
    totals=[sum(t) for t in spans.values()]
    comparable=[(s,sum(t),dt_by_step[s]) for s,t in spans.items()
                if dt_by_step[s] and math.isfinite(dt_by_step[s]) and dt_by_step[s]>0]
    # Attribute only measured overruns. This is CPU time in the instrumented
    # phases, not a GPU/frame diagnosis. Preserve ties rather than guessing.
    slow=[(t-1000*dt,s,t) for s,t,dt in comparable if t>1000*dt]
    leaders=Counter()
    for _,s,_ in slow:
        values=spans[s]
        leaders['+'.join(k for k,cost in zip(('arm','manual','observer'),values) if cost==max(values))]+=1
    worst=None
    if slow:
        excess,s,total=max(slow)
        worst=dict(step=s,over_ms=round(excess,5),active_ms=round(total,5),
                   arm_ms=spans[s][0],manual_ms=spans[s][1],observer_ms=spans[s][2])
    return dict(timed_steps=len(totals),untimed_steps=len(dt_by_step)-len(totals),
                worst_overrun=worst,overrun_largest_phase=dict(leaders),
                arm_ms_p95=q([v[0] for v in spans.values()],.95),
                observer_ms_p95=q([v[2] for v in spans.values()],.95),
                active_ms_p50=q(totals,.5),active_ms_p95=q(totals,.95),active_ms_max=q(totals,1),
                over_dt_steps=len(slow) if comparable else "N/A",
                comparable_steps=len(comparable))

def run(folder):
    path=folder/'events.ndjson'
    stream=path.open(encoding="utf8") if path.exists() else gzip.open(str(path)+".gz","rt",encoding="utf8")
    rows=[]
    refusals=defaultdict(list)
    # A complete three-turn trial spans thousands of fixed steps. Keep only
    # the scalar measurements used below, never the full mesh/input snapshots.
    with stream:
        for line in stream:
            if '"RecordKind":"geometry"' in line and '"SubmissionAccepted":false' in line:
                event=json.loads(line)
                reason=event.get("InvalidReason")
                if reason:
                    refusals[event["Hand"],event["ObjectId"],event["FixedStepIndex"]].append(
                        (event["Finger"],reason))
                continue
            if not any(token in line for token in ('"kind":"skin"','"kind":"input"','"kind":"render"','"kind":"step_cost"','"kind":"capture_cost"',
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
    dt_by_step={r["step"]:r.get("dt") for r in inputs}
    if len(dt_by_step)!=len(inputs):
        raise ValueError(f"ambiguous input steps in {folder}")
    costs=step_costs(rows,dt_by_step)
    costs.update(render_intervals(rows))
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
        # A rejected sample on the cancellation step is a witness, not proof
        # that the rejection alone caused ownership loss.
        cancelled=[(r["FixedStepIndex"],refusals.get((hand,id,r["FixedStepIndex"]),[]))
                   for r in transitions if r["GraspTransition"]=="GraspCancelled"]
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
            **skin_intervals(all_rows,dt_by_step),**costs,decision_n=len(ages),decision_ms_p95=q(ages,.95),decision_ms_max=q(ages,1),
            cancellations_and_same_step_refusals=json.dumps(cancelled),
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
