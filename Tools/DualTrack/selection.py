"""T06. O08 O10 O19. Independent target selection, tabletop dynamics and scoring."""
import dataclasses
import itertools
import random
import subprocess
import sys
from pathlib import Path
from .bench import choose
from .common import ROOT, Domain, require, save, table, digest, freeze
from .experiment import Follower, KNOTS, Prop, script, score

LANES={'A':-.065,'B':.065}
ISSUES=('nominal','offset','unconfirmed','ambiguous','wrong_gaze','wrong_confirmed',
        'removed','obstacle','cancel','override','late_packet','takeover')
MODES={'direct':0.,'limited':.25,'shared':.5,'checked':.5}


def follow(lane,issue,mode,seed):
    """Controller observes two cup locations. It has no access to the scored answer."""
    require(lane in LANES and issue in ISSUES and mode in MODES,'condition')
    rng=random.Random(seed)
    other='B' if lane=='A' else 'A'
    seen=LANES.copy()
    candidate=other if issue in ('wrong_gaze','wrong_confirmed') else lane
    confirmed=issue not in ('unconfirmed','wrong_gaze')
    if issue=='ambiguous':
        seen[other]=seen[lane]
    # Independent declared operator trajectory, expressed in world space.
    offset=(.018 if issue in ('offset','override','takeover') else .003)+rng.uniform(-.0005,.0005)
    path=tuple(dataclasses.replace(f,wrist=(*f.wrist[:2],f.wrist[2]+LANES[lane]+offset)) for f in script(seed=seed))
    objects={k:Prop('cup','T','cup') for k in LANES}
    for k,obj in objects.items():
        obj.position[2]=LANES[k]
        obj.state.object_id=k
    d=Domain('T')
    d.align('right',1)
    key=d.arm()
    robot=Follower(path[0].wrist)
    series={k:[] for k in LANES}
    trace=[]
    j=0
    held=None
    takeover=False
    previous=0.
    rejected=0
    for i in range(550):
        now=i*10
        if now==450 and issue=='removed':
            del seen[lane]
            del objects[lane]
        if issue in ('override','takeover') and now==(350 if issue=='override' else 2050):
            takeover=True
        obstacle=issue=='obstacle' and now>=2250
        cancel=issue in ('cancel','late_packet') and now>=2250
        batch=[]
        while j<len(path) and path[j].received<=now:
            batch.append(path[j])
            j+=1
        share=0. if takeover else MODES[mode]
        if d.terminal is None:
            if cancel or obstacle or candidate not in seen:
                d.stop(now,'cancel' if cancel else 'obstacle' if obstacle else 'removed',bool(held),not held)
            elif not confirmed or len(set(seen.values()))!=len(seen):
                d.stop(now,'no_confirmation' if not confirmed else 'ambiguous')
            elif mode=='checked' and batch and not takeover:
                # A candidate variant guards the bisector of the observed lanes.
                # A tie is ambiguous. Never choose a replacement on the user's behalf.
                z=batch[-1].wrist[2]
                if any(abs(point-z)<=abs(seen[candidate]-z) for k,point in seen.items() if k!=candidate):
                    d.stop(now,'operator_conflict',bool(held),not held)
        if d.terminal:
            if issue=='late_packet':
                before=d.count
                require(d.accept(key,now+100,[path[0]]) is None and d.count==before,'old_packet')
                rejected+=1
            trace.append(dict(ms=now,operator=None,correction_m=0.,target=None,model=robot.x.copy(),
                candidate=candidate,confirmed=confirmed,takeover=takeover,owner=held,stop=d.terminal['reason']))
            break
        f=d.accept(key,now,batch,bool(held),not held)
        require(f is not None,'missing_authority')
        # Limit correction and its slew. Rebase at takeover and interpolate out the prior correction.
        z=f.wrist[2]
        point=choose(seen,candidate,confirmed,z,share=share)
        require(point is not None,'bad_choice')
        requested=(point-z)*min(1.,max(0.,(5400-now)/600))
        previous+=max(-.0004,min(.0004,requested-previous))
        command=dataclasses.replace(f,wrist=(*f.wrist[:2],z+previous))
        target,model,_,_=robot.step(command,.01)
        owners=[]
        for name,prop in objects.items():
            pads,supported,slip=prop.step(i,model,.01,'')
            state=prop.state
            if state.owner:
                owners.append(name)
            # Evaluate within each fixed lane, retaining the full world coordinates separately.
            p=prop.position.copy()
            p[2]-=LANES[name]
            q=model.copy()
            q[2]-=LANES[name]
            series[name].append(dict(ms=now,model=q,position=p,owner=state.owner,pads=pads,
                table=supported,released=state.release==state.epoch and state.epoch>0,settle_ms=state.stable*10,
                stop=None,fault=state.fault,slip_m=slip))
        require(len(owners)<=1,'two_cups_one_hand')
        held=owners[0] if owners else None
        trace.append(dict(ms=now,operator=f.wrist,correction_m=previous,target=target,model=model,
                          candidate=candidate,confirmed=confirmed,takeover=takeover,owner=held,stop=None))
    if d.terminal is None:
        d.stop(5490,'finished',bool(held),not held)
    require(len(d.audit)==1,'duplicate_stop')
    return dict(lane=lane,issue=issue,mode=mode,seed=seed,trace=trace,objects=series,
                terminal=d.terminal,commands=d.count,rejected=rejected,input_hash=freeze(path)['hash'])


