"""Eye 01. Local-only matched-ray audit. Standard library, Python 3.10+."""
import argparse, bisect, csv, math, statistics as st, re
from pathlib import Path
from collections import defaultdict, Counter

ARMS = 'ABCDSX'   # S is strong EMA sensitivity analysis, X exploratory
def meta(s):
    return dict(x.split('=',1) for x in s.split(';') if '=' in x)

def vec(r,p):
    v=tuple(float(r[p+c]) for c in 'xyz')
    if not all(map(math.isfinite,v)): raise ValueError('nonfinite vector')
    return v

def sub(x,y): return tuple(a-b for a,b in zip(x,y))
def dot(x,y): return sum(a*b for a,b in zip(x,y))
def unit(x):
    n=math.hypot(*x)
    if not n>1e-9 or not math.isfinite(n): raise ValueError('bad direction')
    return tuple(v/n for v in x)
def angle(x,y):
    return math.degrees(math.acos(min(1,max(-1,dot(unit(x),unit(y))))))

def rotate(q, d):
    x,y,z,w=q
    # Quaternion-vector multiplication without a third-party math dependency.
    def cross(a,b):
        return tuple(a[(i+1)%3]*b[(i+2)%3]-a[(i+2)%3]*b[(i+1)%3] for i in range(3))
    v=cross(q,d)
    return tuple(i+2*(w*j+k) for i,j,k in zip(d,v,cross(q,v)))

def corrected(raw,r,m):
    x,y,z,w=unit(tuple(float(r['head_q'+c]) for c in 'xyzw'))
    dx,dy,dz=rotate((-x,-y,-z,w),raw)
    if dz<.6: return raw
    a,b,c,d,e,f=map(float,m['affine'].split('|'))
    return unit(rotate((x,y,z,w),(a*dx/dz+b*dy/dz+c,d*dx/dz+e*dy/dz+f,1)))

def smooth(old,d,dt,hz):
    if old is None or not 0<dt<=.15: return d
    a=1/(1+1/(2*math.pi*hz*dt))
    theta=math.radians(angle(old,d))
    if theta<1e-6:return d
    return unit(tuple(u*math.sin((1-a)*theta)+v*math.sin(a*theta) for u,v in zip(old,d)))

def mean(values): return st.fmean(values) if values else None
def p95(values): return sorted(values)[math.ceil(len(values)*.95)-1] if values else None
def rms(values): return math.sqrt(mean([x*x for x in values])) if values else None
def ratio(n,d): return n/d if d else None

def lag(series):
    # Matched support for 0..500 ms. Interpolate targets only within one valid span.
    # Constant offsets removed to avoid confusing calibration bias with lag.
    if len(series)<35:return None
    ts=[s[0] for s in series]
    use=[i for i,s in enumerate(series) if s[0]-s[3]>=.50 and i>0]
    if len(use)<25 or ts[-1]-ts[0]<1.5:return None
    if max(angle(series[0][1],s[1]) for s in series)<2:return None
    if max(angle(series[0][2],s[2]) for s in series)<1:return None
    costs=[]
    for ms in range(0,501,10):
        res=[]
        for i in use:
            at=ts[i]-ms/1000
            j=max(0,bisect.bisect_right(ts,at)-1)
            if ts[j]+1e-9<series[i][3]:j+=1
            k=min(j+1,i)
            f=(at-ts[j])/(ts[k]-ts[j]) if k!=j else 0
            d=tuple(x+f*(y-x) for x,y in zip(series[j][1],series[k][1]))
            res.append(sub(series[i][2],d))
        costs.append(sum(st.pvariance(col) for col in zip(*res)))
    i=costs.index(min(costs))
    return None if i==50 or max(costs)-min(costs)<1e-9 else i*10

