"""Compare three-target choices from a single session. Uses only observations preceding confirmation.

A = fixed centre prior; B = head; C = eye; D = head/eye/wrist majority.
A modality needs two consecutive independent hits on the same target. Zero
means tracked but off-target, -1 means lost. Only the final uninterrupted
run contributes. A lead starts when the second matching hit was read, not
at the first hit or a device's lastUpdateTime. Proxies stay labelled.
"""
import argparse
import json
import math
from collections import Counter
from pathlib import Path
from statistics import mean

WINDOW_S = 0.50
MAX_AGE_S = 0.15
WRIST_SOURCES = ('MouseProxy', 'RightController')


def finite(x):
    return type(x) in (int, float) and math.isfinite(x)


def channel(samples, name, begin, stop):
    """Monotonic read times and device update stamps have separate origins."""
    run = []
    latest_eye = last_frame = last_source = None
    for r in samples:
        hit, t = r.get(name), r['unity_time_s']
        valid = type(hit) is int and 0 <= hit <= 3
        age = 0.
        if name == 'eye':
            update, age = r.get('eye_time_s'), r.get('eye_age_s')
            if not finite(update) or update < 0 or (latest_eye is not None and update < latest_eye):
                run.clear()
                continue
            valid &= finite(age) and 0 <= age <= MAX_AGE_S
            if update == latest_eye:
                # A reread never adds evidence or refreshes an old lock. Reject
                # conflicting clocks conservatively using the older age bound.
                if not valid:
                    run.clear()
                elif run:
                    t0, original, a0 = run[-1]
                    run[-1] = t0, original, max(a0, age-(t-t0))
                continue
            latest_eye = update
        if name == 'wrist':
            source = r.get('wrist_source')
            valid &= source in WRIST_SOURCES
            if source != last_source:
                run.clear()
            last_source = source
        if not valid or t - age < begin:
            run.clear()
            continue
        if last_frame == r['frame'] or (run and t == run[-1][0]):
            continue
        last_frame = r['frame']
        if run and t - run[-1][0] > MAX_AGE_S:
            run.clear()
        run.append((t, hit, age))

    fresh = bool(run) and stop - run[-1][0] + run[-1][2] <= MAX_AGE_S + 1e-9
    eligible = fresh and len(run) >= 2
    if not eligible:
        return dict(valid=False, target=None, lead_s=None, updates=len(run))
    # Availability counts even if a valid signal points between targets.
    target = run[-1][1]
    first = len(run) - 1
    while first > 0 and run[first-1][1] == target:
        first -= 1
    stable = target > 0 and first < len(run)-1
    return dict(valid=True, target=target if stable else None,
                lead_s=stop-run[first+1][0] if stable else None, updates=len(run),
                available_lead_s=stop-run[1][0])


def predict(samples, begin, stop):
    """No cue, selected ID, or end reason is passed to this function."""
    head, eye, wrist = [channel(samples, key, begin, stop) for key in ('head', 'eye', 'wrist')]
    inputs = head, eye, wrist
    ready = all(x['valid'] for x in inputs)
    votes = Counter(x['target'] for x in inputs if x['target'])
    winner = next((k for k, v in votes.items() if v >= 2), None) if ready else None
    lead = None
    if winner:
        # Two agreeing channels plus availability of the third, all before confirmation.
        agreeing = sorted((x['lead_s'] for x in inputs if x['target'] == winner), reverse=True)
        lead = min(agreeing[1], *(x['available_lead_s'] for x in inputs))
    return dict(A=dict(valid=begin < stop, target=2 if begin < stop else None,
                       lead_s=stop-begin if begin < stop else None),
                B=head, C=eye, D=dict(valid=ready, target=winner, lead_s=lead)), wrist


def evaluate(start, samples, end):
    opening = start['unity_time_s']
    stop = end['unity_time_s'] if end else opening
    begin = max(opening, stop-WINDOW_S)
    if not end or end['frame'] <= start['frame']:
        begin = stop
    columns = ('unity_time_s','frame','head','eye','eye_time_s','eye_age_s','wrist','wrist_source')
    before = [{k:s.get(k) for k in columns} for s in samples
              if end and s['unity_time_s'] < stop and s['frame'] < end['frame']]
    # Pass only the observations. The label joins after the four estimates are locked.
    models, wrist = predict(before, begin, stop)
    selected = end['selected'] if end else 0
    sources = {r.get('wrist_source') for r in before
               if r['unity_time_s'] >= begin and r.get('wrist_source') in WRIST_SOURCES}
    source = next(iter(sources)) if len(sources) == 1 else 'Mixed' if sources else 'Unavailable'
    return dict(attempt=start['attempt'], stage=start.get('stage','cup'),
                requested=start['requested'], selected=selected, assist=end.get('assist') if end else None,
                reason=end['reason'] if end else 'missing_end', duration_s=stop-opening if end else None,
                compliant=(selected == start['requested']) if selected and start['requested'] else None,
                wrist_source=source, wrist=wrist, models=models,
                common=bool(selected) and all(p['valid'] for p in models.values()))


def ratio(x, n):
    return x/n if n else None


