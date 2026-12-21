"""HS03 synthetic feedback replay. No input file, bus, controller or hardware authorization."""
import argparse
import csv
import json
from pathlib import Path

from feedback import LIMITS, audit, number

ROOT = Path(__file__).resolve().parents[2]
MODEL = ROOT/'Assets/VirtualHand/Experiments/InspireG2/Resources/G2Model.json'
FINGERS = ('thumb', 'index', 'middle', 'ring', 'pinky')
# Mechanism.FK.Set, in model coordinates. No assumption about vendor wire order.
ZONES = FINGERS + ('palm_y_plus', 'palm_y_zero', 'palm_y_minus')
CLOCK = 'sim_tick_25ms'
FAULTS = ('normal', 'packet_loss', 'wrong_hand', 'reverse', 'overshoot', 'frozen',
          'duplicate', 'stale', 'split_clock', 'echo_only', 'estimate_only', 'ack_only')


def model_contract():
    """Cross-check identifiers. Publish limits side-by-side, never convert a hardware zero."""
    m = json.loads(MODEL.read_text(encoding='utf-8-sig'))
    drives = sorted((n for n in m['nodes'] if n['drive'] >= 0 and not n['follower']),
                    key=lambda n: n['drive'])
    if (m['side'] != 'Right' or [n['joint'] for n in drives] != m['names'] or
            [n['drive'] for n in drives] != list(range(13)) or
            sorted(m['configIndex']) != list(range(1,14))):
        raise ValueError('unexpected G2 model order')
    channels = [dict(slot=i+1, name=name, config_index=m['configIndex'][i],
                     table40_candidate_deg=[v/10 for v in LIMITS[i]],
                     model_rad=[m['lo'][i],m['hi'][i]])
                for i,name in enumerate(m['names'])]
    return dict(version=m['version'], channels=channels, conversion=None,
                calibration=m['deviceCalibration'], proxy_zones=ZONES, hardware_zone_order=None)


def check_zones(zones):
    if not isinstance(zones,list) or len(zones)!=len(ZONES):
        raise ValueError('zone count')
    for expected,region in zip(ZONES,zones):
        if not isinstance(region,dict) or region.get('name')!=expected:
            raise ValueError('zone order')
        level=region.get('level01')
        if region.get('valid') is True:
            if not number(level) or not 0<=level<=1:
                raise ValueError('invalid zone level')
        elif region.get('valid') is not False or level is not None:
            raise ValueError('invalid zone validity or missing value')


def fixture(device,case,build):
    """Two pre-step and six post-step observations. Inject only after making the control."""
    rh5=device=='rh5'
    fault_ch=4 if rh5 else 1  # index MCP / index bend
    def vector(x):
        if rh5:
            return [round(lo+(hi-lo)*x)/10 for lo,hi in LIMITS]
        return [x]*5
    rows=[]
    for i,response in enumerate((.25,.25,.4,.5,.6,.6,.6,.6)):
        t=i*.025
        ref=vector(.25 if i<2 else .6)
        # Independent fixture sequence, not measured angles, pressure or tactile force.
        row=dict(session='HS03', trial='fault-'+case, device=device, device_version='fixture-v1',
                 build=build, hand='Right', seq=i, rx=round(t+.010,6), clock=CLOCK,
                 target_clock=CLOCK, target_t=round(t,6), unit='deg' if rh5 else 'bend01',
                 quality='fixture', source='simulation', assistance='off', value_kind='preset',
                 command=ref, ack=True, tx_echo=ref.copy(), measured=None, estimate=None,
                 fixture_readback=vector(response), feedback_seq=i, pressure=None)
        if rh5:
            row['hand_id']=1
            row['zones']=[dict(name=z,valid=j!=7,level01=round(response*j/7,4) if j!=7 else None)
                          for j,z in enumerate(ZONES)]
        rows.append(row)
    step=rows[2]
    if case=='wrong_hand': step['hand']='Left'
    if case=='duplicate': step['feedback_seq']=1
    if case=='packet_loss': step['fixture_readback']=None
    if case=='stale': rows[-1]['target_t']=0.
    if case=='split_clock':
        for row in rows: row['target_clock']='unrelated_clock'
    if case=='zone_order':
        step['zones'][0],step['zones'][1]=step['zones'][1],step['zones'][0]
    if case=='zone_validity': step['zones'][-1]['level01']=0.
    if case in ('reverse','overshoot','frozen'):
        for row in rows[2:]:
            value={'reverse':.15,'overshoot':.8,'frozen':.25}[case]
            row['fixture_readback'][fault_ch]=vector(value)[fault_ch]
    if case in ('ack_only','estimate_only','echo_only'):
        for row in rows:
            if case=='estimate_only': row['estimate']=row['fixture_readback']
            if case!='echo_only': row['tx_echo']=None
            row['fixture_readback']=None
    for i,r in enumerate(rows):
        if r['fixture_readback'] is None: r['quality']='missing_readback'
        elif case=='split_clock': r['quality']='unpaired'
        elif i==2 and case in ('wrong_hand','duplicate','zone_order','zone_validity'):
            r['quality']='injected_invalid'
        elif i==len(rows)-1 and case=='stale': r['quality']='injected_invalid'
    return rows


