"""Pure software repetitions for the seeded C4 calibration harness."""
import argparse
import csv
import json
import math
from pathlib import Path
import fit_synthetic as sim

def validate(folder):
    result=json.loads((folder/'fit.json').read_text(encoding='utf-8'))
    assert result['source']=='simulated' and result['software_only']
    assert result['period_us']==sim.PERIOD_US and result['alignment_us']==-sim.CLOCK_US
    series={}
    for f in ('train_commands','train_observed','reverse_predicted','reverse_observed','corner_predicted','corner_observed'):
        with (folder/(f+'.csv')).open(encoding='utf-8') as stream:
            assert stream.readline().strip()==sim.HEADER
            rows=list(csv.reader(stream))
        assert rows and all(len(r)==18 and r[:2]==[f,'simulated'] and r[16:] == ['axle_xz','virtual_flat'] for r in rows)
        observed=f.endswith('observed')
        clock='synthetic_clock' if observed else 'physics_us'
        assert all(r[2]==clock and r[4:7]==[str(sim.PERIOD_US),'True','5'] for r in rows)
        assert all(int(b[3])>int(a[3]) for a,b in zip(rows,rows[1:]))
        if observed:
            assert all(r[7:11]==['']*4 for r in rows)
        else:
            assert all(int(r[3])==n*sim.PERIOD_US and max(abs(float(r[7])),abs(float(r[8])))<=1 for n,r in enumerate(rows))
        if f=='train_commands':
            assert all(r[11:16]==['']*5 for r in rows)
        else:
            assert all(all(math.isfinite(float(v)) for v in r[11:16]) for r in rows)
        series[f]={int(r[3])+(result['alignment_us'] if observed else 0):r for r in rows}
    # Independently align serialized files, never matching by row number.
    # Reproduce every delay sweep from coordinates and signed shortest angles.
    assert series['train_observed'].keys() <= series['train_commands'].keys()
    assert len(series['train_observed'])==result['training']['observed']
    assert len(series['train_commands'])==result['training']['total']
    for name,metrics in result['holdout'].items():
        a=series[name+'_predicted']
        b=series[name+'_observed']
        assert b.keys()<=a.keys()
        assert len(a)==metrics['total'] and len(b)==metrics['observed']
        for expected in [metrics['recovered'],*metrics['sensitivity']]:
            offset=expected['extra_offset_us']
            errors=[]
            for t,row in b.items():
                if t+offset not in a:
                    continue
                obs=list(map(float,row[13:16]))
                pred=list(map(float,a[t+offset][13:16]))
                errors.append((math.dist(obs[:2],pred[:2]),math.remainder(obs[2]-pred[2],360)))
            assert len(errors)==expected['pairs']
            assert abs(errors[-1][0]-expected['last_pair_m'])<1e-9
            for i,k in enumerate(('position_rmse_m','heading_rmse_deg')):
                assert abs(math.sqrt(sum(e[i]**2 for e in errors)/len(errors))-expected[k])<1e-9
    return result

def repeat(folder, count):
    if count<1:
        raise ValueError("Provide a positive number of seeded trials")
    result=validate(folder)
    seed=result['seed']
    train,pulses=sim.training()
    records=[]
    for i in range(count):
        s=seed+3*i
        fit=sim.identify(train,pulses,sim.observe(train,s))
        if i==0:
            assert all(abs(v-result['recovery'][k]['fit'])<1e-9 for k,v in fit.items())
        row={'train_seed':s,**fit}
        for j,name in enumerate(('reverse','corner')):
            with (folder/(name+'_predicted.csv')).open(encoding='utf-8') as f:
                cmd=[(float(r['stick_x']),float(r['stick_y'])) for r in csv.DictReader(f)]
            obs=sim.observe(cmd,s+j+1)
            score=sim.evaluate(sim.propagate(cmd,fit),obs,0)
            base=sim.evaluate(sim.propagate(cmd,sim.BASE),obs,0)
            assert score['position_rmse_m']<base['position_rmse_m']
            if i==0:
                assert all(abs(v-result['holdout'][name]['recovered'][k])<1e-9 for k,v in score.items())
            row.update({name+'_'+k:v for k,v in score.items()})
        records.append(row)
    with (folder/'repetitions.csv').open('w',encoding='utf-8',newline='') as stream:
        writer=csv.DictWriter(stream,fieldnames=list(records[0]))
        writer.writeheader()
        writer.writerows(records)
    for k in records[0]:
        values=[r[k] for r in records]
        print(k,min(values),max(values))

if __name__=='__main__':
    if not __debug__:
        raise SystemExit('Run this validator with assertions enabled')
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--out',type=Path,required=True)
    parser.add_argument('--count',type=int,default=5)
    args=parser.parse_args()
    repeat(args.out,args.count)
