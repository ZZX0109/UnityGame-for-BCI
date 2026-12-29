"""Value-only adapter of E50 317aa999 StationState and Goose 9f674c38 StationResult.
No live clock or vehicle authority. O08/11/14. The caller supplies synchronized
simulation read times. StationEvent physics/us is not a UnityRealtime timestamp.
"""
from pathlib import Path
import sys
import numpy as np
from .common import require, table, ROOT
from .b_events import Index, EPOCHS, synthetic


class Station:
    def __init__(self,session,c_epoch,epochs,layout,seed,attempt,object_key,hold_key,a_hold):
        require(type(session) is str and session and type(c_epoch) is int and c_epoch>=0,'ticket')
        require(layout in ('Clear','Side','Blocked') and type(seed) is int
                and type(attempt) is int and attempt>0,'layout')
        require(object_key=='601' and isinstance(hold_key,str) and hold_key and hold_key.isascii()
                and hold_key.isdecimal() and hold_key[0]!='0','cup_binding')
        self.key=session,c_epoch
        self.identity=('breakfast',layout,seed,attempt,object_key,hold_key,'Right')
        # Explicit aliases are scoped to the single ticket and object.
        self.gate=Index(session,epochs,bindings=[(601,1,a_hold)],task=self.identity[:4])
        self.matrix=None
        self.steps=0

    def event(self,source,time):
        return dict(source=source,version='B-index/1',runId='station-'+source,
            epoch=self.gate.epochs[source],session=self.key[0],seq=self.steps,
            sourceMs=time,receivedMs=time,clock='simulation_ms')

    def read(self,time,state,observations,result=None,training=False):
        g=self.gate
        if g.stopped or g.result:return None
        try:
            require((state['session'],state['epoch'])==self.key and type(state['epoch']) is int,'ticket')
            require(state['vehicleId']=='E50' and state['phase']=='table' and
                all(state[k] is True for k in ('driveLocked','docked','fresh')),'not_at_locked_table')
            m=np.array(state['seatToTable'],dtype=float)
            require(m.shape==(4,4) and np.isfinite(m).all() and np.allclose(m[3],[0,0,0,1])
                    and np.allclose(m[:3,:3].T@m[:3,:3],np.eye(3),atol=1e-5)
                    and np.linalg.det(m[:3,:3])>0,'seat_transform')
            if self.matrix is not None:
                require(np.allclose(self.matrix,m,rtol=0,atol=1e-5),'seat_changed')
            self.matrix=m
            items=list(observations)
            require(all(isinstance(r,dict) and r.get('source') in ('A','observer') for r in items),'source')
            c=dict(self.event('C',time),vehicleId='E50',phase='parked',docked=True,
                   driveLocked=True,fresh=True,originalPhase='table',stationEpoch=self.key[1])
            items.append(c)
            if result is not None:
                require((result['session'],result['epoch'])==self.key and type(result['epoch']) is int,'stale_task')
                actual=tuple(result[k] for k in ('task','layout','seed','attempt','objectId','holdId','hand'))
                require(actual==self.identity and type(actual[2]) is int and type(actual[3]) is int,'wrong_task')
                require(result['status']=='completed' and result['handsFree'] is True and
                        result['pending'] is False and not result['reason'],'incomplete')
                items.append(dict(self.event('D',time),task=actual[0],layout=actual[1],seed=actual[2],
                    attempt=actual[3],objectId=601,holdId=1,originalHoldId=actual[5],handsFree=True,
                    pending=False,status='complete',reason=''))
            self.steps+=1
            return g.step(time,items,training=training)
        except (ValueError,TypeError,KeyError,OverflowError) as e:
            return g.stop(time,str(e))

    def table_point(self,seat_m):
        require(self.matrix is not None and not self.gate.stopped and not self.gate.result,'no_ticket')
        p=np.array(seat_m,dtype=float)
        require(p.shape==(3,) and np.isfinite(p).all(),'coordinate')
        return (self.matrix@np.r_[p,1])[:3]


def fixture():
    station=Station('paired',701,EPOCHS,'Clear',17,1,'601','4093',23)
    state=dict(session='paired',epoch=701,vehicleId='E50',phase='table',fresh=True,docked=True,
               driveLocked=True,seatToTable=[[1,0,0,.1],[0,1,0,-.2],[0,0,1,.3],[0,0,0,1]])
    result=dict(session='paired',epoch=701,task='breakfast',layout='Clear',seed=17,attempt=1,
                objectId='601',holdId='4093',hand='Right',status='completed',reason='',handsFree=True,pending=False)
    return station,state,result


def study(out):
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    rows=[]
    cases=[('control',{},{}),('drive',{'phase':'drive'},{}),('arrival',{'phase':'docked'},{}),
           ('lock',{'driveLocked':False},{}),('stale',{'fresh':False},{}),('epoch',{'epoch':702},{}),
           ('seat',{'seatToTable':np.eye(4).tolist()},{}),('task',{},dict(task='cup')),
           ('hand',{},dict(hand='Left')),('ticket',{},dict(holdId='23')),('late',{},dict(epoch=702)),
           ('pending',{},dict(pending=True)),('active',{},dict(status='active')),('cancel',{},dict(status='aborted'))]
    for case,c,d in cases:
        adapter,state,result=fixture()
        for t in range(0,220,10):
            events=[synthetic(t,'observer')]
            if t in (20,180):
                events.append(synthetic(t,'A',objectId=601,holdId=23,phase='begin' if t==20 else 'release',
                              explicitOpen=t==180,supported=t==180))
            adapter.read(t,{**state,**(c if t>=180 else {})},events,
                         {**result,**d} if t==180 else None,training=True)
        g=adapter.gate
        rows.append(dict(case=case,result=g.result,stop=g.stopped,requests=g.requests,
                    late_requests=sum(r['receivedMs']>=180 for r in g.rows)))
        require(not rows[-1]['late_requests'] and (g.result=='complete' and not g.stopped if case=='control'
                else g.stopped and not g.result),'unexpected_credit')
    table(out/'station.csv',rows)


if __name__=='__main__':
    study(Path(sys.argv[1]))
