"""Generate anonymized protocol-shaped samples in a temporary directory only."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile


def main(exe):
    with tempfile.TemporaryDirectory() as tmp:
        path=Path(tmp)/'sample'
        def check(mode,rows,valid=True):
            path.write_text(''.join((x if isinstance(x,str) else json.dumps(x))+'\n' for x in rows))
            result=subprocess.run([*exe,'read',mode,str(path)],capture_output=True,text=True)
            assert result.returncode==(0 if valid else 2) and 'private-test' not in result.stdout+result.stderr,(mode,result)
            if not valid:
                assert not result.stdout
                return
            return json.loads(result.stdout)
        def pair(i,side):
            pos=dict(x=-.18 if side=='Left' else .18,y=.05,z=.1)
            rot=dict(x=0,y=0,z=0,w=1)
            return dict(frame=i,receivedTime=i*.02,side=side,dynamicSequence=i,units='m',
                valid=[True]*26,tracked=[dict(position=pos,rotation=rot)]*26,isRigidOrigin=True,
                trackingToWorld={f'e{x}{y}':int(x==y) for x in range(4) for y in range(4)})
        frames=[pair(i,s) for i in range(1,4) for s in ('Left','Right')]
        good=check('arms',frames)
        assert good['count']==3 and good['rawToDisplayMm']<.001
        check('arms',frames[:-1],False)
        check('arms',frames[:2]+frames,False)
        frames[3]['valid'][0]=False
        check('arms',frames,False)
        events=[dict(schema='assessment/06.1',session='private-test',trial=2,seq=i+1,quality='OK',phase=p,
                     time=i*.25,objectId=4) for i,p in enumerate(['Ready','Contact','Lift'])]
        assert check('assessment',events)['contactToLiftMs']==250
        check('assessment',[dict(events[2],seq=1)],False)
        check('assessment',events[:2]+[dict(events[2],objectId=5)],False)
        check('assessment',events[:2]+[dict(events[2],trial=3)],False)
        drive=['trial_id,t_us,input_source,x_m,z_m,yaw_deg,valid,authorized']
        drive+=['private-test,%s,sim,%s,0,0,%s,True'%(i*20000,i*.01,i!=2) for i in range(4)]
        assert abs(check('orbit',drive)['distanceM']-.01)<.00001
        assert check('orbit',drive[:1]+drive[2:])['distanceM'] is None
        check('orbit',drive+drive[1:],False)
        signal=[dict(tMs=i*50,appliedMs=i*50+10,valid=True,activation=v) for i,v in enumerate([0,.5,.89])]
        assert check('emg',signal)['n']==3
        assert check('emg',signal+signal)['missing']
        assert check('emg',[dict(signal[0],valid=False)])['modelApertureMm'] is None
        print('14 synthetic offline file cases OK',flush=True)


if __name__=='__main__':
    main(['dotnet',Path(__file__).resolve().parent/'bin/Debug/net8.0/R5.dll'])
