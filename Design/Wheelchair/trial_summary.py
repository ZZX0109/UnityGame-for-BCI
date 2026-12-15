"""Read one indoor-2/3 trial without changing the recording. Use --json for machine output."""
import argparse
import csv
import json
import math
from collections import Counter, defaultdict, deque
from pathlib import Path

MAX_LEAD_S = .15  # Unity monotonic time. Never compare a look timestamp to physics time.


def number(value):
    try:
        n = float(value)
        return n if math.isfinite(n) else None
    except (TypeError, ValueError):
        return None


def observations(timeline):
    by_event = defaultdict(deque)
    sources = defaultdict(lambda: dict(rows=0, valid=0, targets=Counter(), updates=0, rereads=0))
    last = prior = None
    updates = {}
    for r in timeline:
        kind, t = r['event'], number(r.get('unity_time_s'))
        if t is None or t < 0 or (last is not None and t < last):
            t = None
        last = t
        if t is None or r.get('valid') == 'False' or kind in ('pause','resume','blur','focus','input_lost'):
            prior = None
        if kind == 'look':
            source, target = r['source'], r['target_id']
            s = sources[source]
            s['rows'] += 1
            prior = None  # an empty hit, source switch or loss breaks continuity
            if r['valid'] == 'True' and source != 'Off':
                s['valid'] += 1
                clock = number(r.get('source_time_s'))
                read_age = number(r.get('input_age_s'))
                if read_age is not None and read_age < 0:
                    read_age = None
                new_update = None
                # Device time is only ordered within a source. Estimate age in Unity
                # time using the measured age at read, never subtract a device timestamp.
                if clock is not None and t is not None:
                    prev = updates.get(source)
                    if prev is None or clock > prev[0]:
                        s['updates'] += 1
                        new_update = True
                        updates[source] = (clock,t,read_age)
                    elif clock == prev[0] and t >= prev[1]:
                        s['rereads'] += 1
                        new_update = False
                        if prev[2] is not None and read_age is not None:
                            read_age = max(read_age, prev[2] + (t-prev[1]))
                    else:
                        read_age = None
                else:
                    read_age = None
                if target and t is not None:
                    s['targets'][target] += 1
                    prior = dict(source=source, target=target, unity_time_s=t,
                                 source_time_s=clock, input_age_s=read_age, new_update=new_update)
        elif kind != 'physics':
            age = t - prior['unity_time_s'] if prior else None
            look = None
            if age is not None and 0 < age <= MAX_LEAD_S:
                device_age = prior['input_age_s']
                event_age = None if device_age is None else device_age + age
                look = dict(prior, lead_s=age, event_input_age_s=event_age,
                            fresh_input=None if event_age is None else event_age <= MAX_LEAD_S)
            # t_us identifies the copy of this event in events.csv, never the nearest look.
            by_event[r['t_us'], kind, r['reason']].append((t, look))
    return sources, by_event


