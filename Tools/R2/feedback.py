"""File-only feedback audit adapted from Neuralife_R2/feedback.py.
No bus access. Timestamps are seconds on one monotonic session clock."""
import argparse,json,struct,math
from collections import deque
from pathlib import Path
import numpy as np

LIMITS=[(900,1650)]*3+[(-150,150),(900,1650),(-150,150)]+[(1050,1900)]*4+[(650,1750),(1250,1600),(1500,2040)]
def parse_rh5(m,hand):
    """Candidate layout per Inspire manual V1.4 Table 21 + 40, full read only."""
    if type(hand)!=int or not 1<=hand<=254: raise ValueError('Hand ID')
    # A local transmit echo can have the same identifier and payload.
    if getattr(m,'is_rx',True) is not True: return None
    if (not m.is_fd or not m.is_extended_id or m.is_error_frame or m.is_remote_frame or
        m.arbitration_id!=((26<<20)|(1136<<8)|hand)):
        return None
    if len(m.data) not in (26,32) or m.dlc!=len(m.data):
        raise ValueError('frame length')
    data=struct.unpack_from('<13h',m.data)
    if any(not lo<=v<=hi for v,(lo,hi) in zip(data,LIMITS)):
        raise ValueError('out of Table 40 range')
    return [v/10 for v in data]

def number(x):
    return type(x) in (int,float) and math.isfinite(x)
def vector(a,device):
    if not isinstance(a,list) or len(a)!=(13 if device=='rh5' else 5) or not all(map(number,a)):
        raise ValueError('invalid vector')
    if device=='glove' and any(not 0<=x<=1 for x in a): raise ValueError('invalid bend')
    if device=='rh5' and any(not lo<=10*x<=hi for x,(lo,hi) in zip(a,LIMITS)):
        raise ValueError('invalid degrees')
    return np.array(a,dtype=float)

def flat_response(samples,changes,resolution=0.):
    """Longest bounded readback run after a reference change, per channel.

    Include the pre-change sample in the peak-to-peak range but not the
    duration. Sliding extrema retain overlapping candidates when a window
    expires. A plateau alone is not a fault.
    """
    longest=[]
    for k in range(len(samples[0][2])):
        low,high,starts=deque(),deque(),deque()
        best=None
        for i,(seq,rx,value) in enumerate(samples):
            y=value[k]
            while low and low[-1][1]>=y: low.pop()
            while high and high[-1][1]<=y: high.pop()
            low.append((i,y))
            high.append((i,y))
            if i and changes[i-1][k]: starts.append(i)
            while high[0][1]-low[0][1]>resolution:
                expired=(low if low[0][0]<high[0][0] else high).popleft()[0]
                while starts and starts[0]<=expired+1: starts.popleft()
            if not starts: continue
            start,at,_=samples[starts[0]]
            span=round(1000*(rx-at),6)
            if best is None or span>best['span_ms']:
                best=dict(first_seq=start,last_seq=seq,span_ms=span,target_changes=len(starts))
        longest.append(best)
    return longest


def observed_changes(samples,references,resolution):
    """First excursion per target step. Host timestamps, not actuator latency.

    Compare to the last observation before each target. An intervening target
    closes the interval before its readback can be attributed to the old one.
    """
    channels=[[] for _ in samples[0][2]]
    for k,events in enumerate(channels):
        pending=None
        for i in range(1,len(samples)):
            t,target=references[i]
            seq,rx,measured=samples[i]
            change=target[k]-references[i-1][1][k]
            if change:
                if pending is not None:
                    pending['status']='superseded'
                    pending=None
                if abs(change)<=resolution: continue
                _,previous_rx,baseline=samples[i-1]
                event=dict(first_seq=seq,response_seq=None,elapsed_ms=None,status='end_of_record')
                events.append(event)
                if previous_rx>=t:
                    event['status']='no_prior_sample'
                    continue
                pending=event
                since=t
                requested=change
            if pending is None: continue
            delta=measured[k]-baseline[k]
            if abs(delta)<=resolution: continue
            # A lagging channel can still approach a reversed target while
            # travelling opposite to the target step. Report both comparisons.
            old_error=target[k]-baseline[k]
            new_error=target[k]-measured[k]
            approach=abs(old_error)-abs(new_error)
            pending.update(status='same_direction' if delta*requested>0 else 'opposite_direction',
                           response_seq=seq,elapsed_ms=round((rx-since)*1000,6),
                           distance_change=('closer' if approach>resolution else
                                            'farther' if approach < -resolution else 'within_resolution'),
                           crossed_target=bool(old_error*new_error<0),
                           remaining_error=float(abs(new_error)))
            pending=None
    return channels