def parse(path):
    with open(path,encoding='utf-8-sig',newline='') as f:rows=list(csv.DictReader(f))
    if not rows or rows[0]['event']!='begin' or rows[0]['task']!='Eye01':raise ValueError('not Eye01')
    m=meta(rows[0]['result'])
    if m['origin'] not in ('Synthetic','Live','Replay') or not re.fullmatch('P[0-9]{3,6}',m['participant']):raise ValueError('source/alias')
    if m['origin']=='Live' and any(r['status']=='Synthetic' for r in rows):raise ValueError('source mismatch')
    tr=[];last=-math.inf;seq=0;clock=-math.inf;cur=None
    for r in rows:
        p=meta(r['result']);t=float(r['time_s'])
        if t<clock or not math.isfinite(t):raise ValueError('time regression')
        clock=t
        if r['event']=='trial':
            if cur and cur['end'] is None:raise ValueError('unfinished trial')
            if int(p['trial'])!=len(tr):raise ValueError('trial order')
            cur=dict(p,start=t,end=None,expected=r['expected_id'],data=[],confirm=[],duplicates=0,reordered=0)
            tr.append(cur)
        elif r['event'] in ('trial_end','sample','confirm'):
            if not cur or p['trial']!=cur['trial'] or cur['end'] is not None:raise ValueError('trial boundary')
            if r['event']=='trial_end':cur['end']=t;continue
            if r['event']=='confirm':
                cur['confirm'].append((t,r['target_id']));continue
            seq+=1
            if int(p['seq'])!=seq or r['source']!='OpenXREye':raise ValueError('sequence or source')
            stamp=float(r['source_time_s'] or 'nan')
            valid=p.get('quality')!='invalid' and r['valid']=='1' and r['head_tracked']=='1' and math.isfinite(stamp)
            if not valid:
                cur['data'].append((t,None,None,None));continue
            if stamp<=last:
                cur['duplicates' if stamp==last else 'reordered']+=1;continue
            last=stamp
            target=unit(sub(vec(r,'stimulus_'),vec(r,'origin_')))
            rays={}
            for a in ARMS:
                parts=p[a].split('|')
                d=unit(tuple(map(float,parts[:3])))
                if a=='A' and angle(d,vec(r,'dir_'))>.001:raise ValueError('raw mismatch')
                if a=='D' and angle(d,rays['C'][0])>.001:raise ValueError('lock moved ray')
                if not math.isfinite(float(parts[3])) or abs(angle(target,d)-float(parts[3]))>.05:raise ValueError('target error mismatch')
                rays[a]=(d,parts[6],int(parts[7]),parts[8])
            if m.get('app_calibration')=='affine12':
                b=corrected(rays['A'][0],r,m)
                if angle(b,rays['B'][0])>.005:raise ValueError('affine mismatch')
                rays['B']=(b,*rays['B'][1:])
            cur['data'].append((t,stamp,target,rays))
    m['complete']=bool(rows[-1]['event']=='end' and meta(rows[-1]['result']).get('reason')=='complete')
    return m,tr

def trial_stats(q,arm):
    errors=[];steps=[];series=[];events=[];recovery=[];off=None;lost=0;prev=None;last=None
    fallback=valid=0;seen=set();maxdiff=0
    for t,s,target,rays in q['data']:
        if s is None:
            if prev is not None:lost+=1;off=t
            prev=None;last=None
            continue
        d,hit,used,why=rays[arm]
        seen.add(used);fallback+=int(bool(why))
        if hit:events.append((t,hit))
        valid+=1
        if off is not None:recovery.append(t-off);off=None
        if prev is not None and s-last>.15:lost+=1;prev=None
        if prev is None:start=s
        if arm in 'CDS':
            calc=smooth(prev,rays['B'][0],s-last if last is not None else 0,1.5 if arm=='S' else 6)
            maxdiff=max(maxdiff,angle(calc,d))
            if maxdiff>.06:raise ValueError('causal filter mismatch')
            d=calc
        eligible=q['kind']!='static' or t-q['start']>=.35
        if eligible:
            errors.append(angle(target,d))
            if q['kind']=='static' and prev is not None and len(errors)>1:steps.append(angle(prev,d))
            if q['kind']=='dynamic':series.append((s,target,d,start))
        prev=d;last=s
    total=len(q['data'])
    row=dict(trial=q['trial'],kind=q['kind'],position=q['position'],zone=q['zone'],block=q['block'],
             arm=arm,active=arm==q['arm'],mask='|'.join(map(str,sorted(seen))),fallback=fallback,
             observations=total,updates=valid,invalid=total-valid,valid_rate=ratio(valid,total),
             duplicates=q['duplicates'],out_of_order=q['reordered'],losses=lost,recovery_s=mean(recovery),
             recovered=len(recovery),angle_n=len(errors),mean_deg=mean(errors),p95_deg=p95(errors),
             step_rms_deg=rms(steps),lag_ms=lag(series),replay_max_deg=maxdiff if valid and arm in 'CDS' else None,
             complete=q['end'] is not None)
    return row,errors,steps,recovery,events

def behavioral(trials):
    select=[x for x in trials if x[0]['kind']=='select' and x[0]['end'] is not None]
    observe=[x for x in trials if x[0]['kind']=='observe' and x[0]['end'] is not None]
    first=wrong=miss=0;times=[]
    for q,events in select:
        correct=[t-q['start'] for t,h in events if h==q['expected']]
        first+=int(bool(events) and events[0][1]==q['expected'])
        wrong+=int(any(h!=q['expected'] for t,h in events))
        if not correct:miss+=1
        else:times.append(correct[0])
    n=len(select);false=sum(len(e) for _,e in observe)
    seconds=sum(q['end']-q['start'] for q,e in observe)
    return dict(trials=n,first_correct=ratio(first,n),wrong_rate=ratio(wrong,n),miss_rate=ratio(miss,n),
                failures=miss if n else None,time_correct_s=mean(times),observe_s=seconds,
                false_events=false if seconds else None,false_per_min=ratio(false*60,seconds))