def summarize(session, drive, events, timeline=()):
    trial = session['trial_id']
    for rows in (drive, events, timeline):
        if not trial or any(r.get('trial_id') != trial or None in r or None in r.values() for r in rows):
            raise ValueError('Mixed trial IDs or malformed CSV')
    steps = {r['t_us']: r for r in drive}
    if not steps or len(steps) != len(drive):
        raise ValueError('Missing drive log or duplicate physics time')
    sources, pairs = observations(timeline)
    route, attempts, counts = [], [], Counter()
    scores = defaultdict(lambda: dict(paired=0, route_hits=0, look_hits=0))
    fresh_pairs = Counter()
    docked = passed = at_table = False
    pending = slot = None
    for r in events:
        stamp, kind, reason = r['t_us'], r['event_type'], r['reason']
        matches = pairs[stamp, kind, reason]
        t, look = matches.popleft() if matches else (None, None)
        item = dict(event=kind, t_us=int(stamp), unity_time_s=t, prior_look=look,
                    reason=reason, object_id=r['object_id'], chair_part=r['chair_part'])
        if kind in ('park','docked'):
            step = steps.get(stamp, {})
            item.update(dock_error_m=number(step.get('dock_error_m')),
                        heading_error_deg=number(step.get('heading_error_deg')))
        route.append(item)
        counts[kind] += 1
        # Paired descriptive check only. Both candidates precede the same observed milestone.
        label = {'door_cleared':'Door', 'cup_attempt':'Cup'}.get(kind)
        if kind == 'park' and reason == 'in_zone':
            label = 'Dock'
        if label and look:
            baseline = 'Cup' if at_table else 'Dock' if passed else 'Door'
            if look['fresh_input'] is True:
                fresh_pairs[look['source']] += 1
            score = scores[look['source']]
            score['paired'] += 1
            score['route_hits'] += int(baseline == label)
            score['look_hits'] += int(look['target'] == label)
        if kind == 'door_cleared':
            passed = True
        elif kind in ('docked','dock_cancelled'):
            docked = kind == 'docked'
        elif kind in ('table_enter','table_exit'):
            at_table = kind == 'table_enter'
        elif kind == 'cup_reset':
            slot = reason.split(';')[0]
        elif kind == 'cup_attempt':
            fields = dict(v.split('=',1) for v in reason.split(';') if '=' in v)
            center = [number(fields.get(k)) for k in ('x_m','y_m','z_m')]
            pending = dict(slot=fields.get('slot',slot), hand=fields.get('hand') or r['chair_part'],
                           mode=fields.get('mode'), pointer=fields.get('input'), reach_m=number(fields.get('reach_m')),
                           start_position_m=center if None not in center else None,
                           after_dock=docked and at_table, prior_look=look, held=False,
                           lifted=False, outcome='incomplete', reason='missing_end', t_us=int(stamp))
            attempts.append(pending)
        elif pending and kind in ('cup_held','cup_lifted'):
            pending[kind[4:]] = True
        elif pending and kind in ('cup_failed','cup_placed'):
            pending.update(outcome=kind[4:], reason=reason.partition(';')[0])
            pending = None
    source = session['input_source']
    return dict(trial_id=trial, scene=session['scene_version'], build_sha=session.get('build_sha'),
                input_source=source, provenance=session.get('provenance') or ('Replay' if source=='Replay' else 'unknown'),
                door_width_m=session['door_width_m'], drive_rows=len(drive), event_rows=len(events),
                timeline_rows=len(timeline), counts=counts, ended_docked=docked, events=route,
                kinematic_attempts=attempts, look_sources=sources, max_lead_s=MAX_LEAD_S,
                candidate_comparison=scores or None, fresh_input_pairs=fresh_pairs)


def load_trial(folder):
    def rows(filename):
        with (folder / filename).open(encoding='utf-8-sig', newline='') as stream:
            return list(csv.DictReader(stream))
    session = json.loads((folder / 'session.json').read_text(encoding='utf-8-sig'))
    return session, rows('drive.csv'), rows('events.csv'), rows('timeline.csv') if (folder / 'timeline.csv').exists() else []


def read_trial(folder):
    return summarize(*load_trial(folder))


def write_replay(path, summary, session, drive):
    """Single-file viewer. Only numeric poses plus the public summary are embedded."""
    if path.suffix.lower() not in ('.html', '.htm') or path.is_symlink():
        raise ValueError('Choose an HTML output file')
    if summary['scene'] not in ('indoor-2','indoor-3'):
        raise ValueError('Unknown indoor geometry')
    dock = [float(session['dock_xz_m'][k]) for k in ('x','y')]
    frames = []
    for r in drive:
        t = int(r['t_us'])
        if frames and t <= frames[-1][0]:
            raise ValueError('Expected increasing physics times')
        frames.append([t, float(r['x_m']), float(r['z_m']), float(r['yaw_deg']), number(r.get('dock_error_m'))])
    events = [dict(r) for r in summary['events']]
    for r in events:
        if r['event'].startswith('cup_'):
            values = dict(v.split('=',1) for v in r['reason'].split(';') if '=' in v)
            point = [number(values.get(k)) for k in ('x_m','y_m','z_m')]
            if None not in point:
                r['cup_m'] = point
        if r['event']=='door_width' and not 0 < float(r['reason']) < 2:
            raise ValueError('Invalid door width')
    payload = json.dumps(dict(summary,frames=frames,dock=dock,events=events), separators=(',',':'), allow_nan=False)
    template = Path(__file__).with_name('trial_replay.html').read_text(encoding='utf-8')
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(template.replace('__TRIAL__',payload.replace('<',r'\u003c')),encoding='utf-8')