def audit(rows,device,kind,timeout=.15,*,end_rx=None,resolution=None):
    """One run, one device, shared monotonic time in seconds.
    TARGET must be an independent reference. ACKs do not count as samples."""
    if device not in ['glove','rh5'] or kind not in ['FIXTURE','MEASURED','CANDIDATE'] or not number(timeout) or not 0<timeout<=10:
        raise ValueError('invalid mode')
    if end_rx is not None and (not number(end_rx) or end_rx<0):
        raise ValueError('invalid observation end')
    if resolution is not None and (not number(resolution) or resolution<0):
        raise ValueError('invalid resolution')
    units='deg' if device=='rh5' else 'bend01'
    ack=0; faults=[]; diff=[]; lag=[]; last=None; seq=None; n=0; missing=0
    target_time=None
    last_target=None
    changes=[]
    samples=[]
    references=[]
    first_rx=None
    last_event=None
    hand=None
    session_clock=None
    def expired(age):
        # Inclusive deadline. Only absorb rounding at the picosecond scale.
        return age>timeout and not math.isclose(age,timeout,rel_tol=0,abs_tol=1e-12)

    for i,r in enumerate(rows,1):
        try:
            if not isinstance(r,dict): raise ValueError('row type')
            if r.get('fault',False) is not False: raise ValueError('fault flag')
            # Existing FIXTURE captures can omit both clocks (the documented
            # single session clock). A different declared clock invalidates pairing.
            clock_name=r.get('clock')
            if 'clock' in r and (not isinstance(clock_name,str) or not clock_name.strip()):
                raise ValueError('invalid clock name')
            if 'rx' in r and last_event is not None and clock_name!=session_clock:
                raise ValueError('mixed feedback clocks')
            if 'rx' in r:
                session_clock=clock_name
            # A timestamped ACK can prove that recording continued, but
            # cannot refresh the last measured feedback.
            if 'rx' in r:
                clock=r['rx']
                if not number(clock) or clock<0 or (last_event is not None and clock<last_event):
                    raise ValueError('invalid or reversed event clock')
                last_event=clock
            if r.get('kind')=='ACK':
                ack+=1;continue
            if r.get('kind')=='FAULT': raise ValueError('device fault')
            if r.get('kind')!=kind or r.get('device')!=device or r.get('unit')!=units:
                raise ValueError('provenance, device or units')
            if r.get('is_rx',True) is not True:
                raise ValueError('transmit echo')
            y=vector(r.get('measured'),device)
            t,s=r.get('rx'),r.get('seq')
            if not number(t) or t<0 or type(s)!=int or s<0: raise ValueError('clock or seq')
            if device=='rh5':
                current=r.get('hand_id')
                if kind=='MEASURED' and current is None:
                    raise ValueError('unidentified RH5 measurement')
                if 'hand_id' in r and (type(current)!=int or not 1<=current<=254):
                    raise ValueError('invalid hand id')
                if n and current!=hand: raise ValueError('mixed hand ids')
                hand=current
            if r.get('independent',kind!='MEASURED') is not True:
                raise ValueError('no independent readback')
            if seq is not None:
                if s<=seq or t<=last: raise ValueError('duplicate or disordered')
                if s!=seq+1: missing+=s-seq-1; faults.append([i,'sequence gap'])
                if expired(t-last): faults.append([i,'timeout between samples'])
            if n==0: first_rx=t
            last=t;seq=s;n+=1
            if 'target_t' in r and 'target' not in r: raise ValueError('missing target vector')
            if 'target' in r:
                if (r.get('target_clock')!=clock_name or
                    (kind=='MEASURED' and clock_name is None)):
                    raise ValueError('missing or different target clock')
                target=vector(r['target'],device)
                t0=r.get('target_t')
                if not number(t0) or t0<0 or t0>t or expired(t-t0):
                    raise ValueError('unpaired or stale target')
                if target_time is not None:
                    if t0<target_time: raise ValueError('reversed target clock')
                    if t0==target_time and not np.array_equal(target,last_target):
                        raise ValueError('conflicting reference at same timestamp')
                if last_target is not None: changes.append(target!=last_target)
                target_time=t0
                last_target=target
                lag.append(t-t0)
                diff.append(y-target)
                samples.append((s,t,y))
                if resolution is not None: references.append((t0,target))
        except (ValueError,TypeError,OverflowError) as err:
            faults.append([i,str(err)])
    if not n: faults.append([0,'no feedback'])
    if end_rx is not None and last_event is not None and end_rx<last_event:
        faults.append([0,'observation ends before last event'])
    horizon=end_rx if end_rx is not None else last_event
    tail=None
    if last is not None and horizon is not None and horizon>=last:
        tail=horizon-last
        if expired(tail): faults.append([0,'timeout after last feedback'])
    clean=not faults and n>=2
    report=dict(device=device,source=kind,unit=units,frames=n,ack_only=ack,gaps=missing,
                hand_id=hand,observed_hz=(n-1)/(last-first_rx) if n>=2 else None,
                faults=faults,stream_consistent=clean,paired=len(diff),hardware_authorized=False,
                complete_comparison=clean and n==len(diff) and kind!='CANDIDATE')
    report.update(end_rx=end_rx,observed_tail_ms=round(1000*tail,6) if tail is not None else None)
    if not report['complete_comparison']:
        # Keep counts and row errors. Never score a candidate, partial capture
        # or a surviving subset of an invalid stream.
        return report
    e=np.asarray(diff)
    report.update(mae_per_channel=np.mean(np.abs(e),axis=0).tolist(),
                  rmse_per_channel=np.sqrt((e**2).mean(axis=0)).tolist(),
                  p95_absolute=float(np.percentile(np.abs(e),95)),p95_pair_age_ms=float(np.percentile(lag,95)*1000))
    # Only compare adjacent, fully paired observations. A long hold or
    # twelve idle channels must not dilute one finger's transition error.
    report['longest_flat_after_change']=flat_response(samples,changes)
    if resolution is not None:
        report['resolution']=resolution
        report['observed_changes']=observed_changes(samples,references,resolution)
        report['longest_bounded_after_change']=flat_response(samples,changes,resolution)
    mask=np.asarray(changes)
    err=np.abs(e[1:])
    report['changed_target_samples']=mask.sum(0).tolist()
    report['changed_target_mae']=[float(col[m].mean()) if m.any() else None
                                  for col,m in zip(err.T,mask.T,strict=True)]
    return report


if __name__=='__main__':
    cli=argparse.ArgumentParser(description=__doc__)
    cli.add_argument('path',type=Path)
    cli.add_argument('--device',choices=['rh5','glove'],required=True)
    cli.add_argument('--kind',choices=['MEASURED','CANDIDATE','FIXTURE'],required=True)
    cli.add_argument('--timeout',type=float,default=.15)
    cli.add_argument('--end-rx',type=float,help='known end of observation on the same clock as rx, in seconds')
    cli.add_argument('--resolution',type=float,help='optional peak-to-peak feedback band in deg or bend01')
    args=cli.parse_args()
    with args.path.open(encoding='utf-8-sig') as source:
        report=audit((json.loads(line) for line in source if line.strip()),args.device,args.kind,args.timeout,end_rx=args.end_rx,resolution=args.resolution)
    print(json.dumps(report,indent=2,allow_nan=False))
    if not report['stream_consistent']: raise SystemExit(2)
