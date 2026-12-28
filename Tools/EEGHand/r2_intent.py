"""Serialize virtual-only intent streams. Never export sensor samples or owner IDs."""
import argparse
import csv
import hashlib
import io
import json
import math
import re
from pathlib import Path

TASKS = ('PourMilk','CutPotato','UnscrewLid','CapPen','CarryTray')
SOURCES = ('SIM','FAULT','CUE','PRED')
COMMANDS = ('REST','OPEN','CLOSE','HOLD','REJECT','STOP')
PRED_FIELDS = 'group run model trial available_s prediction score'.split()
SPLIT = dict(train=[1,2,3,4,5,6],validation=[7,8],historical=[9,10])
# These archived S02 summaries predate predictions_sha256. Bind each exact
# summary to its paired CSV (standard and --drift-control respectively).
ARCHIVED_S02 = {
    '10a004c0c512f75936f33d08fb2cb286972a8afcbe96060f05492d9619f9fdfc':
        'd29df1cf523d90c5c42bb25e77b364639c5f901742419dfad6e562daee417e50',
    'ec50a825a2cf0b629518e7c2fe278df0fc06ca57e89d082ffd013e395fecadf0':
        '0a017c8470cdf9d6e9826291703723599caba9d05238ff231de17e2cac39bd96',
}


def historical(rows, source, threshold=.60, *, decisions=None):
    if source not in ('PRED','CUE') or not rows:
        raise ValueError('expected one nonempty run')
    if len({(r['group'],r['run'],r['model']) for r in rows})!=1:
        raise ValueError('never concatenate recordings')
    if not 0<=threshold<=1: raise ValueError('bad rejection threshold')
    last=0
    events=[]
    for row in rows:
        available=float(row['available_s'])
        if not 0<available<=600: raise ValueError('invalid decision time')
        ms=round(available*1000)
        if not last<ms<=600000: raise ValueError('clock order or duration')
        last=ms
        if source=='CUE':
            command=row['actual']
        else:
            score=float(row['score'])
            if not math.isfinite(score) or not 0<=score<=1: raise ValueError('bad score')
            if row['prediction'] not in ('CLOSE','OPEN','REST'): raise ValueError('bad prediction')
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
            if decisions is not None:
                row=rows[cursor]
                decisions.append(dict(seq=cursor,trial=row['trial'],available_s=float(row['available_s']),
                                      playback_ms=t,command=previous,
                                      quality='rejected' if previous=='REJECT' else 'accepted'))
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


def identifier(value,prefix):
    if not re.fullmatch(prefix+'?[0-9]+',str(value),flags=re.I):
        raise ValueError(f'invalid {prefix} identifier')
    number=int(str(value).upper().removeprefix(prefix))
    if number<=0: raise ValueError(f'invalid {prefix} identifier')
    return number


def check_selection(validation,selected):
    # Check the recorded selection using only R07–08 aggregate results. The
    # historical labels and individual trial scores cannot select the model.
    ranks={}
    for name,metrics in validation.items():
        if name.endswith('_control'): continue
        rank=(metrics.get('balanced_accuracy'),metrics.get('recall',{}).get('CLOSE'))
        if any(type(v) not in (float,int) or not 0<=v<=1 for v in rank):
            raise ValueError('invalid validation rank')
        ranks[name]=rank
    if not ranks or selected!=max(ranks,key=ranks.get):
        raise ValueError('selected model disagrees with validation')


