"""Evidence-only replay audit. Reads the immutable visualOpen5 outputs, no Unity interaction."""
import csv, hashlib, json, math, collections
from pathlib import Path
out=Path(__file__).resolve().parent
src=out.parents[1]/'visualOpen5'
daily=src/'daily/PicoGrip'
windows=src/'windows'
digits=('thumb','index','middle','ring','little')
# XRHands storage indices, not XRHandJointID integer values. Wrist=0; palm=1.
chains=(range(2,6),range(6,11),range(11,16),range(16,21),range(21,26))
full=(1<<26)-1
budgets=(0,30,50,65)
expected={'Little':(25,), 'Thumb':(5,), 'Wrist':(0,), 'Whole':tuple(range(26))}
inputs={}
def digest(p):
    return hashlib.sha256(p.read_bytes()).hexdigest()
def read(p):
    inputs[str(p.relative_to(src))]=digest(p)
    return p.read_text(encoding='utf-8-sig')
def parse(p):
    return [json.loads(line) for line in read(p).splitlines() if line.strip()]
def require(test,context):
    if not test: raise ValueError(context)
def finite_pose(p):
    return all(math.isfinite(x) for part in ('position','rotation') for x in p[part].values()) and sum(x*x for x in p['rotation'].values())>1e-8
def validbits(x):
    require(len(x['tracked'])==len(x['valid'])==26,'joint count')
    return sum(1<<i for i,ok in enumerate(x['valid']) if ok and finite_pose(x['tracked'][i]))
def digitbits(bits):
    return sum(1<<i for i,chain in enumerate(chains) if all(bits & (1<<j) for j in chain))
def countmask(v): return sum((1<<i) for i in v)
def write(name,rows):
    with (out/name).open('x',encoding='utf-8-sig',newline='') as f:
        w=csv.DictWriter(f, fieldnames=list(rows[0]))
        w.writeheader()
        w.writerows(rows)
def surface_mask(row):
    normal=row['thumb']['normal']
    return countmask(i for i,key in enumerate(digits)
           if row[key]['measured'] and row[key]['candidate']==1 and row[key]['gapM']<.004
           and (i==0 or sum(normal[k]*row[key]['normal'][k] for k in 'xyz')<-.1))
def recorded_wrist(x,raw):
    return (x['wristValid'] and finite_pose(x['wrist']) and raw['valid'][0] and
            all(math.isclose(raw['tracked'][0][part][ax],v,rel_tol=1e-6,abs_tol=1e-6)
                for part in ('position','rotation') for ax,v in x['wrist'][part].items()))
base=read(src/'base.txt').strip()
require(not read(src/'tracked.patch') and base=='314a5228f5d49800c4d45804742926dae41627b5','source')
read(src/'generated.patch')
lookup=collections.defaultdict(list)
for path in sorted(windows.glob('*.executor.ndjson')):
    lookup[digest(path)].append(path)
