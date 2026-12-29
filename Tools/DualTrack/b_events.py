"""B7 read-only A/C/D adapters and independent observations. No transport (O02/08/11/20)."""
import itertools
import math
import sys
from pathlib import Path
from .common import ROOT, TIMEOUT, Sample, require, pose, table
from .experiment import TimedPatient

META=('runId','session','epoch','seq','sourceMs','receivedMs','clock','source','version')
FIELDS={
 'C':('vehicleId','phase','docked','driveLocked','fresh'),
 'A':('objectId','hand','holdId','sourceSeq','physicsStep','phase','tracked','supported','explicitOpen','pose','frameId'),
 'D':('task','layout','seed','attempt','status','reason','objectId','holdId','handsFree','pending'),
 'observer':('capability','sequence','units','mode','validity','position','feedback','side'),
}


def checked(r,source,task=('cup','desk',17,1)):
    require(source in FIELDS and set(META+FIELDS[source])<=r.keys(),'missing_field')
    require(r['source']==source and r['clock']=='simulation_ms' and r['version']=='B-index/1','source')
    require(all(type(r[k]) is int and r[k]>=0 for k in ('sourceMs','receivedMs','seq','epoch')),'clock')
    require(all(type(r[k]) is str and r[k] for k in ('runId','session')),'run')
    if source in ('A','D'):
        require(type(r['objectId']) is int and r['objectId']>0,'object')
    if source=='D':
        require(type(r['holdId']) is int and r['holdId']>0 and type(r['seed']) is int
                and type(r['attempt']) is int and (r['task'],r['layout'],r['seed'],r['attempt'])==task,'task')
    if source=='C':
        require(r['vehicleId'] and r['phase']=='parked' and all(r[k] is True for k in ('docked','driveLocked','fresh')),'parking')
    if source=='A':
        require(r['tracked'] is True and r['hand']=='right' and r['frameId']=='desk_m' and
                len(r['pose'])==3 and all(math.isfinite(x) for x in r['pose']),'tracking')
        require(type(r['holdId']) is int and r['holdId']>0 and type(r['physicsStep']) is int and
                r['physicsStep']>=0 and type(r['sourceSeq']) is int and r['sourceSeq']>=0,'identity')
    if source=='observer':
        require(not r.get('jammed',False),'jam')
        require(r['feedback']=='independent_sim' and r['validity'] is True and
                r['capability']=='position_only' and r['units']=='m' and r['mode']=='R' and
                type(r['sequence']) is int and r['sequence']==r['seq'] and r['side']=='right' and
                type(r['position']) in (float,int) and math.isfinite(r['position']),'observer')


class Index:
    """Foreign epochs are mapped by source, never assigned to the local lease."""
    def __init__(self,session,epochs,standalone=False,*,bindings=(),task=('cup','desk',17,1)):
        self.task=task
        # Local, explicit (object, D hold, A hold) correspondence for this
        # session/epoch only. A numeric coincidence grants no authority.
        self.bindings={}
        for item,d_hold,a_hold in bindings:
            require(all(type(k) is int and k>0 for k in (item,d_hold,a_hold))
                    and (item,d_hold) not in self.bindings
                    and (item,a_hold) not in self.bindings.values(),'ambiguous_hold')
            self.bindings[item,d_hold]=(item,a_hold)
        self.released_ms=None
        self.session=session
        self.epochs=dict(epochs)
        self.standalone=standalone
        self.ids={};self.seen={};self.hold=None;self.release=None
        self.epoch=1;self.stopped=None;self.result=None;self.requests=0
        self.limb=TimedPatient([0.,0.,0.],.35)
        self.last_ms=-1;self.parking=None;self.observer=None;self.last_step=-1
        self.rows=[];self.next_hold=0

    def stop(self,t,why):
        if not self.stopped:
            self.stopped=(t,why)
            self.epoch+=1
            self.release=None
        return None

    def step(self,t,events,target=.01,training=True,confirm=True):
        if self.stopped or self.result:return None
        try:
            events=tuple(events)
            require(all(type(r) is dict for r in events),'malformed_event')
            require(type(training) is bool and type(t) is int,'mode_or_clock')
            require(sum(1 for r in events if r.get('source')=='D')<=1,'duplicate_result')
            require(t==self.last_ms+10 or self.last_ms<0 and t==0,'step')
            self.last_ms=t
            require(confirm is True and math.isfinite(target),'cancel')
            # Validate the batch before touching the score. Reject stale or conflicting identities.
            for r in events:
                source=r.get('source')
                checked(r,source,self.task)
                require(r['session']==self.session and r['epoch']==self.epochs.get(source),'stale_session')
                require(self.ids.setdefault(source,r['runId'])==r['runId'],'old_run')
                n,ms=self.seen.get(source,(-1,-1))
                if source=='observer':require(t-r['sourceMs']<=40,'observer_age')
                require(r['seq']>=n and r['sourceMs']>=ms,'out_of_order')
                require(r['seq']>n and r['sourceMs']>ms,'duplicate')
                require(r['sourceMs']<=r['receivedMs']<=t and t-r['sourceMs']<=TIMEOUT,'clock')
                self.seen[source]=(r['seq'],r['sourceMs'])
                if source=='C':
                    require(self.parking in (None,r['vehicleId']),'vehicle')
                    self.parking=r['vehicleId']
                if source=='observer':self.observer=r.copy()
                if source=='A':require(r['phase'] not in ('cancel','lost'),'cancel')
                if source=='D':require(r['status']=='complete','aborted')
            require(self.standalone or self.parking and t-self.seen['C'][1]<=TIMEOUT,'parking')
            require(self.observer and t-self.observer['sourceMs']<=TIMEOUT,'feedback_timeout')
            for r in events:
                if r['source']!='A':continue
                require(r['physicsStep']>self.last_step,'physics_step')
                self.last_step=r['physicsStep']
                key=(r['objectId'],r['holdId'])
                if r['phase']=='begin':
                    require(self.hold is None and r['holdId']>self.next_hold,'owner')
                    self.hold=key;self.next_hold=r['holdId'];self.release=None
                elif r['phase']=='maintain':
                    require(self.hold==key,'owner')
                else:
                    require(r['phase']=='release' and self.hold==key and r['supported'] is True
                            and r['explicitOpen'] is True,'release')
                    self.release=key;self.hold=None;self.released_ms=r['sourceMs']
            for r in events:
                if r['source']!='D':continue
                require(self.release is not None and self.bindings.get((r['objectId'],r['holdId']))==self.release
                        and r['sourceMs']>=self.released_ms and self.hold is None
                        and r['handsFree'] is True and r['pending'] is False,'unverified_end')
                require(self.result is None,'duplicate_result')
                self.result=r['status']
                return None
            obs=self.observer
            if obs['receivedMs']!=t:return None
            # The decision sees only an observed position and authorized target, never D's result.
            self.limb.x[0]=obs['position']
            cmd=Sample(obs['seq'],obs['sourceMs'],t,(target,0.,0.),pose(0.),'HOLD',True)
            _,_,_,aid=self.limb.step(cmd,.01)
            extra=aid[0] if training else 0.
            self.requests+=int(extra!=0.)
            row=dict(runId='B-local',session=self.session,epoch=self.epoch,seq=len(self.rows),
                sourceMs=t,receivedMs=t,clock='simulation_ms',source='B',version='B-index/1',
                mode='R',policy='need_time' if training else 'none',intent='reach',confidence=1.,
                requested=extra,applied=None,unit='m',reason='progress' if extra else 'none',
                sourceSeq=obs['seq'],observationMs=obs['sourceMs'],standalone=self.standalone)
            self.rows.append(row)
            return row
        except (TypeError,KeyError,ValueError,OverflowError) as error:
            self.result=None
            return self.stop(t,str(error))


