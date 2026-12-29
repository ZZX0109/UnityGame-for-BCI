"""B5. Trace a synthetic neuralife.motor/1 fixture through the actual gate and desk observer."""
from dataclasses import replace
import itertools
import json
from pathlib import Path
import sys
from .common import ROOT, require, table, save, freeze
from .challenges import motor_gate
from .experiment import script, run, score


def packets(frames,case):
    for f in frames:
        terminal=f.seq==len(frames)-1
        decision=f.seq>0 and not terminal
        command='STOP' if terminal else 'REST' if not decision or case=='rest' else (
                'CLOSE' if f.controls[0]>=.1 else 'OPEN')
        yield dict(session='B-synthetic',model='fixture-no-decoder',seq=f.seq,
                   tMs=f.ms,v='neuralife.motor/1',side='right',origin='external',
                   decision=decision and case!='rest',command=command,quality='ok')


def study(out):
    require(not out.resolve().is_relative_to(ROOT),'external')
    out.mkdir()
    results=[]
    for case in ('reference','rest','conflict','gaze','unconfirmed','blocked_contact'):
        reference=tuple(script(fault='empty' if case=='blocked_contact' else ''))
        folder=out/case
        folder.mkdir()
        path=folder/'intent.jsonl'
        raw=list(packets(reference,case))
        path.write_text(''.join(json.dumps(r)+'\n' for r in raw),encoding='utf8')
        obs=tuple(motor_gate(path,reference))
        frames=tuple(replace(f,conflict=case=='conflict',confirmed=case!='unconfirmed',
                      origin='gaze' if case=='gaze' else 'motor/1') for f in obs)
        save(folder/'input.json',freeze(frames))
        for mode in ('R','T'):
            result=run(frames,mode,'need_slew',.55,seed=17)
            trace=result['frames']
            save(folder/(mode+'.json'),result)
            s=result['summary']
            require(s['reason']=='STOP' and not s['completed'],'terminal')
            before=trace[:-1]
            reached,events,reason,_=score(before)
            # Diagnostic observation only. STOP is still the single authoritative terminal state.
            accepted=[r for r in raw if r['decision'] and r['command']=='CLOSE']
            executed=[r for r in before if max(r['model'][3:])>.1]
            record=dict(case=case,mode=mode,source='synthetic',input_hash=s['input_hash'],
                decoder_accuracy=None,received_close_decisions=len(accepted),
                authorized_commands=s['commands'],first_hand_ms=executed[0]['ms'] if executed else None,
                first_held_ms=next((r['ms'] for r in before if r['owner']),None),
                stages_before_stop=len(events),withdrawn_before_stop=reached,
                observed_reason=reason,terminal=s['reason'],task_complete=s['completed'],
                post_stop=sum(r['target'] is not None for r in trace if r['ms']>=s['first_ms']))
            results.append(record)
            if case in ('rest','conflict','gaze','unconfirmed'):
                require(not executed and not s['commands'] and not reached,'unauthorized')
            if case=='blocked_contact':require(executed and not reached,'empty')
            require(record['post_stop']==0,'after_stop')
    table(out/'stages.csv',results)
    print(len(results),'synthetic paths, before STOP only',sum(r['withdrawn_before_stop'] for r in results))


if __name__=='__main__':
    study(Path(sys.argv[1]))
