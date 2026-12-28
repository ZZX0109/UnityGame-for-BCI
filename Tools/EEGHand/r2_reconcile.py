"""Reconcile source-clock results, a local/PC2 reference, Unity logs and UDP replies."""
import argparse
import json
import math
from pathlib import Path
import statistics

EPS = 1e-9


def read(folder):
    return json.loads((folder/'manifest.json').read_text()), lines(folder/'pred.jsonl')


def lines(path):
    return [json.loads(line) for line in path.read_text(encoding='utf-8-sig').splitlines()]


def require(ok, message):
    if not ok:
        raise ValueError(message)


def latency(values):
    values = sorted(values)
    if not values:
        return None
    return dict(median=statistics.median(values), p95=values[math.ceil(.95*len(values))-1],
                maximum=max(values))


def validate(manifest, rows):
    require(manifest['hz'] == 512 and manifest['clock']=='gdf_samples'
            and manifest['origin']=='historical' and manifest['nature']=='measured'
            and manifest['model']['threshold']==.60, 'unexpected source or threshold')
    expected = 18 if manifest['mode']=='cued' else (manifest['samples']-1024)//128+1
    require(len(rows)==expected and len({r['trial'] for r in rows})==expected, 'trial coverage')
    last = sent = 0
    for i,r in enumerate(rows,1):
        require(r['session']==manifest['session'] and r['seq']==i and last < r['sample'] <= r['block_end']
                <= manifest['samples'] and r['available_s']==r['sample']/512, 'source order or time')
        last = r['sample']
        if r['quality']!='ok':
            require(r['command']=='REJECT' and r['score'] is None and not r['sent'], 'unsafe gap')
            continue
        require(r['source']=='PRED' and r['origin']=='historical' and r['nature']=='inferred'
                and r['assist']=='none' and r['side']=='right' and r['mode']==manifest['mode']
                and r['build']==manifest['build'] and r['hz']==512 and r['unit']=='score01'
                and r['clock']==manifest['clock'] and r['device']=='ofner-gdf'
                and 'actual' not in r, 'prediction metadata')
        require(r['arrived_ns'] <= r['computed_ns'] <= r['mono_ns'] and r['mono_ns']>sent,
                'local clock order')
        sent = r['mono_ns']
        if manifest['speed']=='1x':
            require(r['release_lag_ms'] >= 0, 'early block')
        require(0 <= r['score'] <= 1 and r['prediction'] in ('OPEN','CLOSE','REST')
                and r['command']==(r['prediction'] if r['score']>=.60 else 'REJECT'), 'threshold')


def reconcile(folder, reference, unity=None, export=None):
    m, rows = read(folder)
    baseline, ref = read(reference)
    validate(m,rows)
    validate(baseline,ref)
    for k in ('sha256','subject','run','model','mode','clock','hz','samples','build',
              'channels','units','invalid_samples'):
        require(m[k]==baseline[k], 'manifest mismatch '+k)
    errors = []
    for r,b in zip(rows,ref,strict=True):
        for k in ('trial','sample','command','quality','prediction'):
            require(r[k]==b[k],f"reference mismatch {r['seq']} {k}")
        if r['score'] is not None:
            errors.append(abs(r['score']-b['score']))
    require(max(errors,default=0) <= EPS,'score mismatch')
    summary = dict(status='PASS',session=m['session'],sample_count=m['samples'],
                   duration_s=m['duration_s'], elapsed_s=m['elapsed_s'],speed=m['speed'],
                   decisions=len(rows),max_score_delta=max(errors,default=0),
                   rejections=sum(r['command']=='REJECT' for r in rows),
                   block_wait_ms=latency([r['release_lag_ms'] for r in rows if r['release_lag_ms'] is not None]),
                   compute_ms=latency([r['compute_ms'] for r in rows]),
                   export_matches=None,unity_matches=None,rtt_ms=None,rx_ms=None)
    if export:
        data = json.loads(export.read_text())
        require(data['source']=='PRED' and data['source_sha256']==m['sha256']
                and data['subject']==f"S{m['subject']:02}" and int(data['run'])==m['run']
                and data['model']==m['model']['method'] and data['display_hold_ms']==2000
                and data['inference_latency_ms'] is None and m['mode']=='cued'
                and m['model']['training_subject']==m['subject'], 'wrong PRED export')
        for a,b in zip(rows,data['decisions'],strict=True):
            require(all(a[k]==b[k] for k in ('trial','available_s','command')), 'export mismatch')
        summary['export_matches'] = len(rows)
    if unity:
        receipts = lines(unity)
        replies = lines(folder/'acks.jsonl')
        rtt, rx, deltas = [], [], []
        prev = 0
        for r,a,b in zip(rows,receipts,replies,strict=True):
            require(r['sent'] and a==b['ack'] and a['accepted'] is True and a['reason']=='ok',
                    'missing/rejected Unity ACK')
            for k in ('session','trial','sample','seq','command','mono_ns','source','quality',
                      'device','unit','clock','origin','nature','side','hz','mode','build','assist','v'):
                require(r[k]==a[k],f'Unity mismatch {k}')
            require(abs(a['score']-r['score'])<=EPS and a['rx_ticks']>prev and a['frequency']>0
                    and a['display_assist']=='expiry_2s','Unity score, order or assistance')
            prev = a['rx_ticks']
            deltas.append(abs(a['score']-r['score']))
            rtt.append((b['received_ns']-r['mono_ns'])/1e6)
            require(rtt[-1]>=0,'negative RTT')
            if a['shared_clock']:
                require(a['rx_clock']=='QPC' and m['host']=='127.0.0.1','unverified shared clock')
                rx.append(a['rx_ticks']*1000/a['frequency']-r['mono_ns']/1e6)
                require(0 <= rx[-1] <= rtt[-1]+.001, 'invalid QPC time')
        summary.update(unity_matches=len(receipts),rtt_ms=latency(rtt),rx_ms=latency(rx),
                       unity_score_delta=max(deltas),unity_build=receipts[0]['unity_build'])
    return summary


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('run',type=Path)
    p.add_argument('reference',type=Path)
    p.add_argument('out',type=Path)
    p.add_argument('--unity',type=Path)
    p.add_argument('--export',type=Path)
    args = p.parse_args()
    try:
        result = reconcile(args.run,args.reference,args.unity,args.export)
    except (ValueError,KeyError,TypeError,OSError) as exc:
        result = dict(status='FAIL',reason=str(exc))
    with args.out.open('x') as f:
        json.dump(result,f,indent=2,allow_nan=False)
    print(result)
    raise SystemExit(int(result['status']!='PASS'))