def evaluate(result,answer):
    rows=result['trace']
    chosen=rows[0]['candidate']
    active=[x for x in rows if x['target'] is not None]
    wrong=answer!=chosen
    samples=result['objects'][answer]
    done,events,reason,ms=score(samples) if samples else (False,[],None,None)
    if result['terminal']['reason']!='finished':
        done=False
        reason=result['terminal']['reason']
        ms=result['terminal']['ms']
    acquired=next((r['owner'] for r in rows if r['owner']),None)
    return dict(lane=result['lane'],mode=result['mode'],seed=result['seed'],issue=result['issue'],
        input_hash=result['input_hash'],command_hash=digest([x['target'] for x in rows]),
        selection=chosen,confirmed=rows[0]['confirmed'],correct_selection=not wrong,
        wrong_aid=wrong and any(abs(x['correction_m'])>1e-9 for x in active),
        acquired=acquired,wrong_pick=acquired is not None and acquired!=answer,
        peak_correction_m=max(abs(x['correction_m']) for x in rows),
        override=any(r['takeover'] for r in rows),commands=result['commands'],rejected=result['rejected'],
        physical_task=done,completed=done and not wrong and acquired==answer,events=events,
        reason='wrong_target' if wrong and active else reason,first_ms=0 if wrong and active else ms)


def suite(out):
    require(not out.is_relative_to(ROOT) and not out.exists(),'external_only')
    out.mkdir(parents=True)
    rows=[]
    revision=subprocess.check_output(['git','rev-parse','HEAD'],cwd=ROOT,text=True).strip()
    for lane,issue,seed in itertools.product(LANES,ISSUES,(93107,93108,93109,94831,94832,94833)):
        originals=[]
        for mode in MODES:
            data=follow(lane,issue,mode,seed)
            row=evaluate(data,lane)
            originals.append(row['input_hash'])
            require(row['command_hash']==evaluate(data,'B' if lane=='A' else 'A')['command_hash'],'label_dependency')
            rows.append(dict(revision=revision,partition='held_out' if seed>=94831 else 'original',**row))
            if seed==93107:
                save(out/f'{lane}-{issue}-{mode}.json',data)
        require(len(set(originals))==1,'unpaired')
    table(out/'selection.csv',rows)
    pairs=[]
    for i in range(0,len(rows),len(MODES)):
        group={r['mode']:r for r in rows[i:i+len(MODES)]}
        first=group['shared']
        other=group['checked']
        pairs.append(dict(lane=first['lane'],partition=first['partition'],issue=first['issue'],seed=first['seed'],
            input_hash=first['input_hash'],new_success=not first['completed'] and other['completed'],
            lost_success=first['completed'] and not other['completed'],
            wrong_prevented=first['wrong_aid'] and not other['wrong_aid'],changed=first['command_hash']!=other['command_hash'],
            first_ms=other['first_ms'] if first['command_hash']!=other['command_hash'] else None))
    table(out/'guard.csv',pairs)
    print(len(rows),sum(x['completed'] for x in rows),sum(x['wrong_aid'] for x in rows))


if __name__=='__main__':
    suite(Path(sys.argv[1]).resolve())