def report(s):
    c = s['counts']
    yield f"{s['trial_id']}  {s['scene']}  {s['input_source']} / {s['provenance']}  门宽 {s['door_width_m']:.2f} m"
    yield (f"驾驶 {s['drive_rows']} 行，事件 {s['event_rows']} 行，时间线 {s['timeline_rows']} 行。"
           f"受阻 {c['blocked_start']} 次，过门 {c['door_cleared']} 次，停靠 {c['docked']} 次，"
           f"撤销 {c['dock_cancelled']} 次，末态{'已' if s['ended_docked'] else '未'}停靠。")
    for r in s['events']:
        look = r['prior_look']
        text = ' '.join(filter(None,[r['event'],r['chair_part'],r['object_id'],r['reason'].partition(';')[0]]))
        if 'dock_error_m' in r:
            text += f"  位置误差 {r['dock_error_m']} m，航向误差 {r['heading_error_deg']}°" if r['dock_error_m'] is not None else "  误差缺测"
        if look:
            text += f"  先前目标 {look['source']}/{look['target']}（提前 {look['lead_s']*1000:.1f} ms）"
            if look['event_input_age_s'] is not None:
                text += f"  事件时输入年龄 {look['event_input_age_s']*1000:.1f} ms"
                if not look['fresh_input']:
                    text += '（超出新输入窗口）'
        yield f"{r['t_us']/1e6:8.3f} s  {text}"
    for i,a in enumerate(s['kinematic_attempts'],1):
        yield f"运动学取放 {i}　{'停靠后' if a['after_dock'] else '停靠未确认'}　{a['outcome']} / {a['reason']}"
    if not s['kinematic_attempts']:
        yield '运动学取放未测。'
    if not s['look_sources']:
        yield '无 look 记录，观察未测。'
    for source, stats in s['look_sources'].items():
        yield f"{source}  有效观察 {stats['valid']}/{stats['rows']}，独立更新 {stats['updates']}，重复读取 {stats['rereads']}，带时钟目标 {dict(stats['targets'])}"
    if not s['candidate_comparison']:
        yield '缺少可配对的先前目标，未比较候选。'
    for source, score in (s['candidate_comparison'] or {}).items():
        yield (f"{source} 离线事件对照 {score['paired']} 对，路线阶段命中 {score['route_hits']}，"
               f"先前目标命中 {score['look_hits']}，确认输入年龄在窗内 {s['fresh_input_pairs'][source]} 对。仅计事件，不能证明驾驶收益。")
    yield '无匹配视线时按缺测处理。该报告不验证真机眼动或物理抓取。'


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('folder', type=Path)
    parser.add_argument('--json', action='store_true')
    parser.add_argument('--html', type=Path, help='Also write a standalone offline route replay')
    parser.add_argument('--synthetic', action='store_true', help='Mark a known legacy test missing provenance')
    args = parser.parse_args()
    logs = load_trial(args.folder)
    data = summarize(*logs)
    if args.synthetic and data['provenance']=='unknown':
        data['provenance'] = 'Synthetic'
    if args.html:
        write_replay(args.html, data, logs[0], logs[1])
    print(json.dumps(data, ensure_ascii=False, indent=2, allow_nan=False) if args.json else '\n'.join(report(data)))
