"""Offline SDK04 hs-replay/1 intent pairs (O08, O09, O14). No measured wrist."""
from collections import Counter
import csv
import hashlib
import json
from pathlib import Path
import subprocess
import sys
from .common import ROOT, Sample, pose, require, save, table
from .experiment import KNOTS, pair, run


def historical(data,events):
    require(data and data[0]==['R2_INTENT','0','PRED'] and len(data)>2,'header')
    decisions={x['playback_ms']:x for x in events}
    require(len(decisions)==len(events) and events and
            all(x['seq']==i and type(x['playback_ms']) is int and
                0<=x['playback_ms']<(len(data)-2)*100 and x['playback_ms']%100==0 and
                (i==0 or events[i-1]['playback_ms']<x['playback_ms']) for i,x in enumerate(events)),
            'decisions')
    curl=0.
    for i,row in enumerate(data[1:]):
        ms=i*100
        require(len(row)==3 and row[:2]==[str(i),str(ms)],'cadence')
        cmd=row[2]
        event=decisions.get(ms)
        require((cmd=='STOP')==(i==len(data)-2),'file_stop')
        if event:
            require(cmd==event['command'] and cmd in ('OPEN','CLOSE','REST','REJECT'),'decision_mismatch')
            if cmd=='CLOSE': curl=.79
            if cmd=='OPEN': curl=0.
        else:
            require(cmd in ('REST','HOLD','OPEN','REJECT','STOP'),'unpaired_decision')
        # This is a prescribed command-to-pose conversion, not reconstructed movement.
        yield Sample(i,ms,ms,KNOTS[0][1:4],pose(curl),cmd,event is not None,
                     origin='eeg',confirmed=cmd!='REJECT')


def read(folder,entry):
    name=entry['run']
    require(name in ('R09','R10'),'run')
    paths=[folder/(name+ext) for ext in ('.csv','.json')]
    for p,field in zip(paths,('csv','metadata')):
        require(hashlib.sha256(p.read_bytes()).hexdigest()==entry[field],'integrity')
    meta=json.loads(paths[1].read_text(encoding='utf-8-sig'))
    require(meta['source_sha256']==entry['source'] and int(meta['run'])==int(name[1:]) and
            meta['heartbeat_ms']==100 and meta['source']=='PRED' and meta['side']=='right' and
            meta['value_kind']=='estimated' and meta['origin']=='public_historical_replay' and
            meta['trials']==len(meta['decisions']),'metadata')
    with paths[0].open(encoding='utf-8-sig',newline='') as f:
        data=list(csv.reader(f))
    return tuple(historical(data,meta['decisions'])),meta


def replay(folder,out):
    require(not out.is_relative_to(ROOT) and not out.exists(),'new_external_output')
    index=json.loads((folder/'manifest.json').read_text(encoding='utf-8-sig'))
    require(index['schema']=='hs-replay/1' and [r['run'] for r in index['runs']]==['R09','R10'],'manifest')
    streams=[read(folder,r) for r in index['runs']]
    revision=subprocess.check_output(['git','rev-parse','HEAD'],cwd=ROOT,text=True).strip()
    out.mkdir(parents=True)
    rows=[]
    for entry,(frames,meta) in zip(index['runs'],streams):
        name=entry['run']
        trials=pair(out/name,frames,revision)
        save(out/name/'provenance.json',dict(entry=entry,clock=meta['clock'],simulated_clock='playback_ms',
            cross_clock_latency=None,position='fixed_neutral',fingers='scripted_response_to_decoder',
            score='uncalibrated',measured=None,clinical_effect=None))
        for result in reversed(trials):
            s=result['summary']
            again=run(frames,s['mode'],'need_slew',.55)
            require(again==dict(frames=result['frames'],summary={k:s[k] for k in again['summary']}),'order')
            counts=Counter(f.command for f in frames if f.decision)
            require(s['commands']==counts['OPEN']+counts['CLOSE'] and s['reason']=='STOP' and
                    s['first_ms']==frames[-1].ms and not s['completed'],'replay_contract')
            rows.append(dict(name=name,mode=s['mode'],source=entry['source'],paired=s['pair_id'],revision=revision,
                input_hash=s['input_hash'],decisions=sum(counts.values()),counts=dict(counts),accepted=s['commands'],
                wrist='fixed_missing_tracking',frames=len(result['frames']),stop_ms=s['first_ms'],
                task_complete=False,assist_ms=s['assist_ms'],rest_s=sum(f.command=='REST' for f in frames)*.1,
                rest_new_commands=sum(r['command_id']>prev['command_id'] and frames[r['ms']//100].command=='REST'
                                      for prev,r in zip(result['frames'],result['frames'][1:]))))
    table(out/'sdk-pairs.csv',rows)
    print([(r['name'],r['mode'],r['accepted'],r['stop_ms'],r['rest_new_commands']) for r in rows])


if __name__=='__main__':
    replay(Path(sys.argv[1]).resolve(),Path(sys.argv[2]).resolve())
