"""Read local B release evidence only. Emit a short index without personal traces."""
import csv
from pathlib import Path
import hashlib
import re
import sys
from xml.etree import ElementTree as ET
import json


def export(path,rows):
    with path.open('x',encoding='utf-8-sig',newline='') as f:
        w=csv.DictWriter(f,fieldnames=list(rows[0]))
        w.writeheader()
        w.writerows(rows)


def main(v,registry,out):
    out.mkdir()
    base=v/'BFullPlay'
    def cases(batch):
        return {x.get('name'):x for x in ET.parse(v/batch/'results.xml').iter('test-case')}
    def capture(tag,types):
        with (base/'archived/evidence/HOI'/tag/'events.ndjson').open(encoding='utf-8-sig') as f:
            for line in f:
                row=json.loads(line)
                if row.get('kind') in types:
                    yield row
    runs={k:cases(k) for k in ('BPlay2','BFullPlay','BExchange','BWrap')}
    full=runs['BFullPlay']
    with registry.open(encoding='utf-8-sig') as f:
        transfers=[r for r in csv.DictReader(f) if '.DeskExchange' in r['用例'] and
                   re.search(r'Expected: 1\s+But was:\s+0',r['原始首差'])]
    assert len(transfers)==7
    rows=[]
    for r in transfers:
        case=full[r['用例'].split('.')[-1]]
        assert case.get('fullname')==r['用例']
        rows.append(dict(case=r['用例'],initial=r['原始首差'],latest=case.get('result')))
    export(out/'transfer-count.csv',rows)
    ticks=[]
    for tag,data in runs.items():
        if 'DeskExchangeCylinderFromLeft' not in data:continue
        r=data['DeskExchangeCylinderFromLeft']
        for line in r.findtext('output').splitlines():
            if not line.startswith('Free cylinder Left tick='):continue
            val=dict(x.split('=') for x in line.split()[3:])
            ticks.append(dict(batch=tag,primary=tag=='BFullPlay',result=r.get('result'),tick=val['tick'],
                         y_mm=val['y'],vy=val['vy'],spin=val['spin'],worst_mm=val['worst'],ccd=val['ccd']))
        assert [int(x['tick']) for x in ticks if x['batch']==tag]==list(range(19))
    export(out/'release407.csv',ticks)
    tray=list(capture('input-CarryTray-041501',{'task','skin'}))
    fail=next(r for r in tray if r['kind']=='task' and r['step']>347 and '失去支撑' in r['status'])
    k=fail['step']
    masks=[dict(step=r['step'],side=r['hand'],mask=r['mask'],digit=r['digit'],gap_mm=r['gap']*1000,
                twoSupports=next(t['twoSupports'] for t in tray if t['kind']=='task' and t['step']==r['step']))
           for r in tray if r['kind']=='skin' and r['id']==610 and abs(r['step']-k)<=3 and r['digit'] in (0,1)]
    assert len(masks)==28 and k==452
    export(out/'tray610.csv',masks)
    notes={'IndependentLoadPosePauseLandingAndReturn':'73 mm，张开后回零 70 步，腕偏差 13.98626 mm，限值 0.15 mm',
           'WrapEvidence':'加载后首个 lab.Detailed 断言，未载入细网格。BWrap 仅作环境对照',
           'TwoHandsPlayConcurrentPianoChordFromSpatialContacts':'4 次双指接近后再等 8 帧，首次检查 onset 为 1，要求 2',
           'CarryByTwoHandles':f'任务步 {k}，{fail["status"]}，右侧 mask 下一步归零',
           'DeskExchangeCylinderFromLeft':'释放后 tick 10，最小距离 −0.940464 mm，限值 −0.5 mm'}
    for case,tag in [('ContinuousDieRoll','input-Die-041521'),('ContinuousPenWalk','input-Pen-041555')]:
        rows=[x for x in capture(tag,{'training'}) if x['phase']=='Holding']
        first=next(x for x in rows if x['refusal'])
        end=rows[-1]
        notes[case]=f"持有后首拒绝 {first['step']} {first['refusal']}。终帧 {end['step']} Holding，稳定 {end['stableSteps']} 步"
    with (base/'archived/evidence/HOI/replay-042325-pour-041549/timeline.csv').open(encoding='utf-8-sig') as f:
        movie=list(csv.DictReader(f))
    assert len(movie)==521 and all(float(x['received_l'])==0 and x['scored']=='False' for x in movie)
    notes['CapturePourControlReplay']=f"第 {movie[-1]['fixed_step']} 步终止，521 帧接收量均 0，未暂停或计分"
    failures=[]
    for x in ET.parse(base/'results.xml').iter('test-case'):
        if x.get('result')!='Failed':continue
        name=x.get('name')
        place=x.findtext('failure/stack-trace').splitlines()[0].replace('\\','/').split('/')[-1]
        failures.append(dict(case=x.get('fullname'),start_utc=x.get('start-time'),xml='BFullPlay/results.xml',
           first_observable=notes[name],assertion=place,detail=' '.join(x.findtext('failure/message').split()),
           repeat=json.dumps({k:t[name].get('result') for k,t in runs.items() if k!='BFullPlay' and name in t})))
    assert len(failures)==len(notes)==8
    export(out/'first-failures.csv',failures)
    print(len(failures),'failures,',len(transfers),'archived transfer count failures,',len(ticks),'release samples')


if __name__=='__main__':
    main(*map(Path,sys.argv[1:]))
