"""Cross-check authorized offline three-hand simulation, without exporting geometry."""
from pathlib import Path
import csv,hashlib,json,sys,xml.etree.ElementTree as ET
root=Path(__file__).resolve().parents[1]
for run in sys.argv[1:]:
 b=root/run
 assert b.parent==root and (b/'exit.txt').exists()
 test=next(c for c in ET.parse(b/'tests.xml').iter('test-case') if c.get('fullname')=='Neuralife.G2.Play.HandSyncPlay.WrapEvidence')
 rows=[]
 paths=sorted((b/'sync').glob('*_*_*.sync.ndjson'))
 for p in paths:
  mode,offset,yaw=map(int,p.name.split('.')[0].split('_'))
  values=[json.loads(line) for line in p.open(encoding='utf-8-sig')]
  assert len(values)==300
  assert all(x['seq']==i and x['t_ms']==25*i and x['source']=='SIM' and x['clock']=='sim_tick_25ms' for i,x in enumerate(values))
  digest=hashlib.sha256(p.read_bytes()).hexdigest()
  for hand in ('EL','G','RH'):
   y=[x[hand] for x in values]
   picks=lambda f:[i for i,s in enumerate(y) if s[f]]
   grip,lift,release=map(picks,['grip','lifted','released'])
   bad=[i for i in grip if not (y[i]['side_wrap'] and y[i]['palm_support'] and y[i]['support_frames']>=3)]
   if mode>=2 and test.get('result')=='Passed':
    assert all(r['assist']==('glove_preposition_only' if mode==3 else 'off') for r in values)
    assert not bad and not picks('dropped')
    if mode==2 and hand=='G':
     # Unassisted five-channel glove is the negative control (HandSyncPlay.cs, 449-455).
     assert not grip and not lift and not release
    else:
     assert lift and len(release)==1 and min(lift)<release[0] and not y[-1]['grip']
     assert y[-1]['object_m']['y']>.09 and y[-1]['height_mm']<1
    assert all(y[i]['geometry_valid'] for i in range(len(y)))
   rows.append([run,test.get('result'),mode,offset,yaw,hand,len(values),len(grip),len(lift),max(s['height_mm'] for s in y),len(release),release[:1],len(picks('dropped')),len(bad),digest])
 assert len(rows)==36
 with (b/'三手包握.csv').open('x',encoding='utf-8-sig',newline='') as output:
  w=csv.writer(output)
  w.writerow('批次,XML原结果,模式,初始偏移mm,偏航度,手型,物理步,持有步,抬升步,最大高度mm,释放次数,首次释放序号,掉落步,持有但支撑不足步,轨迹SHA256'.split(','))
  w.writerows(rows)
 print(run, len(rows),'model trials',sum(1 for r in rows if r[2]>=2 and r[10]==1 and not r[12] and not r[13]),'supported releases (mode 2/3)')
