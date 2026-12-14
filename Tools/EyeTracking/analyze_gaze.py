"""Analyze a Neuralife Eye Lab CSV on this computer only. Python 3.9+, stdlib."""
import argparse
import csv
import html
import json
import math
import os
from collections import Counter, defaultdict
from pathlib import Path
from statistics import fmean


def scalar(s):
    if s is None or not s.strip():
        return None
    n = float(s)
    if not math.isfinite(n):
        raise ValueError("Non-finite measurement")
    return n


def vec(row, prefix):
    v = tuple(scalar(row[prefix + c]) for c in 'xyz')
    return v if None not in v else None


def angle(a, b):
    cross = (a[1]*b[2]-a[2]*b[1], a[2]*b[0]-a[0]*b[2], a[0]*b[1]-a[1]*b[0])
    return math.degrees(math.atan2(math.hypot(*cross), sum(x*y for x, y in zip(a, b))))


def fields(s):
    return dict(token.split('=', 1) for token in s.split(';') if '=' in token)


def mean(values):
    return fmean(values) if values else None


def rms(values):
    return math.sqrt(fmean(x*x for x in values)) if values else None


def analyze(rows):
    samples = [r for r in rows if r['event'] == 'sample']
    options = fields(rows[0]['result']) if rows[0]['event'] == 'begin' else {}
    cutoff = float(options.get('ivt_deg_s', 30))
    duration = float(options.get('min_s', .1))
    prev = active = None
    ivt = idt = False
    count = Counter()
    error = defaultdict(list)
    offsets = defaultdict(list)
    static_steps = []
    smooth_steps = []
    speed_diff = []
    error_diff = []
    recoveries = []
    dropout = None
    # Recompute angular speed and the duration gate without trusting Unity labels.
    for r in samples:
        t = scalar(r['time_s'])
        raw = vec(r, 'dir_')
        filtered = vec(r, 'filtered_d')
        if t is None:
            raise ValueError('Missing sample clock')
        if r['valid'] != '1':
            if raw or filtered:
                raise ValueError('Invalid sample carries a ray')
            if prev:
                count['loss'] += 1
                dropout = t
            prev = None
            ivt = idt = False
            continue
        if not raw or not filtered or abs(math.hypot(*raw)-1) > .001 or abs(math.hypot(*filtered)-1) > .001:
            raise ValueError('Missing or non-unit direction')
        count['valid'] += 1
        if dropout is not None:
            recoveries.append(t-dropout)
            dropout = None
        target = r['expected_id']
        primed = r['error_deg'] != ''
        if primed:
            stim = vec(r, 'stimulus_')
            origin = vec(r, 'origin_')
            ideal = tuple(x-y for x, y in zip(stim, origin))
            e = angle(raw, ideal)
            error_diff.append(abs(e-float(r['error_deg'])))
            error[target].append(e)
            if r['offset_m']:
                offsets[target].append(float(r['offset_m'])*1000)
        dt = t-prev[0] if prev else None
        if not prev or dt <= 0 or dt > .15:
            if prev:
                count['gap'] += 1
            active = t
            ivt = idt = False
        else:
            step = angle(prev[1], raw)
            speed = step/dt
            if speed >= cutoff:
                active = t
            if r['world_deg_s']:
                speed_diff.append(abs(float(r['world_deg_s'])-speed))
            if r['task']=='NinePoints' and target==prev[3] and primed and prev[4]:
                static_steps.append(step)
                smooth_steps.append(angle(prev[2], filtered))
        quiet = t-active+1e-7 >= duration
        count['ivt_disagreements'] += int(quiet != (r['ivt']=='1'))
        count['ivt'] += int(quiet and not ivt)
        count['idt'] += int(r['idt']=='1' and not idt)
        count['saccades'] += int(bool(r['saccade_candidate_s']))
        count['assisted'] += int('near_score=' in r['result'])
        count['lock'] += int('Lock' in r['transition'].split('|'))
        ivt, idt = quiet, r['idt']=='1'
        prev = (t, raw, filtered, target, primed)
    events = Counter(r['event'] for r in rows)
    accepted = [fields(r['result']) for r in rows if r['event']=='select']
    contacts = [float(r['offset_m'])*1000 for r in rows if r['event']=='contact_Down' and r['offset_m']]
    heats = [(*vec(r, 'point_'), float(r['dwell_s'])) for r in rows if r['event']=='heat_voxel']
    end = fields(rows[-1]['result']) if rows[-1]['event']=='end' else {}
    by_region = {key:dict(n=len(values), mean_deg=mean(values), mean_mm=mean(offsets[key]))
                 for key,values in sorted(error.items())}
    return dict(task=rows[0]['task'], source=rows[0]['source'], options=options, samples=len(samples),
                valid_fraction=count['valid']/len(samples) if samples else None, lost=count['loss'],
                gap=count['gap'], recoveries_s=recoveries, ivt_runs=count['ivt'], idt_runs=count['idt'],
                saccade_candidates=count['saccades'], assisted_frames=count['assisted'], locks=count['lock'],
                ivt_disagreements=count['ivt_disagreements'], speed_mae_deg_s=mean(speed_diff),
                mean_target_deg=mean([x for group in error.values() for x in group]),
                max_error_recompute_delta_deg=max(error_diff, default=None), targets=by_region,
                static_rms_raw_deg=rms(static_steps), static_rms_filtered_deg=rms(smooth_steps),
                confirms=len(accepted), correct=sum(r.get('correct')=='True' for r in accepted),
                contacts=events['contact_Down'], contact_pairs=len(contacts), mean_contact_mm=mean(contacts),
                constraint_acquired=events['constraint_acquired'], task_holds=events['task_hold'],
                complete_record=bool(events['end']), last_result=end, heat_xyzt=heats)