def analyze(rows):
    """Audit a single synthetic replay. Do not promote estimates or echoes to readbacks."""
    first=rows[0]
    device=first['device']
    records=[]
    for r in rows:
        if (r.get('source')!='simulation' or r.get('measured') is not None or
            any(r.get(k)!=first[k] for k in ('session','trial','device','build','device_version'))):
            raise ValueError('expected one synthetic trial')
        if r.get('hand')!='Right': raise ValueError('wrong hand')
        if device=='rh5': check_zones(r.get('zones'))
        if r['ack']:
            records.append(dict(kind='ACK',rx=r['rx'],clock=r['clock']))
        if r['fixture_readback'] is None:
            continue
        records.append(dict(kind='FIXTURE', device=device, hand_id=r.get('hand_id'),
                            seq=r['feedback_seq'], rx=r['rx'], target_t=r['target_t'],
                            clock=r['clock'],target_clock=r['target_clock'], unit=r['unit'],
                            measured=r['fixture_readback'], target=r['command']))
    return audit(records,device,'FIXTURE',resolution=0.)


def observed(result):
    """Detect this known step challenge only. No hardware fault or accuracy inference."""
    if not result['complete_comparison']:
        return {'rejected':[e[1] for e in result['faults']]}
    flagged={}
    for i,(events,flat) in enumerate(zip(result['observed_changes'],result['longest_flat_after_change'])):
        if any(e['status']=='opposite_direction' for e in events): flagged[i]='reverse'
        elif any(e.get('crossed_target') for e in events): flagged[i]='overshoot'
        elif flat and flat['span_ms']>=125: flagged[i]='frozen'
    return flagged


def run(output,build):
    contract=model_contract()
    output.mkdir(parents=True,exist_ok=True)
    summary=dict(session='HS03',build=build,source='simulation',preset='two_step_fixture_v1',
                 model=contract,hardware_authorized=False,hardware_readback='BLOCKED',
                 hardware_accuracy=None,end_to_end_latency_ms=None,cases=[])
    with (output/'replay.ndjson').open('w',encoding='utf-8',newline='\n') as replay, \
         (output/'channels.csv').open('w',encoding='utf-8',newline='') as table:
        writer=csv.writer(table)
        writer.writerow(['session','trial','device','hand','seq','feedback_seq','target_clock','target_s',
                         'clock','rx_s','name','unit','quality',
                         'command','ack','tx_echo','measured','estimate','fixture_readback'])
        for dev in ('rh5','glove'):
            names=[c['name'] for c in contract['channels']] if dev=='rh5' else FINGERS
            for case in FAULTS+(('zone_order','zone_validity') if dev=='rh5' else ()):
                frames=fixture(dev,case,build)
                for r in frames:
                    replay.write(json.dumps(r,allow_nan=False)+'\n')
                    for i,name in enumerate(names):
                        values=[None if r[k] is None else r[k][i]
                                for k in ('tx_echo','measured','estimate','fixture_readback')]
                        writer.writerow([r['session'],r['trial'],dev,r['hand'],r['seq'],
                                         None if r['fixture_readback'] is None else r['feedback_seq'],
                                         r['target_clock'],r['target_t'],r['clock'],r['rx'],name,
                                         r['unit'],r['quality'],r['command'][i],r['ack'],*values])
                try:
                    audit_result=analyze(frames)
                    detected=observed(audit_result)
                except ValueError as error:
                    audit_result=None
                    detected={'rejected':[str(error)]}
                if case=='normal':
                    matched=detected=={}
                elif case in ('reverse','overshoot','frozen'):
                    matched=detected=={4 if dev=='rh5' else 1:case}
                else:
                    expected={'packet_loss':'sequence gap','wrong_hand':'wrong hand',
                              'duplicate':'duplicate or disordered','stale':'unpaired or stale target',
                              'split_clock':'missing or different target clock','zone_order':'zone order',
                              'zone_validity':'invalid zone validity or missing value'}.get(case,'no feedback')
                    matched=expected in detected.get('rejected',[])
                summary['cases'].append(dict(device=dev,trial=frames[0]['trial'],observed=detected,
                                             test='PASS' if matched else 'FAIL',audit=audit_result))
    passed=sum(c['test']=='PASS' for c in summary['cases'])
    summary.update(passed=passed,total=len(summary['cases']))
    (output/'summary.json').write_text(json.dumps(summary,indent=2,allow_nan=False)+'\n',encoding='utf-8')
    return summary


if __name__=='__main__':
    args=argparse.ArgumentParser(description=__doc__)
    args.add_argument('--build',required=True)
    args.add_argument('--out',type=Path,default=ROOT/'BuildOutput/HandSync/feedback')
    options=args.parse_args()
    result=run(options.out,options.build)
    print(f"{result['passed']}/{result['total']} synthetic replay checks passed")
    raise SystemExit(0 if result['passed']==result['total'] else 1)