def contacts(path):
    with open(path,encoding='utf-8-sig',newline='') as f:
        for r in csv.DictReader(f):
            if r['event']!='intent_before_contact':continue
            m=meta(r['result'])
            if 'fusion' not in m:continue
            lead=float(m['lead_observed_s']) if m.get('lead_observed_s') else None
            if lead is not None and m.get('cut_s') and abs(float(r['time_s'])-float(m['cut_s'])-lead)>.00001:
                raise ValueError('inconsistent precontact clock')
            for key in ('hand_only','eye_only','fusion'):
                pred=m[key]
                if key!='hand_only' and r['source']!='OpenXREye' and pred!='-':
                    raise ValueError('non-eye source cannot predict gaze')
                if pred!='-' and (lead is None or not .09999<=lead<=.15001):raise ValueError('post-contact prediction')
                yield dict(session=path.stem,trial=m['episode_id'],source=r['source'],hand_source=r['hand_source'],
                           hand=r['hand'],model=key,state='abstain' if pred=='-' else 'uncertain' if pred=='?' else
                           'hit' if pred==r['object_id'] else 'miss',lead_s=lead if pred not in '-?' else None)

def write(dest,name,rows):
    if not rows:return
    with open(dest/(name+'.csv'),'w',encoding='utf-8-sig',newline='') as f:
        out=csv.DictWriter(f,fieldnames=list(rows[0]));out.writeheader()
        for r in rows:out.writerow({k:round(v,6) if isinstance(v,float) else v for k,v in r.items()})

