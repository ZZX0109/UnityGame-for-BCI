"""Match original desktop inputs to their own Unity case and preserve contact windows."""
import csv, json, hashlib, math, re, sys, xml.etree.ElementTree as ET
from datetime import datetime, timezone, timedelta
from pathlib import Path
from collections import defaultdict
from pour_window import coverage, rows_csv, records, write_json, WINDOW, TOL

ROOT = Path(__file__).resolve().parents[1]
CLIPS = ROOT.parent / 'Opt/evidence/HOI'
TASKS = {'input-CutPotato': ((605,1),), 'input-UnscrewLid': ((607,1),),
         'input-CapPen': ((609,0),(608,1)), 'input-CarryTray': ((610,0),(610,1)),
         'pour': ((601,0),(602,1)), 'adl': ((601,0),)}
def stamp(text):
    return datetime.strptime(text, "%Y-%m-%d %H:%M:%SZ").replace(tzinfo=timezone.utc)
def identify(p,cases):
    # Unity reports times only to whole seconds. Fail closed on a tie.
    prefix,clock=p.parent.name.rsplit('-',1)
    if prefix not in TASKS or not re.fullmatch('[0-9]{6}',clock):return None
    t=datetime.fromtimestamp(p.stat().st_mtime,timezone.utc)
    start=datetime.strptime(clock,'%H%M%S').time()
    times=[datetime.combine(t.date()+timedelta(days=k),start,tzinfo=timezone.utc) for k in (-1,0,1)]
    matches=[x for x in cases if 'Hoi' in x.get('fullname') and any(
        stamp(x.get('start-time')) <= u <= stamp(x.get('end-time')) for u in times)]
    if len(matches)>1:
        # Adjacent NUnit intervals can share a truncated UTC second. Require the
        # full live recording to fit, including its final flush in the same run.
        created=datetime.fromtimestamp(p.stat().st_ctime,timezone.utc)
        if created>t or not any(0<=(created-u).total_seconds()<1 for u in times):return None
        matches=[x for x in matches if stamp(x.get("start-time"))<=created<=t<
                 stamp(x.get("end-time"))+timedelta(seconds=1)]
    if len(matches)!=1:return None
    return matches[0],prefix

def read(path):
    inputs,task,initial={}, {}, {}
    points=defaultdict(lambda:defaultdict(dict))
    check=hashlib.sha256()
    for d,line in records(path):
        check.update(line)
        kind=d.get('kind')
        if kind=='initial':
            if d['id'] in initial:raise ValueError('duplicate geometry')
            initial[d['id']]=d
        if kind=='task':task[d['step']]=d
        if kind=='input':
            k=d['step']
            if d['source']!='SyntheticDesktop' or d['session']!=path.parent.name:
                raise ValueError('unexpected origin or session')
            if inputs and (k<=next(reversed(inputs)) or d['fixedS']<=inputs[next(reversed(inputs))]['fixedS']):
                raise ValueError('invalid physical clock')
            inputs[k]={key:d[key] for key in ('step','fixedS','receivedS','render','left','right','source','session','dt')}
        if kind=='skin':
            key=(d['id'],d['hand'])
            frame=points[key][d['step']]
            if d['digit'] in frame:raise ValueError('duplicate digit')
            frame[d['digit']]=d
    if not inputs or check.hexdigest()!=hashlib.sha256(path.read_bytes()).hexdigest():
        raise ValueError('empty or changing trial')
    return inputs,task,initial,points,check.hexdigest()

