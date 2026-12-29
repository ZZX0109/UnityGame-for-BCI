"""Independent low-order desk worlds. R4 cup dimensions, wrap mask and 20-step settling.
This contact proxy never writes Unity poses. The native PhysX evaluation is a separate suite.
"""
import bisect
import dataclasses as dc
import math
import random
from .common import (Contact, Domain, Sample, OBJECTS, HZ, TIMEOUT, digest, freeze,
                     pose, require, schedule, save, table)

# Horizontal transfer, elevation above the table and depth in metres. Input is
# a reference for the grip centre, not the contact solver's object position.
KNOTS=((0,-.07,.05,.03,0.),(600,0,0,0,0.),(925,0,0,0,.79),
       (1400,0,0,0,.79),(1900,0,.065,0,.79),(2150,0,.065,0,.79),
       (2800,.096,.065,0,.79),(3100,.096,.065,0,.79),(3650,.096,0,0,.79),
       (4100,.096,0,0,.79),(4400,.096,0,0,0.),(4750,.096,0,0,0.),(5400,.16,.06,.02,0.))


# Matched to the original clutch window and 5.5 s horizon. During the hold
# the operator moves off-axis and re-grips with a 6 mm reference offset.
# Translation to the destination is new input, issued only after release.
# No queued or interpolated pre-clutch commands reach the follower.
RESUME_KNOTS=KNOTS[:5]+(
    (2050,0,.065,0,.79),(2450,0,.065,.018,.79),(2875,0,.065,.006,.79),
    (3525,.096,.065,.006,.79),(3650,.096,.065,.006,.79),(4200,.096,0,.006,.79),
    (4475,.096,0,.006,.79),(4775,.096,0,.006,0.),(4900,.096,0,.006,0.),
    (5425,.16,.06,.026,0.))


def script(side='right',fault='',seed=17,delay=0,loss=0.,stop_at=2250):
    rnd=random.Random(seed)
    knots=RESUME_KNOTS if fault=="clutch_resume" else KNOTS
    times=[p[0] for p in knots]
    seq=0
    for ms in range(0,5500,25):
        if fault=='stream' and ms>=stop_at or loss and rnd.random()<loss:
            continue
        k=min(len(knots)-1,bisect.bisect_right(times,ms))
        a,b=knots[k-1:k+1]
        f=min(1.,(ms-a[0])/(b[0]-a[0]))
        f=f*f*(3-2*f)
        x,y,z,g=[u+(v-u)*f for u,v in zip(a[1:],b[1:])]
        if fault=='empty':
            z+=.09
        if fault=='early' and ms>=stop_at:
            g=0.
        event='CLOSE' if g>.05 else 'OPEN'
        if fault=='stop' and ms==stop_at:
            event='STOP'
        if fault=='rest':
            event='REST'
        wrong=fault=='side' and ms>=stop_at
        yield Sample(seq,ms,ms+delay,(x,y,z),pose(g),event,True,
                     side=('left' if side=='right' else 'right') if wrong else side,
                     conflict=fault=='conflict',valid=not(fault=='invalid' and ms>=stop_at),
                     clutch=fault in ('clutch','clutch_resume') and 2050<=ms<=2850)
        seq+=1


def limit(x,low,high):
    return min(high,max(low,x))


class Patient:
    def __init__(self,start,policy,strength):
        require(policy in ('none','fixed','need','need_slew','passive'),'R_policy')
        self.x=list(start)+[0.]*5
        self.policy=policy
        self.strength=strength
        self.last=self.x.copy()
        self.stalled=[0]*8

    def step(self,f,dt):
        desired=list(f.wrist)+list(f.controls[::4])
        aid=[];active=[]
        for i,(goal,value) in enumerate(zip(desired,self.x)):
            err=goal-value
            effort=err*min(1.,max(0.,self.strength)) if self.policy!='passive' else 0.
            stalled=abs(effort)>1e-6 and abs(value-self.last[i])<abs(err)*.12
            self.stalled[i]=self.stalled[i]+1 if stalled else 0
            gain={'none':0.,'fixed':.28,'passive':1.,'need':.55 if self.stalled[i]>=5 else 0.,
                  'need_slew':.55 if self.stalled[i]>=5 else 0.}[self.policy]
            extra=err*gain if (effort*err>0 or self.policy=='passive') else 0.
            # Bound tracking increments by the observed input slew in the desk proxy.
            # The unconstrained need policy remains a separate retained comparison.
            if self.policy=='need_slew' and i<3:
                extra=math.copysign(min(abs(extra),max(0.,.16/18-abs(effort))),extra)
            self.last[i]=value
            self.x[i]+=limit((effort+extra)*18*dt,-abs(err),abs(err))
            aid.append(extra)
            active.append(effort)
        return desired,self.x.copy(),active,aid