def analyze(files,dest):
    dest.mkdir(parents=True,exist_ok=True)
    per=[];zones=[];index=[];hands=[];sessions=set()
    tasks=defaultdict(list);fresh=defaultdict(list)
    if len({p.resolve() for p in files})!=len(files):raise ValueError('duplicate file')
    for path in files:
        if path.name.startswith('GraspGaze'):
            hands.extend(contacts(path));continue
        m,tr=parse(path)
        if m['session'] in sessions:raise ValueError('duplicate session')
        sessions.add(m['session'])
        core={k:m[k] for k in ('origin','participant','session','build','order')}
        actual=defaultdict(list)
        masks={'A':'16','B':'17','C':'19','D':'31'}
        clean=True
        for q in tr:
            for arm in ARMS:
                row,errors,steps,rec,events=trial_stats(q,arm)
                per.append({**core,**row})
                if arm in masks and (row['mask']!=masks[arm] or row['fallback']):
                    clean=False
                if q['kind']=='static':
                    fresh[(tuple(core.values()),q['zone'],arm)].append((row,errors,steps,rec))
                if q['kind'] in ('select','observe'):
                    tasks[(m['origin'],m['participant'],arm,'shadow')].append((q,events))
                    if arm==q['arm']:
                        if m['origin']=='Live' and events!=q['confirm']:raise ValueError('unmatched confirmation')
                        actual[arm].append((q,events))
        eligible=(m['origin']=='Live' and clean and m['complete'] and m.get('app_calibration')=='affine12'
                  and m.get('order') in ('AD','DA') and m.get('eye_permission')=='granted'
                  and m.get('dwell_s')=='0.8' and m.get('board_m')=='1.8'
                  and [q['kind'] for q in tr]==['static']*12+['dynamic']*5+['select','observe']*18
                  and all(q['block']==str(1+i//18) for i,q in enumerate(tr[17:]))
                  and all(q['mask']==masks[q['arm']] for q in tr[17:]) and m['protocol']=='AD' and m.get('blind')=='True'
                  and m.get('strict_pass')=='1' and m.get('partial_validation')=='0'
                  and len(tr)==53 and all(q['end'] is not None for q in tr)
                  and all(len(actual[a])==18 for a in 'AD')
                  and all(q['arm']==m['order'][int(q['block'])-1] for q in tr[17:]))
        if eligible:
            if any(x['participant']==m['participant'] and x['eligible'] for x in index):
                raise ValueError('choose one preregistered crossover per participant')
            for i in range(17,35):
                if any(tr[i][k]!=tr[i+18][k] for k in ('kind','position','expected')):
                    raise ValueError('unmatched crossover')
        for arm,v in actual.items():
            tasks[(m['origin'],m['participant'],arm,'active' if eligible else 'pilot')].extend(v)
        index.append({**core,'device':m['device_model'],'source_file':path.name,'protocol':m['protocol'],
                      'complete':m['complete'],'eligible':eligible,'video_ref':'','sync_s':'','review':''})
    for (core,zone,arm),data in fresh.items():
        rows,err,step,rec=zip(*data)
        count=sum(r['observations'] for r in rows);n=sum(r['updates'] for r in rows)
        e=sum(err,[])
        zones.append(dict(zip(('origin','participant','session','build','order'),core))|
                     dict(zone=zone,arm=arm,n=len(e),mean_deg=mean(e),p95_deg=p95(e),
                          step_rms_deg=rms(sum(step,[])),updates=n,observations=count,valid_rate=ratio(n,count),
                          losses=sum(r['losses'] for r in rows),recovery_s=mean(sum(rec,[])),
                          fallback=sum(r['fallback'] for r in rows)))
    behavior=[];pairs=[];effects=[]
    metrics=('first_correct','wrong_rate','miss_rate','false_per_min','time_correct_s','failures')
    def delta(x,y):
        return {k:y[k]-x[k] if y[k] is not None and x[k] is not None else None for k in metrics}
    for (origin,person,arm,mode),v in tasks.items():
        behavior.append(dict(origin=origin,participant=person,arm=arm,mode=mode,**behavioral(v)))
    for (src,p,a,mode),v in list(tasks.items()):
        if a!='A' or not (mode=='active' or mode=='shadow' and src!='Live'):continue
        x=behavioral(v);y=behavioral(tasks[src,p,'D',mode])
        pairs.append(dict(origin=src,participant=p,mode=mode,**{
            'D_minus_A_'+k:z for k,z in delta(x,y).items()}))
    for (src,p,a,mode),v in tasks.items():
        if a!='A' or mode!='shadow':continue
        for left,right in ('AB','BC','CD','CS'):
            x=behavioral(tasks[src,p,left,mode])
            y=behavioral(tasks[src,p,right,mode])
            effects.append(dict(origin=src,participant=p,mode=mode,contrast=right+'-'+left,**delta(x,y)))
    # Equal weight per paired participant. No frame-level confidence claims.
    group=[]
    for src in sorted(set(p['origin'] for p in pairs)):
        pp=[p for p in pairs if p['origin']==src and (src=='Live' or p['mode']=='shadow')]
        if not pp:continue
        allocation={x['participant']:x['order'] for x in index if x['eligible']}
        for key in pp[0]:
            if not key.startswith('D_minus'):continue
            d=[r[key] for r in pp if r[key]!=None]
            orders=Counter(allocation.get(r['participant']) for r in pp if r[key]!=None)
            balanced=orders['AD']==orders['DA'] and orders['AD']>0
            group.append(dict(origin=src,metric=key,n=len(d),mean_delta=mean(d),
                              scope='paired' if src=='Live' and balanced and len(d)>1 else 'debug_only'))
    handsummary=[]
    for s in {(r['session'],r['hand'],r['model'],r['hand_source'],r['source']) for r in hands}:
        cols=('session','hand','model','hand_source','source')
        selected=[r for r in hands if tuple(r[c] for c in cols)==s]
        c=Counter(r['state'] for r in selected)
        handsummary.append(dict(zip(cols,s))|dict(n=len(selected),hit_rate=c['hit']/len(selected),
            miss=c['miss'],abstain=c['abstain'],uncertain=c['uncertain'],
            lead_s=mean([r['lead_s'] for r in selected if r['lead_s'] is not None])))
    contrasts=[]
    for i in range(0,len(per),len(ARMS)):
        chunk=per[i:i+len(ARMS)]
        for a,b in zip(chunk[:3],chunk[1:4]):
            contrasts.append({k:a[k] for k in ('origin','participant','session','trial','position','kind','zone')}|
                dict(contrast=b['arm']+'-'+a['arm'],fallback=bool(a['fallback'] or b['fallback']))|
                {k:b[k]-a[k] if a[k]!=None and b[k]!=None else None
                 for k in ('mean_deg','p95_deg','step_rms_deg','lag_ms')})
    for name,rows in [('behavior_contrasts',effects),('contrasts',contrasts),('by_position',per),('by_zone',zones),('selection',behavior),('paired',pairs),
                      ('group',group),('video_index',index),('precontact',hands),('by_hand',handsummary)]:
        write(dest,name,rows)
    return per,zones,behavior,pairs

if __name__=='__main__':
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('files',type=Path,nargs='+')
    ap.add_argument('-o',type=Path,required=True)
    args=ap.parse_args()
    if args.o.exists() and any(args.o.glob('*.csv')):
        ap.error('Choose a new output directory to preserve prior tables and video annotations')
    analyze(args.files,args.o)