def analyse(data,key):
    inputs,task,initial,points,digest=data
    obj,side=key
    sidekey=('left','right')[side]
    geo=initial[obj]
    enter=geo['enter']
    rows={}
    for i,inp in inputs.items():
        r=rows[i]=dict(inp)
        digits=points[key].get(i,{})
        r['状态']=task.get(i,{}).get('status','')
        r['有效']=sorted(digits)==list(range(5)) and all(v['valid'] and math.isfinite(v['gap']) for v in digits.values())
        if not r['有效']:continue
        first=digits[0]
        if any((a['generation'],a['held'],a['mask'])!=(first['generation'],first['held'],first['mask']) for a in digits.values()):
            raise ValueError('hand state differs by finger')
        values=[digits[j]['gap'] for j in range(5)]
        r.update({k:first[k] for k in ('mask','held','state','generation','epoch','revision','refusal')})
        r.update(dict(zip(('拇mm','食mm','中mm','环mm','小mm'),[round(x*1000,6) for x in values])))
        r['最近m'],r['次近m']=sorted(values)[:2]
    active=[i for i,r in rows.items() if r[sidekey]]
    valid=[i for i in active if rows[i]['有效']]
    held=[i for i in valid if rows[i]['held']]
    nearest=[i for i in valid if rows[i]['最近m']<=enter]
    two=[i for i in valid if rows[i]['次近m']<=enter]
    absent=[i for i in active if not rows[i]['有效']]
    lost=[i for i in valid if i-1 in rows and rows[i-1][sidekey] and rows[i-1].get('held') and not rows[i]['held']]
    missing=sorted(set(range(min(inputs),max(inputs)+1))-inputs.keys())
    if missing:return {'诊断':'输入缺步','缺步':str(missing)},{}
    if not active:return {'诊断':'该手未请求持有'},{}
    if absent:
        reason,center='指部采样不足',absent[0]
    elif lost:
        reason,center='持有指令中断开，核对释放命令',lost[0]
    elif held:
        reason,center='有持有，另查任务与释放',held[0]
    elif not nearest:
        reason,center='没有指端进入距离范围',min(valid,key=lambda i:rows[i]['最近m'])
    elif not two:
        reason,center='仅单指曾进入距离范围',nearest[0]
    else:
        reason,center='至少两指进入距离范围但无持有，另查对向与仲裁',two[0]
    start=inputs[center]['fixedS']
    window={i:dict(r,相对秒=round(r['fixedS']-start,6)) for i,r in rows.items() if abs(r['fixedS']-start)<=WINDOW+TOL}
    summary={'诊断':reason,'中心步':center,'意图起步':active[0],'意图末步':active[-1],
             '首次近指步':nearest[0] if nearest else '', '首次二指步':two[0] if two else '',
             '首次持有步':held[0] if held else '','有效持有步':len(held),'缺指步':len(absent),
             '次近最小mm':round(min(rows[i]['次近m'] for i in valid)*1000,6) if valid else '',
             '进入间距mm':enter*1000,'尺寸mm':str([round(k*1000,4) for k in geo['dimensions'].values()]),
             '练习':task.get(center,{}).get('practice',''),'输入SHA256':digest,**coverage(inputs,center,'fixedS')}
    return summary,window

def output(batch):
    folder=ROOT/batch
    assert folder.parent==ROOT and (folder/'exit.txt').exists()
    tests=list(ET.parse(folder/'tests.xml').iter('test-case'))
    lo=(folder/'args.txt').stat().st_mtime
    hi=(folder/'exit.txt').stat().st_mtime
    out=folder/'抓取窗口'
    assert not out.exists()
    lines=[];windows={};ambiguous=[]
    status=folder/'status.txt'
    branch=status.read_text(encoding='utf-8-sig').splitlines()[0] if status.exists() else ''
    clips=ROOT.parent/'A-Sim-1229/evidence/HOI' if branch=='## qa/neuralife-a-isolated-1229' else CLIPS
    for p in sorted(clips.glob('*/events.ndjson')):
        if not lo<=p.stat().st_mtime<=hi or p.parent.name.rsplit('-',1)[0] not in TASKS:continue
        match=identify(p,tests)
        if match is None:ambiguous.append(p.parent.name);continue
        x,prefix=match
        data=read(p)
        for obj,side in TASKS[prefix]:
            report,window=analyse(data,(obj,side))
            name=p.parent.name+'-'+str(obj)+'-'+('L','R')[side]+'.csv'
            lines.append({'用例':x.get('fullname'),'原结果':x.get('result'),'原始目录':p.parent.name,
                          '物体':obj,'手侧':side,'逐步窗口':name if window else '',**report})
            if window:windows[name]=list(window.values())
    assert lines
    out.mkdir()
    for path,rows in [(out/'汇总.csv',lines)]+[(out/k,v) for k,v in windows.items()]:
        rows_csv(path,rows,list(dict.fromkeys(key for row in rows for key in row)))
    write_json(out/'未配对.json',ambiguous)
    print(batch,len(lines),'sides',len(windows),'windows','ambiguous',ambiguous)
if __name__=='__main__':
    for arg in sys.argv[1:]:output(arg)