EPOCHS={'A':31,'C':17,'D':5,'observer':8}


def synthetic(t,source,**overrides):
    row=dict(runId=source+'-fixture',session='paired',epoch=EPOCHS[source],seq=t//10,sourceMs=t,
             receivedMs=t,clock='simulation_ms',source=source,version='B-index/1')
    if source=='C':row.update(vehicleId='seat1',phase='parked',docked=True,driveLocked=True,fresh=True)
    if source=='observer':row.update(capability='position_only',sequence=t//10,units='m',mode='R',
        validity=True,position=.001,feedback='independent_sim',side='right')
    if source=='A':row.update(objectId=7,hand='right',holdId=2,sourceSeq=t//10,physicsStep=t//10,
        phase='begin',tracked=True,supported=False,explicitOpen=False,pose=[0.,0.,0.],frameId='desk_m')
    if source=='D':row.update(task='cup',layout='desk',seed=17,attempt=1,status='complete',reason='',
                              objectId=7,holdId=2,handsFree=True,pending=False)
    row.update(overrides)
    return row


FAULTS=('delay','reorder','duplicate','drop','side','jam','echo','stale_release','disconnect','cancel')


def experiment(faults):
    gate=Index('paired',EPOCHS,bindings=[(7,102,2)])
    first=None
    for t in range(0,500,10):
        events=[synthetic(t,'C'),synthetic(t,'observer')]
        if t==20:events.append(synthetic(t,'A'))
        if t>=100:
            if 'delay' in faults:events[1]['sourceMs']=t-50
            if 'reorder' in faults:events[1].update(seq=3,sequence=3)
            if 'duplicate' in faults:events.append(events[1].copy())
            if 'side' in faults:events[1]['side']='left'
            if 'jam' in faults:events[1]['jammed']=True
            if 'echo' in faults:events[1]['feedback']='target_echo'
            if 'stale_release' in faults:events.append(synthetic(t,'A',phase='release',epoch=30,explicitOpen=True))
            if 'disconnect' in faults:events[0]['fresh']=False
            if 'cancel' in faults:events.append(synthetic(t,'A',phase='cancel'))
            if 'drop' in faults:events=[r for r in events if r['source']!='observer']
        if t==400:events.extend([synthetic(t,'D',holdId=102),synthetic(t,'A',phase='release',supported=True,explicitOpen=True)])
        gate.step(t,events)
        if gate.stopped and first is None:first=len(gate.rows)
    return dict(faults='+'.join(faults) or 'none',detected_ms=gate.stopped[0] if gate.stopped else None,
        reason=gate.stopped[1] if gate.stopped else None,post_stop=0 if first is None else len(gate.rows)-first,
        result=gate.result,requests=gate.requests),gate


def study(out):
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    cases=[]
    for n in (0,1,2):
        for faults in itertools.combinations(FAULTS,n):
            case,gate=experiment(faults)
            cases.append(case)
            if n==0:table(out/'index.csv',gate.rows)
    table(out/'faults.csv',cases)
    require(cases[0]['result']=='complete' and all(r['reason'] and not r['result'] and not r['post_stop']
            for r in cases[1:]),'fault_gate')
    print(len(cases),'including one clean case')


if __name__=='__main__':
    study(Path(sys.argv[1]))