def read_run(experiment,subject,run,pred_only):
    summary=(experiment/'summary.json').read_bytes()
    summary_hash=hashlib.sha256(summary).hexdigest()
    report=json.loads(summary)
    selected=report.get('selected')
    recorded=report.get('subject')
    if type(recorded)!=int or recorded<=0 or (subject is not None and subject!=recorded):
        raise ValueError('bad subject or run')
    if report.get('session','MI')!='MI' or int(run) not in SPLIT['historical']:
        raise ValueError('expected a historical MI run')
    if not isinstance(selected,str) or not selected or selected.endswith('_control'):
        raise ValueError('invalid selected model')
    split=report.get('split',{})
    if int(run) not in split.get('historical',[]):
        raise ValueError('run missing in historical split')
    results=report.get('results',{})
    expected=results.get('historical',{}).get(selected,{}).get('by_run',{}).get(run,{}).get('n')
    if type(expected)!=int or expected<=0: raise ValueError('missing selected model or trial count')
    predictions=(experiment/'predictions.csv').read_bytes()
    digest=hashlib.sha256(predictions).hexdigest()
    binding=report.get('predictions_sha256',ARCHIVED_S02.get(summary_hash))
    # Old four-source callers can also supply their original unbound reports.
    if pred_only or binding is not None or 'predictions_sha256' in report or 'session' in report:
        if binding!=digest: raise ValueError('unbound or mismatched predictions.csv')
        if split!=SPLIT: raise ValueError('unexpected split')
        check_selection(results.get('validation',{}),selected)
        source=report.get('sha256',{}).get('MI-'+run,'')
        if not isinstance(source,str) or not re.fullmatch('[0-9a-f]{64}',source):
            raise ValueError('missing MI recording digest')
    reader=csv.DictReader(io.StringIO(predictions.decode('utf-8-sig')))
    header=reader.fieldnames or []
    required=PRED_FIELDS if pred_only else PRED_FIELDS+['actual']
    if len(set(header))!=len(header) or not set(required).issubset(header):
        raise ValueError('missing or duplicate prediction columns')
    rows=[]
    for row in reader:
        if None in row or None in row.values(): raise ValueError('malformed prediction row')
        if (row['model'],row['group'],row['run'])!=(selected,'historical',run): continue
        if (identifier(row.get('subject',recorded),'S')!=recorded or row.get('session','MI')!='MI'
                or row.get('source','PRED')!='PRED'):
            raise ValueError('mismatched prediction source')
        rows.append({key:row[key] for key in required})
    if len(rows)!=expected or len({r['trial'] for r in rows})!=expected or any(not r['trial'] for r in rows):
        raise ValueError('missing or duplicate trial')
    if binding is not None:
        last=0
        for row in rows:
            match=re.fullmatch(f'{int(run):03}-([0-9]{{3}})',row['trial'])
            if not match or int(match[1])<=last: raise ValueError('wrong run or trial order')
            last=int(match[1])
    manifest=dict(subject=f'S{recorded:02d}',session='MI',run=run,predictions_sha256=digest,
                  trials=len(rows),model=selected,score='uncalibrated',reject_below=.60)
    if pred_only:
        manifest.update(source_sha256=source,summary_sha256=summary_hash)
    return rows,manifest


def build(kit,experiment,out,run='9',*,subject=None,pred_only=False):
    run=str(identifier(run,'R'))
    if subject is not None: subject=identifier(subject,'S')
    if not pred_only and kit is None: raise ValueError('kit required for four-source export')
    if pred_only and any((out/src).exists() for src in ('CUE','SIM','FAULT')):
        raise ValueError('use a separate PRED output to avoid mixing sources')
    rows,manifest=read_run(experiment,subject,run,pred_only)
    # Validate every source before replacing any previously playable clip.
    clips={}
    decisions=[]
    # Strip the oracle field even in the four-source path.
    pred=[{key:row[key] for key in PRED_FIELDS} for row in rows]
    replay={'PRED':list(historical(pred,'PRED',manifest['reject_below'],decisions=decisions))}
    if not pred_only: replay['CUE']=list(historical(rows,'CUE'))
    for src in (('PRED',) if pred_only else SOURCES):
        for task,name in enumerate(TASKS):
            samples=replay[src] if src in replay else list(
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
    if pred_only:
        manifest.update(PRED='retrospective predictions',source='PRED',group='historical',
            origin='public_historical_replay',value_kind='estimated',cued=True,
            device='ofner-gdf',side='right',build='b05-v1',unit='score01',
            clock='Ofner 2017 GDF sample clock',sample_hz=512,
            heartbeat_ms=100,display_hold_ms=2000,decisions=decisions,inference_latency_ms=None,
            playback='first decision rebased to 1000 ms for display only')
    else:
        manifest.update(CUE='oracle labels at decision times',PRED='retrospective predictions',
            SIM='synthetic R2 waveform classifier, initial window neutral warm-up',FAULT='synthetic R2 invalid input')
    manifest.update(assistance='100ms heartbeat, 2s display hold for historical classes',virtual_only=True)
    (out/'provenance.json').write_text(json.dumps(manifest,indent=2),encoding='utf8')


def main(argv=None):
    p=argparse.ArgumentParser()
    p.add_argument('kit',type=Path,nargs='?',help='Neuralife_R2 kit for the four-source export')
    p.add_argument('experiment',type=Path)
    p.add_argument('out',type=Path)
    p.add_argument('--subject',help='verify subject, e.g. 2 or S02 (default from summary)')
    p.add_argument('--run',default='9',help='historical MI run, e.g. 9 or R10 (default 9)')
    p.add_argument('--pred-only',action='store_true',help='export only PRED without a kit')
    a=p.parse_args(argv)
    if not a.pred_only and a.kit is None: p.error('provide a kit or use --pred-only')
    try:
        build(a.kit,a.experiment,a.out,a.run,subject=a.subject,pred_only=a.pred_only)
    except (ValueError,OSError,csv.Error) as exc:
        p.error(str(exc))


if __name__=='__main__':
    main()
