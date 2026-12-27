"""Re-run the engine-independent studies and reconcile their event denominators."""
import csv
import json
import math
import subprocess


def check(ok, message):
    if not ok:
        raise ValueError(message)


def same(a,b,path):
    if isinstance(a, dict):
        check(a.keys()==b.keys(),path)
        for k in a:
            same(a[k],b[k],f'{path}.{k}')
    elif isinstance(a, list):
        check(len(a)==len(b),path)
        for i,(x,y) in enumerate(zip(a,b)):
            same(x,y,f'{path}[{i}]')
    elif isinstance(a, float):
        check(math.isclose(a,b,rel_tol=.0001,abs_tol=.0002),path)
    else:
        check(a==b,path)


def rows(path):
    with path.open(encoding='utf-8-sig', newline='') as f:
        return list(csv.DictReader(f))


def run(exe, root, reference):
    subprocess.run([*exe,'research',root],check=True,stdout=subprocess.DEVNULL)
    report=json.loads((root/'research.json').read_text())
    same(json.loads((reference/'research.json').read_text()),report,'research')
    gaze=rows(root/'search.csv')
    for sign,side in [(-1,'left'),(1,'right')]:
        visible=[r for r in gaze if r['visible']=='1' and float(r['body_deg'])*sign>0]
        check(report['M04'][side]==dict(visible=len(visible),miss=sum(r['fix_ms']=='' for r in visible)),side)
    check(len(gaze)==report['M04']['items'],'M04 item count')
    face=rows(root/'face.csv')
    check(len(face)==report['M10']['frames'] and
          sum(row['estimated_left']=='' for row in face)==report['M10']['missing'],'M10 left loss')
    mirror=rows(root/'mirror.csv')
    check(len(mirror)==660 and all((int(r['ms'])//10%200 in range(1,190))==(r['eligible']=='1')
                                    for r in mirror),'M02 loss and reacquisition')
    routes=rows(root/'routes.csv')
    check(len(routes)==1000 and len({int(r['seed']) for r in routes})==1000,'M06 seeds')
    check(all(int(r['replanned_mm'])-int(r['original_mm'])==int(r['extra_mm'])>=0 for r in routes),'M06 distance')
    check(max(int(r['extra_mm']) for r in routes)==json.loads((root/'map.json').read_text())['extraMm'],'M06 example')
    check(len(rows(root/'legs.csv'))==240 and len(rows(root/'activation.csv'))==1000,'M01/M11 samples')
    # These two tables do not depend on floating point trigonometry.
    for name in ('routes.csv','search.csv','map.json'):
        check((root/name).read_text()==(reference/name).read_text(),name)
    print(f"R5.1 C# {report['checks']} assertions, aggregate and event counters OK",flush=True)


def artifacts(docs, tools):
    """Check recorded physical outcomes and asset structure, without rerunning physics/Blender."""
    import struct
    from collections import Counter, defaultdict
    from itertools import product
    arm=rows(docs/'Arm3D/trials.csv')
    info=json.loads((docs/'Arm3D/dynamics.json').read_text())
    check(len(arm)==info['trials']==416,'M08 inventory')
    base=[r for r in arm if r['mode']=='normal']
    check(len({r['seed'] for r in base})==len(base)==info['primary']['n']==256,'M08 baseline')
    check(sum(r['event']=='placed' for r in base)==info['primary']['placed'],'M08 placed')
    failed={int(r['seed']) for r in base if r['event']!='placed'}
    stops=json.loads((docs/'Arm3D/stops.json').read_text())
    check(failed==set(info['primary']['failureSeeds'])=={r['seed'] for r in stops},'M08 stop seeds')
    check(not any(r['liftEnabled']!='False' for r in arm if r['mode'] in ('wrong','no_contact')),'M08 unsafe lift')
    for name,group in info['controls'].items():
        batch=[r for r in arm if r['mode']==('cancel' if name=='cancelUncoupled' else name)
               and r['sync']==str(name!='cancelUncoupled')]
        check(len(batch)==group['n']==32 and Counter(r['event'] for r in batch)==group['events'],name)

    pads=rows(docs/'PadStudy/trials.csv')
    info=json.loads((docs/'PadStudy/results.json').read_text())
    keys=set(product(range(128),('pinch','tripod','wrap'),('normal','parked','no_thumb','reduced','slick')))
    check(len(pads)==info['trials']==len(keys),'M11 counts')
    counts=defaultdict(Counter)
    retries=Counter()
    paired={}
    for r in pads:
        seed,mode,condition=int(r['seed']),r['mode'],r['condition']
        keys.remove((seed,mode,condition))
        physical=(r['width_mm'],r['mass_g'],r['shape'])
        check(paired.setdefault(seed,physical)==physical,'M11 unmatched input')
        if condition=='no_thumb':
            check(int(r['opposed_frames'])==0,'M11 missing thumb')
        check((r['retry']=='na')==(condition!='reduced' or r['outcome']=='placed'),'M11 retry group')
        check(bool(r['retry_blocked_by'])==(r['retry']=='ineligible'),'M11 retry gates')
        if r['retry']!='na':
            retries[r['retry']]+=1
        placed=(int(r['stable_frames'])>=30 and int(r['supported_frames'])>=1 and int(r['release_frames'])>=8)
        check((r['outcome']=='placed')==placed,'M11 failure classification')
        counts['/'.join((condition,mode,r['shape']))][r['outcome']]+=1
    check(not keys and counts==info['results'] and retries==info['retries'],'M11 summary')
    rig=json.loads((docs/'RigArt/Checks.json').read_text())['assets']
    check(len(rig)==10,'rig inventory')
    for name,meta in rig.items():
        path=tools/'RigArt/Models'/(name+'.glb')
        raw=path.read_bytes()
        magic,version,size,length,kind=struct.unpack_from('<4sIII4s',raw)
        check((magic,version,size,kind)==(b'glTF',2,len(raw),b'JSON'),name)
        scene=json.loads(raw[20:20+length])
        check(not any('uri' in entry for group in ('buffers','images') for entry in scene.get(group,[])),name+' external resource')
        if meta['bones']:
            check(len(scene['skins'][0]['joints'])==meta['bones'],name+' bones')
            check(len(scene['animations'][0]['channels'])==meta['glb']['channels'],name+' channels')
    print('R5.1 recorded arm/pad evidence and 10 glTF structures reconciled (no physics or rendering)',flush=True)