def read_file(path):
    part = []
    with path.open(encoding='utf-8-sig', newline='') as f:
        for row in csv.DictReader(f):
            if None in row or None in row.values():
                raise ValueError(f'{path.name}: wrong CSV field count')
            if part and (row['event']=='begin' or (part[0]['task'],part[0]['source']) != (row['task'],row['source'])):
                yield analyze(part)
                part = []
            part.append(row)
            if row['event']=='end':
                yield analyze(part)
                part = []
    if part:
        yield analyze(part)

def fmt(v, precision=2):
    return '—' if v is None or v=='' else f'{float(v):.{precision}f}'


def projected(points, a, b):
    bins = Counter()
    for point in points:
        bins[(point[a],point[b])] += point[3]
    x,y = zip(*bins)
    cx,cy = (max(x)+min(x))/2,(max(y)+min(y))/2
    scale = min(420/max(.2,max(x)-min(x)),230/max(.2,max(y)-min(y)))
    high = max(bins.values())
    dots=[]
    for (x,y),sec in sorted(bins.items(),key=lambda t:t[1]):
        weight = math.sqrt(sec / high)
        color = f'hsl({181-148*weight:.0f},80%,58%)'
        dots.append(f'<circle cx="{240+(x-cx)*scale:.2f}" cy="{137-(y-cy)*scale:.2f}" '
                    f'r="{2+7*weight:.1f}" fill="{color}" opacity="{.5+weight*.47:.2f}">'
                    f'<title>({x:.3f}, {y:.3f}) m · {sec:.3f} s</title></circle>')
    return '<svg viewBox="0 0 480 274" role="img" aria-label="空间停留时间">' + ''.join(dots) + '</svg>'