frames=[];episodes=[];grid=[]
for kind,missing in expected.items():
 for attempt in (1,2,3):
    tag=kind+'-'+str(attempt)
    d=daily/tag
    result=read(d/'result.txt')
    require(all(s in result for s in ('source=SYNTHETIC_REPLAY','task=Pour','item=1','side=Left',f'case={kind} run={attempt}', 'normal=False')),tag)
    raw=parse(d/'synthetic-pair.jsonl')
    left=[r for r in raw if r['side']=='Left']
    right=[r for r in raw if r['side']=='Right']
    require(all(x['time']==y['time'] and x['frame']==y['frame'] for x,y in zip(left,right)) and len(left)==len(right),tag)
    bad=[i for i,r in enumerate(left) if validbits(r)!=full]
    require([left[i]['frame'] for i in bad]==[90,91,92] and all(validbits(right[i])==full for i in bad),tag)
    require(all(full^validbits(left[i])==countmask(missing) for i in bad),tag)
    r5=left[bad[0]-1:bad[-1]+2]
    pre,first,_,last,recovered=r5
    dms=1000*(recovered['time']-first['time'])
    ams=1000*(recovered['time']-pre['time'])
    # Match windows by byte-identical executor output; never correlate by filesystem mtime.
    execrows=parse(d/'executor.ndjson')
    exe_hash=digest(d/'executor.ndjson')
    matched=lookup[exe_hash]
    require(len(matched)>0 and len({p.name.split('-')[2] for p in matched})==1,tag)
    sources=[]
    for m in matched:
        inputs[str(m.relative_to(src))]=exe_hash
        p=m.with_name(m.name.removesuffix('.executor.ndjson')+'.jsonl')
        rows=parse(p)
        samples=[x for x in rows if x['phase']=='sample' and x['source']=='REPLAY' and x['task']=='Pour']
        # Overlapping event windows can include identical serializations in one file.
        # Collapse exact copies only. Conflicting records still fail the uniqueness audit.
        unique={json.dumps(x,sort_keys=True,allow_nan=False):x for x in samples}
        samples=list(unique.values())
        if all(sum(x['side']==side and x['received']==s['time'] for x in samples)==1 for s in r5 for side in (0,1)):
            sources.append((p,samples))

    require(len(sources)==1,tag)
    p,samples=sources[0]
    sides=[[next(x for x in samples if x['side']==side and x['received']==s['time']) for s in r5] for side in [0,1]]
    group,peer=sides
    a,b,_,_,c=group
    require(all(y['bound'] and y['validBinding'] and y['id']==2 and y['fresh'] and y['generation']==peer[0]['generation'] for y in peer),tag)
    require(all(group[i+1]['dyn']>group[i]['dyn'] for i in range(len(group)-1)),tag)
    require(a['bound'] and a['validBinding'] and a['accepted'] and a['eligible'] and a['id']==1,tag)
    # Reconstruct the target-specific confirmed set from edges, not the measured-nearby mask.
    down={}
    for q in samples:
        if q['side']!=0 or q['received']>pre['time']:continue
        for i,k in enumerate(digits):
            bit=1<<i
            if (q['up']|q['cancel'])&bit: down.pop(i,None)
            if q['down']&bit and q[k]['measured'] and q[k]['candidate']==1:down[i]=q['received']
    confirmed=a['mask'] & a['support'] & surface_mask(a) & countmask(down)
    require(confirmed==15 and a['support']==31,tag)
    required=1 | countmask(j for i,v in enumerate(chains) if confirmed&(1<<i) for j in v)
    require(b['cancel']==confirmed and b['action']=='GraspCancelled' and b['reason']=='OwnerCancelled',tag)
    require(c['fresh'] and c['count']==26 and c['sourceEpoch']==b['sourceEpoch']!=a['sourceEpoch'] and c['epoch']!=a['epoch'],tag)
    drop=[x for x in execrows if x['object_id']==1 and x['terminal']=='Cancelled']
    require(len(drop)==1,tag)
    e=drop[0]
    require(e['accepted'] and e['hand']=='Left' and e['source_epoch']==a['epoch'] and e['binding_generation']==a['generation'] and
            e['source_revision']==a['revision'] and e['command_type']=='Release' and a['record']<e['record_sequence']<=b['record'],tag)
    require(not any(x['object_id']==1 and x['event_type']=='command' and x['command_type']=='Attach' and x['record_sequence']>e['record_sequence'] for x in execrows),tag)
    ticks=parse(d/'trace.ndjson')
    # This trace's frame freezes on the last accepted stamp. Do not key raw samples by that field.
    ticks5=[t for t in ticks if pre['frame']<=t['frame']<=recovered['frame']]
    require(len(ticks5)==5 and [t['bound'] for t in ticks5]==[True,False,False,False,False],tag)
    require(all(t['other'] and t['secondGeneration']==peer[0]['generation'] for t in ticks5),tag)
    require(all(not x['fresh'] and x['revision']==a['revision'] and x['stamp']==a['stamp'] and not x['bound'] and not x['eligible'] and
                not x['accepted'] and not x['proposed'] and not any(x[k]['measured'] for k in digits) for x in group[1:-1]),tag)
    for s,x,y,t in zip(r5,group,peer,ticks5):
        bits=validbits(s)
        require(bits==x['bits'] and bits.bit_count()==x['count'] and digitbits(bits)==x['validDigits'],(tag,s['frame']))
        require(x['wristValid']==bool(bits & 1) and (not x['wristValid'] or recorded_wrist(x,s)),tag)
        require(t['revision']==x['revision'] and t['mask']==x['mask'] and t['bound']==x['bound'],tag)
        frames.append(dict(trial=tag,input_frame=s['frame'],received_s=s['time'],dyn=x['dyn'],trace_frame=t['frame'],
            accepted_stamp_s=x['stamp'],bits_hex=f"0x{bits:07X}",missing='|'.join(str(i) for i in range(26) if not (bits>>i)&1),
            valid_count=x['count'],validated_wrist=int(bool(bits&1)),palm_bit=int(bool(bits&2)),valid_digits=x['validDigits'],
            intact_previous_support=x['validDigits']&confirmed,required_input_present=int((bits&required)==required),
            observed_mask=x['mask'],near_mask=x['support'],measured=countmask(j for j,k in enumerate(digits) if x[k]['measured']),
            normal_checked_mask=surface_mask(x),fresh=x['fresh'],observation=x['observation'],cancel=x['cancel'],signal=x['signal'],
            revision=x['revision'],epoch=x['epoch'],source_epoch=x['sourceEpoch'],generation=x['generation'],
            bound=x['bound'],eligible=x['eligible'],proposed=x['proposed'],accepted=x['accepted'],right_generation=y['generation'],
            right_bound=y['bound'],right_revision=y['revision'],global_scored_steps=t['scoredSteps']))
    wrist=all(recorded_wrist(x,s) for x,s in zip(group[1:-1],r5[1:-1]))
    retained=all((digitbits(validbits(s))&confirmed)==confirmed for s in r5[1:-1])
    gate=bool(wrist and retained and all(x['focused'] and x['running'] for x in group))
    require(gate==(kind=='Little'),tag)
    reason={'Little':'prior_digits_and_wrist_valid','Thumb':'thumb_chain_incomplete','Wrist':'wrist_missing','Whole':'hand_lost'}[kind]
    episodes.append(dict(trial=tag,window=p.name,executor_sha256=exe_hash,raw_bad='90-92',
        last_down_frames='|'.join(digits[i]+'='+str(next(r['frame'] for r in left if r['time']==down[i])) for i in sorted(down)),
        confirmed=confirmed,near=a['support'],required_hex=f'0x{required:07X}',wrist_verified=wrist,all_prior_digits_valid=retained,
        first_gap_to_complete_ms=round(dms,6),last_accepted_to_complete_ms=round(ams,6),reason=reason,cancel_record=e['record_sequence'],
        epoch_change=f"{a['sourceEpoch']}->{b['sourceEpoch']}",valid_binding_on_return=c['validBinding'],
        active_right_generation=peer[0]['generation'],global_tick_delta=ticks5[-1]['scoredSteps']-ticks5[1]['scoredSteps']))
    for ms in budgets:
        grid.append(dict(trial=tag,budget_ms=ms,raw_gate=gate,reason=reason,
            gap_ms=round(dms,6),previous_ms=round(ams,6),partial_frames_before_deadline=sum((s['time']-first['time'])*1000<ms for s in r5[1:-1]),
            gap_budget_sufficient=ms>dms,prior_budget_sufficient=ms>ams,
            observation_from_first_bad=gate and ms>dms,observation_from_last_accepted=gate and ms>ams,
            contact_during_gap='UNKNOWN_NO_MEASUREMENTS',same_source_epoch=b['sourceEpoch']==a['sourceEpoch'],
            actual_binding_continued=all(x['bound'] and x['validBinding'] and x['generation']==a['generation'] for x in group)))
require((len(frames),len(episodes),len(grid))==(60,12,48),'counts')
write('frames.csv',frames);write('episodes.csv',episodes);write('budgets.csv',grid)
summary=[]
for ms in budgets:
    part=[x for x in grid if x['budget_ms']==ms]
    summary.append(dict(budget_ms=ms,trials=len(part),input_only_from_first_bad=sum(x['observation_from_first_bad'] for x in part),
        input_only_from_last_good=sum(x['observation_from_last_accepted'] for x in part),
        actually_continued=sum(x['actual_binding_continued'] for x in part)))
write('summary.csv',summary)
(out/'manifest.json').write_text(json.dumps({'base':base,'physical_test':'none','source':'visualOpen5 simulation output','sha256':inputs},indent=2),encoding='utf8')
print(summary)
print(collections.Counter(x['global_tick_delta'] for x in episodes))