def metrics(attempts):
    confirmed = [a for a in attempts if a['selected']]
    # A self-selected destination is not an independent experimental label.
    cued = [a for a in confirmed if a['requested']]
    n = len(cued)
    result = dict(total=len(attempts), confirmed=len(confirmed), unconfirmed=len(attempts)-len(confirmed),
                  free_confirmed=len(confirmed)-n, followed_cue=sum(a['compliant'] for a in cued),
                  wrong_choice=sum(not a['compliant'] for a in cued),
                  mean_completion_s=mean(a['duration_s'] for a in confirmed) if confirmed else None, models={})
    for model in 'ABCD':
        pairs = [(a['models'][model],a['selected']) for a in cued]
        scored = [(p,y) for p,y in pairs if p['target'] is not None]
        k = len(scored)
        correct = sum(p['target'] == y for p,y in scored)
        result['models'][model] = dict(available=sum(p['valid'] for p,_ in pairs), scored=k,
            correct=correct, wrong=k-correct, abstained=n-k,
            accuracy_scored=ratio(correct,k), error_rate_scored=ratio(k-correct,k),
            accuracy_confirmed=ratio(correct,n), abstention_rate=ratio(n-k,n),
            mean_lead_s=mean(p['lead_s'] for p,_ in scored) if k else None)
    return result


def compare(session, rows):
    trial = session['trial_id']
    attempts, seen = [], set()
    start = None
    excluded_late_samples = 0
    last_time = last_frame = -1
    for r in rows:
        number, t, frame = r['attempt'], r['unity_time_s'], r['frame']
        if not trial or r['trial_id'] != trial or type(number) is not int or number < 1:
            raise ValueError('Missing trial, mixed IDs or invalid attempt')
        if not finite(t) or t < 0 or t < last_time or type(frame) is not int or frame < max(last_frame,0):
            raise ValueError('Invalid or reversed Unity clock')
        last_time, last_frame = t, frame
        stage = r.get('stage','cup')
        if stage not in ('cup','pad'):
            raise ValueError('Unknown selection stage')
        key = number,stage
        if r['event'] == 'start':
            allowed = (0,) if stage=='pad' else (0,1,2,3) if 'stage' in r else (1,2,3)
            if start or key in seen or type(r['requested']) is not int or r['requested'] not in allowed:
                raise ValueError('Invalid or overlapping prompt')
            if stage=='pad':
                cup = attempts[-1] if attempts else None
                if not (cup and cup['stage']=='cup' and cup['attempt']==number and cup['requested']==0
                        and cup['selected'] and cup['reason']=='confirmed'):
                    raise ValueError('Missing free cup confirmation before pad')
            start, samples, active = r, [], key
            seen.add(key)
        elif r['event'] == 'sample' and key in seen and (not start or key != active):
            excluded_late_samples += 1
        elif not start or key != active:
            raise ValueError('Observation outside an active attempt')
        elif r['event'] == 'sample':
            samples.append(r)
        elif r['event'] == 'end':
            if type(r['selected']) is not int or r['selected'] not in (0,1,2,3) or not isinstance(r['reason'],str):
                raise ValueError('Invalid confirmation')
            attempts.append(evaluate(start,samples,r))
            start = None
        else:
            raise ValueError('Unknown event')
    if start:
        attempts.append(evaluate(start,samples,None))

    sources = sorted({a['wrist_source'] for a in attempts})
    return dict(trial_id=trial, build_sha=session.get('build_sha'), input_source=session.get('input_source'),
                provenance=session.get('provenance','unknown'), window_s=WINDOW_S, max_age_s=MAX_AGE_S,
                all_trials=metrics(attempts), common=metrics([a for a in attempts if a['common']]),
                by_stage={s:metrics([a for a in attempts if a['stage']==s]) for s in ('cup','pad')},
                by_wrist_source={s:metrics([a for a in attempts if a['wrist_source']==s]) for s in sources},
                excluded_late_samples=excluded_late_samples, attempts=attempts)


def read_trial(folder):
    folder = Path(folder)
    session = json.loads((folder/'session.json').read_text(encoding='utf-8-sig'))
    with (folder/'choice.ndjson').open(encoding='utf-8-sig') as f:
        return compare(session,(json.loads(line) for line in f if line.strip()))


def report(data):
    yield f"{data['trial_id']}  {data['provenance']}  {data['input_source']}  {', '.join(data['by_wrist_source'])}"
    yield 'A 固定中间　B 头向　C 眼动　D 头眼腕表决。选择提示与确认结果均未用于预测。'
    stages = data['by_stage']
    if data['all_trials']['free_confirmed']:
        yield (f"自由确认杯子 {stages['cup']['free_confirmed']} 次，杯垫 {stages['pad']['free_confirmed']} 次。"
               "按提示选择和预测评分只统计有提示的确认。")
    for title,key in [('全体','all_trials'),('共同有效且已确认','common')]:
        group = data[key]
        yield (f"{title} {group['total']} 次，未确认 {group['unconfirmed']}，"
               f"按提示选择 {group['followed_cue']}，选错目标 {group['wrong_choice']}。")
        for model, stats in group['models'].items():
            sec = stats['mean_lead_s']
            lead = '缺测' if sec is None else f'{sec*1000:.1f} ms'
            yield (f"  {model} 可评分 {stats['scored']}，预测正确 {stats['correct']}，"
                   f"预测错误 {stats['wrong']}，已确认中弃权 {stats['abstained']}，平均提前 {lead}")
    yield '这是选择前的目标对照。鼠标或手柄方向仅作手腕代理，不能证明抓握预判能力。'


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder',type=Path)
    parser.add_argument('--json',action='store_true')
    args = parser.parse_args()
    data = read_trial(args.folder)
    print(json.dumps(data,ensure_ascii=False,indent=2,allow_nan=False) if args.json else '\n'.join(report(data)))
