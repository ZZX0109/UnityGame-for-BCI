"""Review O05–07 and O15–17 geometry. All displayed numbers use the 3D scanner."""
import csv
import dataclasses
import json
from pathlib import Path
import subprocess
import sys
import numpy as np
from .common import ROOT, require, pose
from .envelope import articulated, assembly, configurations, inspect


def generate(folder):
    require(not folder.is_relative_to(ROOT) and not (folder/'assembly.html').exists(),'external_new_view')
    revision=subprocess.check_output(['git','rev-parse','HEAD'],cwd=ROOT,text=True).strip()
    data={}
    with (folder/'envelope/envelopes.csv').open(encoding='utf-8-sig') as f:
        old={(r['side'],r['size'],r['mechanism'],r['articulated'],int(r['frame'])):r
             for r in csv.DictReader(f)}
    require(len(old)==1476,'missing_scan')
    checks=0
    for default in configurations():
        for mount,args in [('normal',{}),('shift',dict(shift=.003,tilt=-.04)),('tilt',dict(shift=-.002,tilt=.05))]:
            m=dataclasses.replace(default,**args)
            for mechanism in ('link','tendon','capture'):
                for flex in (False,True):
                    key='/'.join((m.side,m.size,mount,mechanism,'moving' if flex else 'fixed'))
                    frames=[]
                    for i in range(41):
                        q=pose(1-abs(20-i)/20)
                        h,c,d=(articulated if flex else assembly)(m,q,mechanism,i>20)
                        metrics=inspect(m,q,mechanism,i>20,flex)
                        if mount=='normal':
                            oldrow=old[m.side,m.size,mechanism,str(flex),i]
                            require(all(abs(float(oldrow[k])-metrics[k])<1e-6 for k in
                                ('clearance_mm','index_tip_mm','axis_mm','release_mm','strap_mm')),'scan_mismatch')
                            checks+=1
                        points=[np.round(v*1000,3).tolist() for v in (h,c,d)]
                        frames.append([*points,metrics])
                    data[key]=frames
    doc=dict(source=revision,mm=True,checks=checks,replay=json.loads((folder/'results.json').read_text())['revision'],
             guide_mm=1000*default.mount[2],strap=default.strap,groups=data)
    html=Path(__file__).with_name('assembly.html').read_text(encoding='utf8')
    with (folder/'assembly.html').open('x',encoding='utf8') as f:
        f.write(html.replace('/*MODEL*/',json.dumps(doc,separators=(',',':'),allow_nan=False)))
    print(len(data),'groups',checks,'matching original frames')


if __name__=='__main__':
    generate(Path(sys.argv[1]).resolve())
