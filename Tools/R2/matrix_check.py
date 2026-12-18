"""Validate human A/B evidence without turning empty, partial or simulated rows into trials."""
import argparse
import csv
import json
import re
from collections import Counter,defaultdict
from pathlib import Path

TEMPLATE=Path(__file__).with_name('test_matrix.csv')
FIXED='配对号 顺序 版本 模式 任务 情形 操作 期望'.split()
FIELDS='构建SHA 匿名测试员 硬件及环境 attempt 观察结果 是否意外脱手 是否穿模 视频 日志'.split()

def read(path):
    with path.open(encoding='utf-8-sig',newline='') as f:
        return list(csv.DictReader(f))

def evidence(path):
    data=defaultdict(set)
    with path.open(encoding='utf-8-sig') as stream:
        for line in stream:
            if not line.strip(): continue
            rec=json.loads(line)
            if rec.get('schema')!='tracked-training/1': continue
            if rec.get('source')!='XRHands/inferred':
                raise ValueError('not an XR Hands session')
            data[rec.get('attempt'),int(rec['mode'])].add(rec['step'])
    return data

def evaluate(path):
    rows,reference=read(path),read(TEMPLATE)
    if len(rows)!=200 or len(reference)!=200: raise ValueError('expected 200 rows')
    groups=defaultdict(list)
    cache,seen={},set()
    totals=Counter()
    results=defaultdict(Counter)
    issues=[]
    for row,expected in zip(rows,reference):
        if any(row.get(k)!=expected[k] for k in FIXED):
            raise ValueError('paired protocol mismatch '+expected['配对号'])
        if not any(row.get(k) for k in FIELDS):
            totals['unrun']+=1
            continue
        try:
            missing=[k for k in FIELDS if not (row.get(k) or '').strip()]
            if missing: raise ValueError('missing '+','.join(missing))
            if not re.fullmatch('[a-fA-F0-9]{7,40}',row['构建SHA']): raise ValueError('bad SHA')
            if row['观察结果'] not in ('通过','失败','不确定'): raise ValueError('unknown verdict')
            if any(row[k] not in ('是','否','不确定') for k in ['是否意外脱手','是否穿模']):
                raise ValueError('unknown annotation')
            log=(path.parent/row['日志']).resolve()
            video=(path.parent/row['视频']).resolve()
            if not video.is_file() or not video.stat().st_size or video==log: raise ValueError('missing video')
            if log not in cache: cache[log]=evidence(log)
            attempt,mode=int(row['attempt']),int(row['模式'])
            # A has no attempt. A single manually clipped trial with an explicit
            # -1 marker is usable for human verdicts only, never device timing.
            if attempt==-1 and row['版本']=='A' and set(cache[log])=={(None,mode)}:
                attempt=None
            if (attempt,mode) not in cache[log]:
                raise ValueError('no matching trial, legacy logs require independent video review')
            if (log,attempt) in seen: raise ValueError('reused trial')
            step=row.get('首次异常步')
            if step and int(step) not in cache[log][attempt,mode]: raise ValueError('bad anomaly step')
            seen.add((log,attempt))
            groups[row['配对号']].append(row)
            totals['indexed']+=1
        except (OSError,ValueError,KeyError,TypeError) as err:
            totals['incomplete']+=1
            issues.append([row['配对号'],row['版本'],str(err)])
    # AB and BA alternate. Always compare B against A and keep different
    # operators, builds and environments separate. No inferred ground truth.
    paired=0
    comparisons=defaultdict(lambda:defaultdict(Counter))
    for pair,group in groups.items():
        if len(group)!=2: continue
        a,b=sorted(group,key=lambda r:r['版本'])
        if any(a[k]!=b[k] for k in ('匿名测试员','硬件及环境')) or a['构建SHA'].lower().startswith(b['构建SHA'].lower()) or b['构建SHA'].lower().startswith(a['构建SHA'].lower()):
            issues.append([pair,'AB','same build or mismatched operator/environment'])
            continue
        paired+=1
        identity=(a['匿名测试员'],a['硬件及环境'],a['任务'],a['情形'],
                  a['构建SHA'].lower(),b['构建SHA'].lower())
        for field,good in [('观察结果','通过'),('是否穿模','否'),('是否意外脱手','否')]:
            if '不确定' in (a[field],b[field]):
                change='uncertain'
            elif a[field]==b[field]:
                change='both_good' if a[field]==good else 'both_bad'
            else:
                change='improved' if b[field]==good else 'regressed'
            comparisons[identity][field][change]+=1
        for row in group:
            key='/'.join(row[k] for k in ('匿名测试员','版本','任务','情形'))
            results[key][row['观察结果']]+=1
    paired_changes=[dict(operator=op,environment=env,task=task,condition=condition,
                         build_a=sa,build_b=sb,outcomes=outcomes)
                    for (op,env,task,condition,sa,sb),outcomes in comparisons.items()]
    return dict(rows=len(rows),paired=paired,counts=totals,manual_verdicts=results,
                paired_changes=paired_changes,issues=issues)

if __name__=='__main__':
    parser=argparse.ArgumentParser()
    parser.add_argument('matrix',type=Path)
    data=evaluate(parser.parse_args().matrix)
    print(json.dumps(data,ensure_ascii=False,indent=2))
    if data['issues']: raise SystemExit(2)
