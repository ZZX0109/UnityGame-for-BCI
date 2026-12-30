"""Read paired CupInputOnlyAdl/Free approach-wrist.ndjson files. Writes only stdout.
Example: python -B -X utf8 audit_wrist.py "path/to/evidence/HOI"
"""
import argparse
import json
import math
from pathlib import Path

def xyz(p):
    return tuple(p[a] for a in 'xyz')

def minus(a,b):
    return tuple(x-y for x,y in zip(a,b))

def dot(a,b):
    return sum(x*y for x,y in zip(a,b))

def mm(v):
    return round(1000*math.sqrt(dot(v,v)),6)

def signed_mm(v):
    return [round(1000*c,6) for c in v]

def rotation_error(a,b):
    x=xyz(a)+(a['w'],)
    y=xyz(b)+(b['w'],)
    cosine=abs(dot(x,y))/math.sqrt(dot(x,x)*dot(y,y))
    return round(math.degrees(2*math.acos(min(1,cosine))),6)

def inspect(rows):
    if not rows:
        raise ValueError('No requests found')
    rejected=[]
    issues=[]
    sequence=[]
    order=-1
    for i,r in enumerate(rows,1):
        axis=xyz(r['axis'])
        if axis not in ((1,0,0),(0,1,0),(0,0,1)):
            raise ValueError(f'Unexpected axis {axis} at request {i}')
        letter='XYZ'[axis.index(1)]
        before=r['before']
        after=r['immediate']
        wrist=xyz(before['wrist']['position'])
        target=xyz(r['goalWorldM'])
        nudge=xyz(r['nudgeM'])
        d=r['errorOnAxisM']
        if r['indexOnAxis']==0:
            order='XYZY'.find(letter,order+1)
            sequence.append(letter)
            if order<0: issues.append([i,'axis_order'])
        elif i==1 or r['indexOnAxis']!=rows[i-2]['indexOnAxis']+1 or axis!=xyz(rows[i-2]['axis']):
            issues.append([i,'axis_index'])
        if i!=r['ordinal'] or not 0<=r['indexOnAxis']<17:
            issues.append([i,'request_order'])
        if abs(d-dot(minus(target,wrist),axis))>1e-6 or abs(d)<.00024999:
            issues.append([i,'axis_error'])
        expected=tuple(x*max(-.02,min(.02,d)) for x in axis)
        if mm(minus(expected,nudge))>.001:
            issues.append([i,'nudge_limit'])
        if r['commandKnown']:
            base=xyz(r['commandBase']['position'])
            requested=xyz(r['requested']['position'])
            if mm(minus(minus(requested,base),nudge))>.001:
                issues.append([i,'requested_offset'])
        if r['accepted']!=r['hasSettled']:
            issues.append([i,'settle_mismatch'])
        if before['step']!=after['step'] or before['render']!=after['render']:
            issues.append([i,'advanced_during_call'])
        if not r['accepted']:
            rejected.append(dict(ordinal=i,axis=letter,step=before['step'],render=before['render'],
              axis_error_mm=round(d*1000,6),nudge_mm=signed_mm(nudge),
              goal_world_mm=signed_mm(target),visible_wrist_mm=signed_mm(wrist),
              requested_world_mm=signed_mm(requested) if r['commandKnown'] else None,
              command_rebase_mm=mm(minus(base,wrist)) if r['commandKnown'] else None,
              immediate_delta_mm=mm(minus(xyz(after['wrist']['position']),wrist)),
              immediate_delta_deg=rotation_error(before['wrist']['rotation'],after['wrist']['rotation']),
              target_joints_changed=before.get('target')!=after.get('target') if before.get('target') else None,
              support_mask=before['mask'] if before['hasContact'] else None,
              gaps_mm=signed_mm(before['gapsM']) if before['hasContact'] else None,
              contact_refusal=before.get('contactReason'),ik_refusal=r.get('ikRefusal'),
              bound_before=before['bound'],bound_after=after['bound']))
    return dict(requests=len(rows),axis_passes=sequence,rejections=len(rejected),
                first_rejection=rejected[0] if rejected else None,other_rejections=rejected[1:],
                trace_issues=issues)

def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('paths',nargs='+',type=Path,help='file or directory containing approach-wrist.ndjson')
    args=parser.parse_args()
    files=set()
    for path in args.paths:
        if path.is_dir():files.update(path.rglob('approach-wrist.ndjson'))
        elif path.is_file():files.add(path)
        else:parser.error(f'Not found: {path}')
    if not files:parser.error('No approach-wrist.ndjson files found')
    bad=0
    for path in sorted(files):
        try:
            rows=[json.loads(s) for s in path.read_text(encoding='utf-8-sig').splitlines() if s.strip()]
            report=inspect(rows)
            bad+=bool(report['trace_issues'])
            print(json.dumps(dict(path=str(path),**report),ensure_ascii=False,allow_nan=False))
        except (KeyError,ValueError,TypeError,ZeroDivisionError,OSError) as e:
            print(json.dumps(dict(path=str(path),invalid=str(e)),ensure_ascii=False))
            bad+=1
    # A refusal is an observation. This status only describes audit integrity.
    return 1 if bad else 0

if __name__=='__main__':
    raise SystemExit(main())