def page(data):
    parts = ["""<!doctype html><html lang="zh"><meta charset="utf-8"><meta name="viewport" content="width=device-width">
<title>Neuralife 眼动分析</title><style>
body{background:#eff6f6;color:#163344;font:16px/1.6 "Microsoft YaHei",sans-serif;max-width:1060px;margin:5vh auto;padding:0 18px}
b,small{color:#087972}h1{font-size:32px;margin:4px 0}h2{font-size:21px}section{background:white;margin:18px 0;padding:14px 24px;border-radius:14px}
span{padding:4px 10px;background:#dbf3ee;font-size:14px;border-radius:6px}span.mock{background:#fff0d7;color:#914b08}
p{margin:9px 0}.grid{display:grid;grid-template-columns:repeat(auto-fit,minmax(140px,1fr));gap:10px}
.grid div{background:#f1f6f7;padding:12px;border-radius:9px;font-size:13px}.grid strong{display:block;font-size:22px}
svg{display:block;background:#122c3c;border-radius:10px;width:100%}details{margin:11px 0}summary{cursor:pointer;color:#087972}
table{width:100%;text-align:left}td,th{border-bottom:1px solid #dbe7e9;padding:4px 0}footer{font-size:13px}
</style><b>NEURALIFE　/　EYE LAB</b><h1>视线与交互回放分析</h1>
<p>每次任务独立统计。相机、头部朝向和鼠标只用于流程验证。三维热图按原始命中时间着色，越暖表示停留越久，悬停可查看秒数。</p>"""]
    for n,item in enumerate(data,1):
        src = item['source']
        badge = 'OpenXR 眼动通道' if src=='OpenXREye' else f'模拟或头向 · {html.escape(src)}'
        cls = '' if src=='OpenXREye' else 'mock'
        parts.append(f'<section><h2>{n:02}　{html.escape(item["task"])}　<span class="{cls}">{badge}</span></h2>')
        if not item['complete_record']:
            parts.append('<p>未收到结束事件，数据不完整。</p>')
        valid = item['valid_fraction']
        cards = [('采样帧',item['samples']),('有效帧',fmt(100*valid,1)+'%' if valid is not None else '—'),
                 ('中断 / 时间缺口',f"{item['lost']} / {item['gap']}"),('I-VT / I-DT 段',f"{item['ivt_runs']} / {item['idt_runs']}"),
                 ('扫视候选',item['saccade_candidates']),('锁定次数',item['locks'])]
        parts.append('<div class="grid">'+''.join(f'<div>{label}<strong>{val}</strong></div>' for label,val in cards)+'</div>')
        if item['task']=='NinePoints':
            parts.append(f"<p>目标平均角误差 {fmt(item['mean_target_deg'])}°　点内相邻帧 RMS　原始 {fmt(item['static_rms_raw_deg'],3)}°　滤波 {fmt(item['static_rms_filtered_deg'],3)}°</p>")
            if src=='OpenXREye':
                result = item['last_result']
                parts.append(f"<p>相对首个有效样本，头部转角最大 {fmt(result.get('head_range_deg'))}°　眼相对头部转角最大 {fmt(result.get('eye_in_head_deg'))}°。请结合逐点命中检查。</p>")
            parts.append('<table><tr><th>区域</th><th>有效帧</th><th>平均误差 °</th><th>平面偏移 mm</th></tr>')
            for j in range(1,10):
                v = item['targets'].get(str(j),{})
                parts.append(f'<tr><td>{j}</td><td>{v.get("n",0)}</td><td>{fmt(v.get("mean_deg"))}</td><td>{fmt(v.get("mean_mm"),1)}</td></tr>')
            parts.append('</table>')
        elif item['task'].startswith('Pursuit'):
            parts.append(f"<p>目标平均角误差 {fmt(item['mean_target_deg'])}°　估计追随滞后 {fmt(item['last_result'].get('lag_s'))} s</p>")
        elif item['task'] in ('Search','Selection'):
            parts.append(f"<p>确认 {item['confirms']} 次　正确 {item['correct']} 次</p>")
        else:
            end = item['last_result']
            parts.append(f"<p>接触 {item['contacts']}　实际约束建立 {item['constraint_acquired']}　运动学持有 {item['task_holds']}　"
                         f"注视与抓握匹配 {fmt(end.get('matches'),0)} / {fmt(end.get('scored'),0)}　"
                         f"同期同物体接触偏差 {fmt(item['mean_contact_mm'])} mm（{item['contact_pairs']} 对）</p>")
        points = item['heat_xyzt']
        if points:
            parts.append('<details><summary>查看三维停留热图的三个投影</summary><div class="grid">')
            for name,a,b in [('XY',0,1),('XZ',0,2),('YZ',1,2)]:
                parts.append(f'<div>{name}　世界坐标{projected(points,a,b)}</div>')
            parts.append('</div></details>')
        parts.append(f"<small>Python 独立复算　I-VT 分歧 {item['ivt_disagreements']} 帧　角速度平均绝对差 {fmt(item['speed_mae_deg_s'],4)} °/s　"
                     f"目标角度最大绝对差 {fmt(item['max_error_recompute_delta_deg'],5)}°</small></section>")
    return ''.join(parts)+'<footer>仅供开发核验。坐标和时间精度受 CSV 舍入影响。空值表示证据不足。无设备标定和实测时，不能由模拟结果推断眼动准确度。</footer></html>'


def main():
    default = Path.home()/'AppData/LocalLow/DefaultCompany/Neuralife Eye Lab/EyeLab'
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('files', nargs='*', type=Path, help='CSV files. Default is the latest Windows session.')
    parser.add_argument('-o','--out',type=Path)
    args = parser.parse_args()
    files = args.files or sorted(default.glob('*.csv'), key=os.path.getmtime)[-1:]
    if not files:
        parser.error('No local CSV found. Record an Eye Lab session first.')
    data = [dict(filename=p.name, **part) for p in files for part in read_file(p)]
    if not data:
        parser.error('No Eye Lab data rows')
    dest = args.out or files[0].with_suffix('')
    dest.mkdir(parents=True,exist_ok=True)
    (dest/'summary.json').write_text(json.dumps(data, ensure_ascii=False, indent=2, allow_nan=False),encoding='utf-8')
    (dest/'report.html').write_text(page(data),encoding='utf-8')
    print(f"{len(data)} segments, {sum(x['samples'] for x in data)} samples, {sum(x['ivt_disagreements'] for x in data)} IVT disagreements")
    print(dest/'report.html')


if __name__ == '__main__':
    main()