class TimedPatient(Patient):
    """R only. Active intent is an input, not a label obtained from the object or scorer."""
    def __init__(self,start,strength,*,progress_rate=12.,observe=False):
        self.observe=observe
        self.previous_dt=None
        self.progress_rate=progress_rate
        super().__init__(start,'none',strength)
        self.gain=[0.]*8
        self.elapsed=[0.]*8
        self.goal=self.x.copy()
        self.closed=False
        self.holding=False

    def step(self,f,dt):
        require(.001<=dt<=.05,'step')
        wanted=[*f.wrist,*f.controls[::4]]
        active=[];aid=[]
        withdrawing=self.closed and f.command=='OPEN'
        permitted=f.valid and f.decision and f.confirmed and f.confidence>=.5 and not f.conflict
        if f.command=='CLOSE':
            self.closed=True
        for i,(target,value) in enumerate(zip(wanted,self.x)):
            err=target-value
            effort=err*self.strength
            interval=self.previous_dt if self.observe and self.previous_dt else dt
            progress=(value-self.last[i])*math.copysign(1.,err)/interval
            slow=progress<abs(err)*self.progress_rate
            reverse=(target-self.goal[i])*err<0.
            opening=i>=3 and (target<value or f.command=='OPEN')
            valid=permitted and not (withdrawing or reverse or opening) and self.strength>0
            threshold=.001 if i<3 else .008
            if self.gain[i]>0:threshold*=.6
            eligible=abs(err)>threshold and slow
            # Estimate only on unassisted, same-direction observations. Never
            # use the synthetic strength, upcoming samples or expected result.
            prior_error=self.goal[i]-self.last[i]
            if (self.observe and self.previous_dt and self.gain[i]==0. and
                    prior_error*err>0. and abs(prior_error)>1e-9):
                observed=(value-self.last[i])/(self.previous_dt*prior_error)
                if observed>=8.5:eligible=False
            self.elapsed[i]=self.elapsed[i]+dt if eligible and valid else 0.
            limit_gain=.55 if not self.holding else .36
            ramp=limit_gain if self.elapsed[i]>=.05-1e-10 or (self.gain[i]>0 and eligible) else 0.
            self.gain[i]=(self.gain[i]+limit(ramp-self.gain[i],-9*dt,5.5*dt)) if valid else 0.
            extra=err*self.gain[i]
            if i<3:
                extra=math.copysign(min(abs(extra),max(0.,.16/18-abs(effort))),extra)
            self.last[i]=value
            self.x[i]+=limit((effort+extra)*18*dt,-abs(err),abs(err))
            active.append(effort);aid.append(extra)
        self.previous_dt=dt
        self.goal=wanted
        return wanted,self.x.copy(),active,aid


class Follower:
    def __init__(self,start):
        self.x=list(start)+[0.]*5
        self.offset=[0.]*3
        self.clutched=False
        self.resume_seq=None
        self.goal=self.x.copy()
        self.takeovers=0

    def step(self,f,dt):
        if f.clutch:
            self.clutched=True
        else:
            if self.clutched:
                self.takeovers+=1
                self.offset=[v-u for v,u in zip(self.x,f.wrist)]
                self.clutched=False
                self.goal=self.x.copy()
                self.resume_seq=f.seq
            elif self.resume_seq is None or f.seq>self.resume_seq:
                # A 40 Hz sample spans several 100 Hz ticks. The release
                # sample is a new reference only, never an action on tick two.
                self.goal=[limit(x+d,-.25,.25) for x,d in zip(f.wrist,self.offset)]+list(f.controls[::4])
        for i,(a,b) in enumerate(zip(self.goal,self.x)):
            speed=.35 if i<3 else 4.
            self.x[i]+=limit((a-b)*22,-speed,speed)*dt
        return self.goal.copy(),self.x.copy(),None,None


