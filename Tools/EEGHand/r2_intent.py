"""Serialize virtual-only intent streams. Never export sensor samples or owner IDs."""
import argparse
import csv
import hashlib
import io
import json
import math
from pathlib import Path

TASKS = ('PourMilk','CutPotato','UnscrewLid','CapPen','CarryTray')
SOURCES = ('SIM','FAULT','CUE','PRED')
COMMANDS = ('REST','OPEN','CLOSE','HOLD','REJECT','STOP')


def historical(rows, source, threshold=.60):
    if source not in ('PRED','CUE') or not rows:
        raise ValueError('expected one nonempty run')
    if len({(r['group'],r['run'],r['model']) for r in rows})!=1:
        raise ValueError('never concatenate recordings')
    if not 0<=threshold<=1: raise ValueError('bad rejection threshold')
    last=0
    events=[]
    for row in rows:
        ms=round(float(row['available_s'])*1000)
        if not last<ms<=600000: raise ValueError('clock order or duration')
        last=ms
        if source=='CUE':
            command=row['actual']
        else:
            score=float(row['score'])
            if not math.isfinite(score) or not 0<=score<=1: raise ValueError('bad score')
            command=row['prediction'] if score>=threshold else 'REJECT'
        if command not in ('CLOSE','OPEN','REST','REJECT'): raise ValueError('bad class')
        # Two decisions in one heartbeat cannot be replayed without queuing
        # stale commands. Reject the run instead of stretching its timeline.
        if events and (ms-events[0][0]+99)//100 == (events[-1][0]-events[0][0]+99)//100:
            raise ValueError('multiple decisions in a heartbeat')
        events.append((ms,command))
    # Preserve decision spacing. Rebase first decision to 1 s. A hold is
    # explicitly timed presentation assistance, not a decoded EEG sample.
    offset=events[0][0]-1000
    if last-offset+3100>600000: raise ValueError('Unity clip too long')
    cursor=0
    previous='REST'
    since=0
    for t in range(0,last-offset+3001,100):
        if cursor<len(events) and events[cursor][0]-offset<=t:
            previous=events[cursor][1]
            since=t
            cursor+=1
        elif t-since>=2000:
            previous='REST'
        elif previous=='CLOSE':
            previous='HOLD'
        yield t,previous
    yield t+100,'STOP'


def synth(path,task,src):
    if src not in ('SIM','FAULT'): raise ValueError('wrong source')
    with path.open(encoding='utf-8-sig') as f:
        r=csv.reader(f)
        if next(r)!=['SYNTHETIC_R2',str(task),'5']: raise ValueError('wrong source')
        previous=False
        last=-1
        stopped=False
        for seq,line in enumerate(r):
            i,t,good,target=map(int,line)
            if i!=seq or not last<t<=18000 or not 0<=target<=good<=1: raise ValueError('invalid input')
            if (seq==0 and (t or target)) or (seq>0 and t-last>(1000 if seq==1 else 200)):
                raise ValueError('bad clock')
            # Mark the first decoder window as neutral warm-up, never as a prediction.
            if seq==1:
                for warmup in range(200,t,200):
                    yield warmup,"REST"
            last=t
            if stopped: continue
            if t==18000 and src=='FAULT': raise ValueError('no fault before reset')
            if t==18000 or (seq and not good):
                if not good and src!='FAULT': raise ValueError('unexpected fault')
                stopped=True
                yield t,'STOP'
            elif target:
                yield t,'HOLD' if previous else 'CLOSE'
            else:
                yield t,'OPEN' if previous else 'REST'
            previous=bool(target)
    if last!=18000 or target: raise ValueError('missing reset')


def build(kit,experiment,out,run='9'):
    report=json.loads((experiment/'summary.json').read_text(encoding='utf8'))
    selected=report['selected']
    subject=report['subject']
    if type(subject)!=int or subject<=0 or run not in map(str,report['split']['historical']):
        raise ValueError('bad subject or run')
    predictions=(experiment/'predictions.csv').read_bytes()
    with io.StringIO(predictions.decode('utf8')) as f:
        rows=[r for r in csv.DictReader(f) if r['model']==selected and
              r['group']=='historical' and r['run']==run]
    expected=report['results']['historical'][selected]['by_run'][run]['n']
    if len(rows)!=expected or len({r['trial'] for r in rows})!=expected or any(not r['trial'] for r in rows):
        raise ValueError('missing or duplicate trial')
    # Validate every source before replacing any previously playable clip.
    clips={}
    for src in SOURCES:
        for task,name in enumerate(TASKS):
            samples=list(historical(rows,src) if src in ('PRED','CUE') else
                         synth(kit/'runs'/('normal' if src=='SIM' else 'fault')/(name+'.csv'),task,src))
            if not samples or samples[-1][1]!='STOP': raise ValueError('unterminated clip')
            clips[src,task]=samples
    for (src,task),samples in clips.items():
        folder=out/src
        folder.mkdir(exist_ok=True,parents=True)
        with (folder/(TASKS[task]+'.csv')).open('w',encoding='ascii',newline='') as f:
            writer=csv.writer(f,lineterminator='\n')
            writer.writerow(['R2_INTENT',task,src])
            writer.writerows((i,t,cmd) for i,(t,cmd) in enumerate(samples))
    (out/'provenance.json').write_text(json.dumps(dict(subject=f'S{subject:02d}',session='MI',run=run,
        predictions_sha256=hashlib.sha256(predictions).hexdigest(),trials=len(rows),
        model=selected,score='uncalibrated',reject_below=.60,
        CUE='oracle labels at decision times',PRED='retrospective predictions',
        SIM='synthetic R2 waveform classifier, initial window neutral warm-up',FAULT='synthetic R2 invalid input',
        assistance='100ms heartbeat, 2s display hold for historical classes',
        virtual_only=True),indent=2),encoding='utf8')


if __name__=='__main__':
    p=argparse.ArgumentParser()
    for name in ('kit','experiment','out'): p.add_argument(name,type=Path)
    a=p.parse_args()
    build(a.kit,a.experiment,a.out)
