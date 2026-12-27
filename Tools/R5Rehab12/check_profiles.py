"""Exercise R5's scalar mapping against the existing Elena and R4 G2 configuration."""
import json
from pathlib import Path
import subprocess
import sys

from motor import REV

here=Path(__file__).resolve().parent
elena=here.parents[1]/'Assets/VirtualHand/Resources/Rig/ElenaFF/ElenaNativeRig_R.asset'
profile=elena.read_text().splitlines()


def controls(name):
    i=profile.index('  '+name+':')+1
    return [float(s.removeprefix('  - ')) for s in profile[i:i+20]]


def main():
    asset='Assets/VirtualHand/Experiments/InspireG2/Resources/G2Model.json'
    g2=json.loads(subprocess.check_output(['git','-C',sys.argv[1],'show',REV+':'+asset]))
    assert g2['side']=='Right' and g2['version']=='TianGong-01adf773-SI-1'
    assert [g2['names'][i] for i in (3,5)]==['right_middle_yaw_joint','right_index_yaw_joint']
    params=[controls('openControls'),controls('fistControls'),g2['lo'],g2['hi'],controls('pinchControls')]
    raw=subprocess.check_output(['dotnet',here/'bin/Debug/net8.0/R5.dll','profiles'],text=True,input=json.dumps(params)+'\n')
    rows=[json.loads(line) for line in raw.splitlines()]
    assert len(rows)==303 and rows[0]==params[1] and rows[100]==params[0]
    checks=0
    assert rows[202]==params[4] and rows[-1]==params[0] and rows[202]!=rows[0]
    for j,angles in enumerate(rows[101:202]):
        assert len(angles)==13 and angles[3]==angles[5]==0
        assert all(lo<=v<=hi for lo,v,hi in zip(g2['lo'],angles,g2['hi']))
        for link in g2['nodes']:
            if link['drive']<0:
                continue
            value=angles[link['drive']]*link['ratio']+link['offset']
            assert link['lower']-1e-6<=value<=link['upper']+1e-6
            checks+=1
        for v,opened,closed in zip(rows[j],*params[:2]):
            assert abs(v-(opened*j+closed*(100-j))/100)<1e-6
        for v,opened,closed in zip(rows[j+202],params[0],params[4]):
            assert 0<=v<=1 and abs(v-(opened*j+closed*(100-j))/100)<1e-6
    print('Elena fist + pinch 20 controls x101 each, RH5 13 drives x101, including',checks,'link limit checks OK')


if __name__=='__main__':
    main()