class Prop:
    def __init__(self,kind,mode,grip):
        self.width,self.height,self.mass,self.mu=OBJECTS[kind]
        require(grip in ('cup','opposed'),'grip')
        self.span=.036 if grip=='cup' else .058
        self.preload=.63 if grip=='cup' else (.061-self.width/2+.001)/self.span
        self.state=Contact(kind)
        self.position=[0.,0.,0.]
        self.v=[0.]*3
        self.actor=mode
        self.offset=None

    def step(self,i,model,dt,problem):
        hand=model[:3]
        d=math.dist(hand,self.position)
        pads=0
        for finger,closure in enumerate(model[3:]):
            radius=.061-self.span*closure
            if d<.014 and radius<=self.width/2+.001:
                pads|=1<<finger
        if problem=='graze':
            pads &= 1
        mu=0. if problem=='friction' else self.mu
        before=self.state.owner
        slip=0.
        if before:
            target=[x+b for x,b in zip(hand,self.offset)]
            slip=max(0.,math.dist(self.position,target)-.005)
            if pads and mu>0:
                # Damped compliant constraint. Integrate acceleration, then unilateral table reaction.
                for j in range(3):
                    self.v[j]+=dt*(1900*(target[j]-self.position[j])-76*self.v[j])
            else:
                self.v[1]-=9.81*dt
        else:
            self.v[1]-=9.81*dt
        for j in range(3):
            self.position[j]+=self.v[j]*dt
        if self.position[1]<=0:
            self.position[1]=0.
            self.v[1]=0.
            if not before:
                self.v[0]*=.45
                self.v[2]*=.45
        on_table=self.position[1]<=.0001 and abs(self.v[1])<.005
        self.state.observe(i,self.actor,pads,problem!='unknown',on_table,
                           max(model[3:])<self.preload,False,slip,math.hypot(*self.v),mu)
        if not before and self.state.owner:
            self.offset=[v-u for u,v in zip(hand,self.position)]
        return pads,on_table,slip


def score(rows,goal=.096):
    # Deliberately independent from the controller. No target region in either step().
    events=[]
    def mark(name,r):
        events.append([name,r['ms']])
    for r in rows:
        if r['stop'] or r['fault']:
            return False,events,r['stop'] or r['fault'],r['ms']
        step=len(events)
        if step==0: mark('calibrated',r)
        elif step==1 and math.dist(r['model'][:3],r['position'])<.045: mark('approach',r)
        elif step==2 and max(r['model'][3:])>.15: mark('preshape',r)
        elif step==3 and r['pads']: mark('contact',r)
        elif step==4 and r['owner']: mark('stable',r)
        elif step==5 and r['owner'] and r['position'][1]>.015 and not r['table']: mark('lift',r)
        elif step==6 and r['owner'] and r['position'][0]>.04 and not r['table']: mark('carry',r)
        elif step==7 and r['owner'] and r['table'] and abs(r['position'][0]-goal)<.01: mark('support',r)
        elif step==8 and r['released'] and not r['owner'] and r['table']: mark('release',r)
        elif step==9 and r['settle_ms']>=400 and math.dist(r['model'][:3],r['position'])>.04:
            mark('withdraw',r)
    done=len(events)==10 and rows[-1]['settle_ms']>=400 and math.dist(rows[-1]['position'],[goal,0,0])<.01
    return done,events,None if done else 'incomplete_after_'+events[-1][0],None if done else rows[-1]['ms']


def run(frames,mode,policy='none',strength=1.,kind='cup',fault='',goal=.096,seed=17,grip='cup'):
    require(len(frames)>0 and mode in ('R','T'),'empty_or_readonly')
    domain=Domain(mode,frames[0].side)
    domain.align(frames[0].side,frames[0].calibration)
    key=domain.arm()
    world=Prop(kind,mode,grip)
    if mode=='R' and policy in ('need_time','need_time_fade','need_economy','need_observed'):
        model=TimedPatient(KNOTS[0][1:4],strength,progress_rate=8.5 if policy=='need_economy' else 12.,
                           observe=policy=='need_observed')
    else:
        model=Patient(KNOTS[0][1:4],policy,strength) if mode=='R' else Follower(KNOTS[0][1:4])
    timeline=sorted(frames,key=lambda s:s.received)
    rows=[]
    idx=0
    ticks=550
    if frames[0].origin in ('manual-replay','eeg','motor/1'):
        ticks=(frames[-1].received+9)//10+1
    for i in range(ticks):
        t=i*10
        first=idx
        while idx<len(timeline) and timeline[idx].received<=t:
            idx+=1
        held=world.state.owner is not None
        f=domain.accept(key,t,timeline[first:idx],held,world.position[1]<=.0001)
        if domain.last is None and t>TIMEOUT:
            domain.stop(t,'no_input',held)
        if f:
            if mode=="R" and policy=="need_time_fade":model.holding=bool(held)
            target,state,active,extra=model.step(f,.01)
        else:
            target,state,active,extra=None,model.x.copy(),None,None
        pads,support,slip=world.step(i,state,.01,fault)
        c=world.state
        rows.append(dict(ms=t,seq=domain.last.seq if domain.last else None,
            source_ms=domain.last.ms if domain.last else None,command_id=domain.count,
            raw=list(f.wrist) if f else None,active=active,assist=extra,
            target=target,model=state,measured=None,missing='offline',display=state.copy(),
            position=world.position.copy(),owner=c.owner,epoch=c.epoch,table=support,
            pads=pads,slip_m=slip,released=c.release==c.epoch and c.epoch>0,
            settle_ms=c.stable*10,stop=domain.terminal['reason'] if domain.terminal else None,fault=c.fault))
        if domain.terminal or c.fault:
            break
    done,events,reason,at=score(rows,goal)
    if domain.terminal is None:
        domain.stop(rows[-1]['ms'],reason or 'complete',bool(c.owner),support)
    return dict(frames=rows,summary=dict(mode=mode,policy=policy if mode=='R' else 'free_proxy',
        side=frames[0].side,origin=frames[0].origin,seed=seed,kind=kind,model='desk-proxy/1',
        strength=strength if mode=='R' else None,condition=fault,
        grip=grip,input_hash=freeze(frames)['hash'],commands=domain.count,events=events,completed=done,
        terminal=domain.terminal,first_ms=at,reason=reason,valid=reason not in ('unknown_contact','gap','no_input','tracking','clock','calibration','out_of_order'),
        classification=('complete' if done else 'unknown' if reason in ('unknown_contact','gap') else
            'stop' if reason in ('STOP','timeout','no_input','side','tracking') else 'failed'),
        assist_ms=10*sum(bool(r['assist'] and max(map(abs,r['assist']))>1e-7) for r in rows),
        takeovers=getattr(model,'takeovers',0),peak_slip_mm=1000*max(r['slip_m'] for r in rows),
        end_mm=1000*math.dist(rows[-1]['position'],[goal,0,0]),
        physical_measurement=None,work_j=None,protocol='dual/1',scorer='desk/1'))


def pair(out,frames,revision,policy='need_slew',strength=.55,kind='cup',fault=''):
    import uuid
    out.mkdir()
    frozen=freeze(frames)
    save(out/'input.json',frozen)
    settings=dict(schema='desk-pair/1',model='desk-proxy/1',policy=policy,strength=strength,
                  kind=kind,fault=fault,seed=17,input_hash=frozen['hash'])
    save(out/'settings.json',dict(**settings,hash=digest(settings)))
    pair_id=uuid.uuid4().hex
    task_pair_id=uuid.uuid4().hex
    trials=[]
    for mode in ('R','T'):
        data=run(frames,mode,policy,strength,kind,fault)
        summary=data['summary']
        summary.update(pair_id=pair_id,task_pair_id=task_pair_id,run_id=uuid.uuid4().hex,revision=revision,
                       calibration=frames[0].calibration,settings_hash=digest(settings))
        table(out/(mode+'.csv'),data['frames'])
        save(out/(mode+'.json'),data)
        trials.append(data)
    return trials
