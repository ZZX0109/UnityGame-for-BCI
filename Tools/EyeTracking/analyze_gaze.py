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


def interaction(rows):
    """Analyze each trial without using the future contact label to select a gaze target."""
    outcomes, pairings, trials, motions = Counter(), [], [], {}
    timeline, readings, errors = [], set(), []
    segments, moving, phases = [], {}, []
    pending = None
    previous = {}
    dwell = Counter()
    last_sample = None
    starts, consumed, last_episode = {}, set(), {}
    attempts, choices, hold_counts = {}, {}, Counter()
    # Selection presents each of the nine targets once in a permuted order. Search presents one.
    planned = {'Selection': 9, 'Search': 1}.get(rows[0].get('task')) if rows else None
    for r in rows:
        event = r['event']
        if event in ('begin','end','trial_begin','trial_cancel','attempt_end'):
            starts.clear()
        if event in ('begin','end') and not r.get('time_s'):
            continue
        t = float(r['time_s'])
        if planned and r.get('expected_id') and event in ('begin','sample','near_attempt','select'):
            expected = r['expected_id']
            if expected not in choices:
                choices[expected] = dict(first_choice=None, confirms=0, wrong=0, completed=False, elapsed_s=None)
        if event == 'sample':
            if r['source']=='OpenXREye' and r['valid']=='1':
                try:
                    stamp = scalar(r.get('source_time_s'))
                except ValueError:
                    stamp = None
                if stamp is not None:
                    readings.add(stamp)
            if last_sample and r['valid']=='1':
                dt=t-last_sample[0]
                if 0<dt<=.15 and last_sample[1]:
                    dwell[last_sample[1]]+=dt
            last_sample=(t,r['raw_target']) if r['valid']=='1' else None
            continue
        if event=='heat_voxel':
            continue
        side,obj=r['hand'],r['object_id']
        if event=='wrist':
            key=r['hand_source']+'/'+side
            p=vec(r,'point_')
            if p is None:
                previous.pop(key,None)
                moving.pop(key,None)
                continue
            if key in moving:
                a=moving[key]
                if 0<=t-a['time']<=.15:
                    a['length']+=math.dist(p,a['point'])
                    a.update(time=t,point=p)
                else:
                    moving.pop(key)
            m=motions.setdefault(key,dict(path_m=0,peak_m_s=0,samples=0))
            if key in previous:
                time,q=previous[key]
                if 0<t-time<=.15:
                    delta=math.dist(p,q)
                    m['path_m']+=delta
                    m['peak_m_s']=max(m['peak_m_s'],delta/(t-time))
            previous[key]=(t,p)
            m['samples']+=1
            continue
        if event=='pinch_point':
            continue
        timeline.append(dict(time_s=t,event=event,side=side,source=r['hand_source'],
                             target=r['target_id'],object_id=obj,expected=r['expected_id'],result=r['result']))
        info=fields(r['result'])
        key=r['hand_source']+'/'+side
        if event=='reach_start':
            p=vec(r,'point_')
            if p is not None:
                moving[key]=dict(start=t,time=t,point=p,origin=p,length=0)
        elif event=='reach_stop' and key in moving:
            a=moving.pop(key)
            p=vec(r,'point_')
            if p is not None and 0<=t-a['time']<=.15 and t>a['start']:
                length=a['length']+math.dist(p,a['point'])
                if length>0:
                    segments.append(dict(hand=key,start_s=a['start'],duration_s=t-a['start'],
                                         path_m=length,straightness=math.dist(p,a['origin'])/length))
        elif event=='constraint_acquired':
            phases.append(dict(hand=key,object_id=obj,hold_s=t,
                               first_reach_minus_gaze_s=scalar(info.get('hand_minus_gaze_s')),
                               hold_minus_gaze_s=scalar(info.get('since_gaze_s'))))
        if event in ('constraint_acquired','task_hold'):
            replay = r['task'].startswith('Replay/') or r['hand_source'].upper()=='REPLAY'
            group = 'replay' if replay else 'kinematic' if event=='task_hold' else 'physical_constraint'
            hold_counts[group] += 1
        if event=='select' and planned and r['expected_id']:
            choice = choices[r['expected_id']]
            if not choice['confirms']:
                choice['first_choice'] = r['target_id']
            choice['confirms'] += 1
            if r['target_id']==r['expected_id']:
                choice.update(completed=True,elapsed_s=scalar(info.get('elapsed_s')))
            else:
                choice['wrong'] += 1
        elif event.startswith('attempt_') and info.get('attempt_id'):
            # Do not promote a legacy lift, replay or ADL hold to a successful return.
            aid = info['attempt_id']
            timeline[-1].update(attempt_id=aid,point_m=vec(r,'point_'),source_time_s=scalar(r.get('source_time_s')),
                                source_clock='input' if event=='attempt_look' else 'physics')
            if event=='attempt_begin' and aid not in attempts:
                attempts[aid] = dict(attempt_id=aid,target=r['expected_id'],hand_source=r['hand_source'],
                    hold_kind=info.get('hold_kind'),looked=[],prior='',contact_id='',held='',side='',
                    bound_s=None,lifted_s=None,released_s=None,stable_s=None,duration_s=None,gaze_missing=None,
                    outcome='incomplete',reason='missing_end',comparison='unscored')
            attempt = attempts.get(aid)
            if not attempt or attempt['outcome']!='incomplete':
                continue
            if event=='attempt_look' and r['target_id'] and r['target_id'] not in attempt['looked']:
                attempt['looked'].append(r['target_id'])
            elif event in ('attempt_bound','attempt_lifted','attempt_released'):
                attempt[event.removeprefix('attempt_')+'_s'] = scalar(info.get('elapsed_s'))
                attempt.update(held=obj or attempt['held'],side=side or attempt['side'],
                               prior=info.get('prior',attempt['prior']),contact_id=info.get('contact_id',attempt['contact_id']))
            elif event=='attempt_end':
                attempt.update(outcome=info.get('outcome','missing'),reason=info.get('reason',''),
                    prior=info.get('prior',''),contact_id=info.get('contact_id',''),
                    held=obj or attempt['held'],side=side or attempt['side'],
                    duration_s=scalar(info.get('elapsed_s')),stable_s=scalar(info.get('stable_s')),
                    gaze_missing={'True':True,'False':False}.get(info.get('gaze_missing')))
                # Only use the pre-grasp sustained hit recorded at acquisition, never a later look.
                if attempt['prior'] and attempt['held'] and info.get('comparison') in ('match','mismatch'):
                    attempt['comparison'] = 'match' if attempt['prior']==attempt['held'] else 'mismatch'
        elif event=='trial_begin':
            pending=(t,r['expected_id'])
        elif event in ('trial_end','trial_cancel') and pending:
            trials.append(dict(target=pending[1],held=obj,side=side,duration_s=t-pending[0],
                               outcome=info.get('outcome','cancelled')))
            pending=None
        elif event in ('intent_before_contact','intent_result','contact_Up','contact_Cancel'):
            # A second Down cannot improve a prediction made before the first finger arrived.
            episode = info.get('episode_id') or None
            identity = (r['hand_source'],side,obj)
            token = identity + (episode,)
            # Unity publishes increasing positive Int64 IDs. Preserve the high-water mark
            # even after release or cancellation so stale rows cannot restart an episode.
            valid_id = (episode and len(episode)<=19 and episode.isascii() and episode.isdigit()
                        and not episode.startswith('0') and int(episode)<2**63)
            number = int(episode) if valid_id else 0
            previous_id = last_episode.get(identity,0)
            complete_key = bool(r['hand_source'].strip() and side in ('Left','Right') and obj.strip())
            if number>previous_id:
                last_episode[identity] = number
                starts.pop(identity,None)
            if event in ('contact_Up','contact_Cancel'):
                # A missing finger count cannot establish that any contact remains.
                if not number or (number==previous_id and info.get('remaining') not in ('1','2','3','4','5')):
                    starts.pop(identity,None)
            elif event=='intent_before_contact':
                legacy = episode is None and not previous_id and identity not in starts
                if legacy or (complete_key and number>previous_id):
                    starts[identity] = (episode,t,r['target_id'],scalar(info.get('lead_s')))
            elif token not in consumed:
                if episode:
                    consumed.add(token)
                first = starts.get(identity)
                known = first is not None and first[0]==episode and t>=first[1]
                if known:
                    _,start,guess,lead = starts.pop(identity)
                    status = ('abstain' if not guess or lead is None or not .1<=lead<=.15 else
                              'match' if guess==obj else 'mismatch')
                    # Keep legacy diagnostic counts, never include them in the scored denominator.
                    outcomes[status]+=1
                else:
                    start,guess,lead,status = None,'',None,'unknown'
                pairings.append(dict(side=side,actual=obj,predicted=guess,lead_s=lead,
                    contact_to_hold_s=t-start if known else None,source=r['hand_source'],status=status,
                    episode_id=episode,uncertain=not known or not episode,
                    reason='missing_or_invalid_start' if not known else 'legacy_no_episode' if not episode else ''))
        elif event=='near_attempt':
            outcomes['near_'+r['result']]+=1
            if r['offset_m']:
                errors.append(1000*float(r['offset_m']))
        elif event=='handover':
            outcomes['handover']+=1
    eligible = Counter(p['status'] for p in pairings if not p['uncertain'])
    prediction_summary = dict(total=len(pairings),scored=eligible['match']+eligible['mismatch'],
        matches=eligible['match'],abstain=eligible['abstain'],uncertain=sum(p['uncertain'] for p in pairings))
    attempts = list(attempts.values())
    status = Counter(a['comparison'] for a in attempts)
    summary = dict(total=len(attempts),scored=status['match']+status['mismatch'],matches=status['match'])
    selection = None
    if planned:
        confirmed = sum(bool(c['confirms']) for c in choices.values())
        first = sum(c['first_choice']==k for k,c in choices.items())
        done = sum(c['completed'] for c in choices.values())
        end = rows[-1]['result'] if rows[-1]['event']=='end' else ''
        selection = dict(planned=planned, presented=len(choices), confirmed_targets=confirmed,
            first_correct=first, first_accuracy=first/confirmed if confirmed else None,
            wrong_confirms=sum(c['wrong'] for c in choices.values()),
            retries=sum(c['confirms'] for c in choices.values())-confirmed, targets=choices,
            completed=done, unfinished=planned-done, completion_s=scalar(fields(end).get('duration_s'))
            if done==planned and end.partition(';')[0]=='complete' else None)
    return dict(predictions=pairings,prediction_summary=prediction_summary,events=timeline,trials=trials,counts=dict(outcomes),hands=motions,
                attempts=attempts,attempt_summary=summary,hold_counts=dict(hold_counts),selection=selection,
                reaches=segments,holds=phases,mean_near_mm=mean(errors),dwell_s=dict(dwell),distinct_eye_updates=len(readings))


def interaction_html(result):
    c=result['counts']
    blocks=[]
    if result['distinct_eye_updates']:
        blocks.append(f"<p>不同的 OpenXR 输入更新时间 {result['distinct_eye_updates']} 个</p>")
    selection = result['selection']
    if selection:
        accuracy = selection['first_accuracy']
        rate = fmt(100*accuracy,1)+'%' if accuracy is not None else '—'
        blocks.append(f"<p>首选正确 {selection['first_correct']} / {selection['confirmed_targets']} 个已确认目标（{rate}）　"
                      f"错误确认 {selection['wrong_confirms']} 次　重试 {selection['retries']} 次　"
                      f"已呈现 {selection['presented']} / {selection['planned']}　计划中未完成 {selection['unfinished']}　"
                      f"任务完成用时 {fmt(selection['completion_s'])} s</p>")
    if result['attempts'] or result['hold_counts'] or any(e['event']=='first_fixation' for e in result['events']):
        blocks.append('<p>first_fixation 表示原始射线在同一物体上持续命中至少 100 ms，独立于 I-VT 和 I-DT。</p>')
    if result['hold_counts']:
        h = result['hold_counts']
        blocks.append(f"<p>物理约束 {h.get('physical_constraint',0)}　运动学持有 {h.get('kinematic',0)}　回放持有 {h.get('replay',0)}</p>")
    if result['attempts']:
        s = result['attempt_summary']
        blocks.append(f"<p>取放尝试 {s['total']}　可评分 {s['scored']}　抓握前持续命中与持有物体匹配 {s['matches']}</p>")
        blocks.append('<table><tr><th>尝试</th><th>指令</th><th>持续命中</th><th>抓握前</th><th>首次接触</th><th>持有</th>'
                      '<th>约束 / 抬起 / 释放 s</th><th>稳定 s</th><th>匹配</th><th>结果</th></tr>')
        for a in result['attempts']:
            values = (a['attempt_id'],a['target'],'、'.join(a['looked']),a['prior'],a['contact_id'],a['held'],
                      ' / '.join(fmt(a[k]) for k in ('bound_s','lifted_s','released_s')),fmt(a['stable_s']),a['comparison'],
                      ' '.join(filter(None,[a['outcome'],a['reason'],'曾失追' if a['gaze_missing'] else ''])))
            blocks.append('<tr>'+''.join('<td>'+html.escape(v or '—')+'</td>' for v in values)+'</tr>')
        blocks.append('</table>')
    if result['predictions']:
        s = result['prediction_summary']
        blocks.append(f"<p>首触前预测命中 {s['matches']} / {s['scored']}　弃权 {s['abstain']}　"
                      f"起点不确定（不计分） {s['uncertain']}　交接 {c.get('handover',0)} 次</p>")
        blocks.append('<table><tr><th>接触编号</th><th>来源</th><th>手</th><th>首触前预测</th>'
                      '<th>持有物体</th><th>提前 s</th><th>首触至持有 s</th><th>结果</th></tr>')
        for p in result['predictions']:
            label = '不确定' if p['uncertain'] else p['status']
            values = (p['episode_id'],p['source'],p['side'],p['predicted'],p['actual'],
                      fmt(p['lead_s']),fmt(p['contact_to_hold_s']),label)
            blocks.append('<tr>'+''.join('<td>'+html.escape(v or '—')+'</td>' for v in values)+'</tr>')
        blocks.append('</table>')
    if result['trials']:
        passed=sum(v['outcome']=='lifted' for v in result['trials'])
        cancelled=sum(v['outcome']=='cancelled' for v in result['trials'])
        blocks.append(f"<p>抬物成功 {passed} / {len(result['trials'])-cancelled}　另取消 {cancelled} 次</p>")
    if result['mean_near_mm'] is not None:
        blocks.append(f"<p>近场对准 {c.get('near_aligned',0)} 次　全部尝试的手眼目标平均偏差 {fmt(result['mean_near_mm'],1)} mm</p>")
    for hand,m in result['hands'].items():
        blocks.append(f"<p>{html.escape(hand)}　路程 {fmt(m['path_m']*1000,1)} mm　峰值 {fmt(m['peak_m_s'],3)} m/s</p>")
    for s in result['reaches']:
        blocks.append(f"<p>{html.escape(s['hand'])}　伸手段起点 {fmt(s['start_s'])} s　持续 {fmt(s['duration_s'])} s　直线距离 / 路程 {fmt(s['straightness'],3)}</p>")
    for s in result['holds']:
        blocks.append(f"<p>{html.escape(s['hand'])}　物体 {html.escape(s['object_id'])}　首次伸手减首次持续命中 {fmt(s['first_reach_minus_gaze_s'],3)} s　约束建立减首次持续命中 {fmt(s['hold_minus_gaze_s'],3)} s</p>")
    if result['dwell_s']:
        blocks.append('<p>直接命中时长　'+'　'.join(f'{html.escape(k)} · {v:.2f}s' for k,v in result['dwell_s'].items())+'</p>')
    if result['events']:
        blocks.append('<details><summary>展开事件时间线</summary><table style="table-layout:fixed;overflow-wrap:anywhere"><tr><th>时间 s</th><th>事件</th><th>手 / 来源</th><th>目标 / 物体</th><th>记录</th></tr>')
        for e in result['events']:
            values=(fmt(e['time_s'],3),e['event'],e['side']+' '+e['source'],e['target']+' / '+(e['object_id'] or e['expected']),e['result'])
            blocks.append('<tr>'+''.join('<td>'+html.escape(v)+'</td>' for v in values)+'</tr>')
        blocks.append('</table></details>')
    return ''.join(blocks)


def update_quality(samples, regions):
    """Keep every render row, but measure steps only between consecutive fresh updates."""
    counts = Counter()
    frame_time, update_time = Counter(), Counter()
    per_target = defaultdict(list)
    steps, filtered_steps = [], []
    prev_frame = prev_update = last_clock = source = None
    elapsed = 0.
    anomalies = []
    def flag(kind):
        # One-based sample index within the segment. Coalesce consecutive affected rows.
        if anomalies and anomalies[-1]['kind']==kind and anomalies[-1]['last_sample']==index-1:
            anomalies[-1].update(last_sample=index, end_s=t)
        else:
            anomalies.append(dict(kind=kind, first_sample=index, last_sample=index, start_s=t, end_s=t))
    for index, r in enumerate(samples,1):
        t = float(r['time_s'])
        if r['source'] != source:
            prev_frame = prev_update = last_clock = None
            source = r['source']
        if r['valid'] != '1':
            flag('tracking_invalid')
            prev_frame = prev_update = None
            continue
        key = r['expected_id'] if r['error_deg'] else None
        if prev_frame:
            dt = t-prev_frame[0]
            if not 0 < dt <= .15:
                issue = 'render_reversed' if dt <= 0 else 'render_gap'
                counts[issue] += 1
                flag(issue)
                prev_update = None
            elif key and prev_frame[1] == key:
                frame_time[key] += dt
            if prev_frame[1] != key:
                prev_update = None
        prev_frame = (t, key)
        try:
            stamp = scalar(r.get('source_time_s'))
        except ValueError:
            stamp = None
        if stamp is None:
            if source=='OpenXREye' or r.get('source_time_s'):
                flag('clock_missing')
                counts['missing'] += 1
            prev_update = None
            continue
        # Keep the high-water mark across dropout. A stale pose cannot start a new pair.
        if last_clock is not None and stamp <= last_clock:
            if stamp == last_clock:
                counts['repeated'] += 1
            else:
                flag('clock_reversed')
                counts['reversed'] += 1
                prev_update = None
            continue
        if last_clock is not None and stamp-last_clock > .15:
            counts['gaps'] += 1
            flag('source_gap')
            prev_update = None
        last_clock = stamp
        counts['count'] += 1
        raw, filtered = vec(r, 'dir_'), vec(r, 'filtered_d')
        if key:
            ideal = tuple(x-y for x,y in zip(vec(r,'stimulus_'), vec(r,'origin_')))
            per_target[key].append(angle(raw, ideal))
        if prev_update:
            dt = stamp-prev_update[0]
            if t-prev_update[1] > .15:
                flag('delayed_update')
            else:
                elapsed += dt
                counts['intervals'] += 1
                if key:
                    update_time[key] += dt
                    if r['task']=='NinePoints':
                        steps.append(angle(prev_update[2], raw))
                        filtered_steps.append(angle(prev_update[3], filtered))
        prev_update = (stamp, t, raw, filtered)
    for key, values in regions.items():
        values.update(valid_time_s=frame_time[key], updates=len(per_target[key]),
                      update_time_s=update_time[key] if per_target[key] else None,
                      update_mean_deg=mean(per_target[key]))
    known = counts['count']+counts['repeated']+counts['reversed']
    reliable = bool(elapsed) and not any(counts[k] for k in ('reversed','missing','render_reversed'))
    return dict(**{k:counts[k] for k in ('count','intervals','repeated','missing','reversed','gaps',
                                         'render_reversed','render_gap')},
                anomalies=anomalies, repeat_fraction=counts['repeated']/known if known else None,
                hz=counts['intervals']/elapsed if reliable else None,
                rms_raw_deg=rms(steps), rms_filtered_deg=rms(filtered_steps),
                mean_target_deg=mean([v for group in per_target.values() for v in group]))


def reported_profile(rows):
    """Unity uses unrounded timestamps and angles. Preserve recorded fit counts separately."""
    regions = {}
    result = {}
    for row in rows:
        if row['event']=='region':
            data = fields(row['result'])
            if 'profile_frames' in data:
                keys = ('profile_frames','tracked','independent','scored','excluded','fit')
                regions[row['expected_id']] = {k:int(data[k]) if data.get(k,'').isdigit() else None for k in keys}
        elif row['event'] in ('profile_ready','profile_rejected'):
            result = dict(fields(row['result']), event=row['event'])
    return dict(regions=regions, result=result)


def completion(rows, options, targets, updates, valid, events):
    # An end marker, intact trial, completed task and scorable run are separate facts.
    first, last = rows[0], rows[-1]
    nine = first.get('task')=='NinePoints'
    opened, closed = first['event']=='begin', last['event']=='end'
    result = last['result'] if closed else ''
    prefix = result.partition(';')[0]
    reason = prefix if prefix and '=' not in prefix else None
    complete = reason=='complete'
    issues = []
    if not opened:
        issues.append('missing_begin')
    if not closed:
        issues.append('missing_end')
    if events['begin']>1 or events['end']>1:
        issues.append('multiple_segments')
    if not events['sample']:
        issues.append('no_samples')
    for key in ('source','task'):
        if not first.get(key) or any(r.get(key)!=first[key] for r in rows):
            issues.append('inconsistent_'+key)
    summary = dict(has_begin=opened, complete_record=closed, end_reason=reason,
                   task_completed=complete, last_result=fields(result))
    metadata_ok = opened
    if nine:
        ids = list('123456789')
        plan = options.get('planned_ids','').split('|')
        retry = bool(options.get('retry_of','').strip())
        valid_plan = (len(set(plan))==len(plan) and set(plan).issubset(ids)
                      and (len(plan)==9 or retry))
        # The default grid lets us review orphan samples. Never credit it as a declared plan.
        planned = plan if valid_plan else ids
        if not valid_plan or not set(targets).issubset(planned):
            metadata_ok = False
            issues.append('invalid_plan')
        try:
            distance = scalar(options.get('board_m'))
        except ValueError:
            distance = None
        if distance is None or distance<=0:
            metadata_ok = False
            issues.append('invalid_distance')
        if opened:
            keys = Counter(pair.partition('=')[0] for pair in first['result'].split(';') if '=' in pair)
            if any(keys[k]>1 for k in ('planned_ids','board_m','retry_of')):
                metadata_ok = False
                issues.append('ambiguous_metadata')
        missing = [k for k in planned if k not in targets]
        summary.update(planned_ids=planned, plan_inferred=not valid_plan, retry=retry, missing_ids=missing,
                       reported_profile=reported_profile(rows),
                       coverage=f'{len(planned)-len(missing)}/{len(planned)}')
        valid = valid and not missing
        if first.get('source')=='OpenXREye':
            valid = valid and all(targets[k]['updates'] for k in planned)
    if first.get('source')=='OpenXREye':
        valid = valid and updates['hz'] is not None
    evaluable = bool(not issues and complete and valid)
    summary.update(metadata_ok=metadata_ok, valid_segment=not issues, segment_issues=issues, evaluable=evaluable)
    if nine:
        summary['full_nine'] = evaluable and len(planned)==9 and not retry
    return summary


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
        if not prev or dt <= 0 or dt > .15 or prev[5] != r['source']:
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
        prev = (t, raw, filtered, target, primed, r['source'])
    events = Counter(r['event'] for r in rows)
    accepted = [fields(r['result']) for r in rows if r['event']=='select']
    contacts = [float(r['offset_m'])*1000 for r in rows if r['event']=='contact_Down' and r['offset_m']]
    heats = [(*vec(r, 'point_'), float(r['dwell_s'])) for r in rows if r['event']=='heat_voxel']
    by_region = {key:dict(n=len(values), mean_deg=mean(values), mean_mm=mean(offsets[key]))
                 for key,values in sorted(error.items())}
    updates = update_quality(samples, by_region)
    return dict(task=rows[0].get('task',''), source=rows[0].get('source',''), options=options,
                samples=len(samples), coordination=interaction(rows),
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
                updates=updates, heat_xyzt=heats,
                **completion(rows, options, by_region, updates, count['valid'], events))


def read_file(path):
    part = []
    with path.open(encoding='utf-8-sig', newline='') as f:
        for row in csv.DictReader(f):
            if None in row or None in row.values():
                raise ValueError(f'{path.name}: wrong CSV field count')
            if part:
                changes = [key for key in ('task','source') if part[0][key]!=row[key]]
                if row['event']=='begin' or changes:
                    fragment = analyze(part)
                    if row['event']!='begin':
                        fragment['segment_issues'].extend('inconsistent_'+key for key in changes)
                    yield fragment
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
        if item['segment_issues']:
            notes = {'missing_begin':'缺开始行', 'missing_end':'缺结束行', 'multiple_segments':'包含多个试次',
                     'no_samples':'无采样行', 'inconsistent_source':'来源不一致', 'inconsistent_task':'任务不一致',
                     'invalid_plan':'计划缺失或异常', 'invalid_distance':'面板距离缺失或异常',
                     'ambiguous_metadata':'计划或距离字段重复'}
            parts.append('<p>不纳入正式统计，'+'、'.join(notes[k] for k in item['segment_issues'])+'。</p>')
        info=item['options']
        if 'device_model' in info:
            details='　'.join(html.escape(f'{key}={info[key]}') for key in
                ('device_model','os','app_version','eye_device','eye_extension','eye_permission','calibration','input_clock','board_m')
                if key in info)
            parts.append(f'<details><summary>环境、权限与面板距离</summary>{details}</details>')
        valid = item['valid_fraction']
        cards = [('采样帧',item['samples']),('有效帧',fmt(100*valid,1)+'%' if valid is not None else '—'),
                 ('中断 / 时间缺口',f"{item['lost']} / {item['gap']}"),('I-VT / I-DT 段',f"{item['ivt_runs']} / {item['idt_runs']}"),
                 ('扫视候选',item['saccade_candidates']),('锁定次数',item['locks'])]
        parts.append('<div class="grid">'+''.join(f'<div>{label}<strong>{val}</strong></div>' for label,val in cards)+'</div>')
        reason = html.escape(item['end_reason'] or '未记录')
        parts.append(f"<p>文件{'已收尾' if item['complete_record'] else '未收尾'}　任务{'已完成' if item['task_completed'] else '未确认完成'}（{reason}）　"
                     f"本段{'可评估' if item['evaluable'] else '仅供复盘'}。设备能力和校准仍需独立确认。</p>")
        u = item['updates']
        if src=='OpenXREye' or u['count']:
            parts.append(f"<p>独立输入更新 {u['count']} 次　相邻更新频率 {fmt(u['hz'])} Hz　"
                         f"重复 {u['repeated']} 帧（{fmt(100*u['repeat_fraction'],1)+'%' if u['repeat_fraction'] is not None else '—'}）　"
                         f"逆序 {u['reversed']}　时钟缺失 {u['missing']}　更新间隙 {u['gaps']}　渲染逆序 {u['render_reversed']}。"
                         "频率仅描述连续段内可观察到的更新时间，无法推算眼部相机曝光频率。</p>")
        else:
            parts.append('<p>该来源没有独立输入时钟，仅提供逐帧统计。</p>')
        if u['anomalies']:
            parts.append(f"<details><summary>异常片段 {len(u['anomalies'])} 段，展开定位</summary>"
                         "<table><tr><th>类型</th><th>段内采样序号</th><th>本机时间 s</th></tr>")
            for issue in u['anomalies']:
                parts.append(f"<tr><td>{issue['kind']}</td><td>{issue['first_sample']}–{issue['last_sample']}</td>"
                             f"<td>{issue['start_s']:.3f}–{issue['end_s']:.3f}</td></tr>")
            parts.append('</table></details>')
        if item['task']=='NinePoints':
            parts.append('<div class="grid" style="grid-template-columns:repeat(3,1fr)">')
            for key in '123456789':
                v = item['targets'].get(key)
                value = '未计划' if key not in item['planned_ids'] else '缺测'
                if v:
                    value = fmt(v['mean_deg'])+'° · '+fmt(v['valid_time_s'])+' s'
                bg = '#fff0d7' if value=='缺测' else '#e4f6ef' if v else '#f5f6f8'
                parts.append(f'<div style="background:{bg}">区域 {key}<strong>{value}</strong></div>')
            parts.append('</div><small>逐点帧均角误差与连续有效时长，按实验面板方位排列。缺测点不参与均值。</small>')
            label = '参考九宫格' if item['plan_inferred'] else '单独补测' if item['retry'] else '九点'
            missing = '、'.join(item['missing_ids'])
            parts.append(f"<p><b>{label}覆盖 {item['coverage']}</b>　"+
                         (f"缺测 {missing} 区。" if missing else "各区域均有有效帧。")+"</p>")
            parts.append(f"<p>按有效帧加权的平均角误差 {fmt(item['mean_target_deg'])}°　点内相邻帧 RMS　原始 {fmt(item['static_rms_raw_deg'],3)}°　滤波 {fmt(item['static_rms_filtered_deg'],3)}°</p>")
            if u['count']:
                parts.append(f"<p>按独立更新加权的平均角误差 {fmt(u['mean_target_deg'])}°　点内相邻更新 RMS　原始 {fmt(u['rms_raw_deg'],3)}°　滤波 {fmt(u['rms_filtered_deg'],3)}°</p>")
            if src=='OpenXREye':
                result = item['last_result']
                parts.append(f"<p>相对首个有效样本，头部转角最大 {fmt(result.get('head_range_deg'))}°　眼相对头部转角最大 {fmt(result.get('eye_in_head_deg'))}°。请结合逐点命中检查。</p>")
            parts.append('<table><tr><th>区域</th><th>有效帧</th><th>有效秒</th><th>更新数</th><th>帧均误差 °</th><th>更新均误差 °</th><th>平面偏移 mm</th></tr>')
            for j in item["planned_ids"]:
                v = item['targets'].get(str(j),{})
                parts.append(f'<tr><td>{j}</td><td>{v.get("n",0)}</td><td>{fmt(v.get("valid_time_s"),3)}</td><td>{v.get("updates",0) if u["count"] else "—"}</td><td>{fmt(v.get("mean_deg"))}</td><td>{fmt(v.get("update_mean_deg"))}</td><td>{fmt(v.get("mean_mm"),1)}</td></tr>')
            parts.append('</table>')
            profile = item['reported_profile']
            if profile['regions']:
                result = profile['result']
                reason = result.get('profile_reason','')
                status = '质量未通过，'+html.escape(reason) if reason else (
                    '采集时通过质量检查' if result.get('event')=='profile_ready' else '未产生阈值')
                parts.append(f'<details><summary>个体阈值 · {status}</summary>'
                             f'<p>采集端稳定期统计。全部可评分独立输入的角误差中位数 '
                             f'{html.escape(result.get("profile_median_deg") or "—")}°。'
                             '应测帧含失追，独立输入去除重复读取，剔除数仅计误差超过 6° 的输入。</p>'
                             '<table><tr><th>区域</th><th>应测帧</th><th>有效追踪帧</th><th>独立输入</th>'
                             '<th>可评分</th><th>剔除</th><th>拟合候选</th></tr>')
                for k, counts in profile['regions'].items():
                    parts.append('<tr><td>'+html.escape(k)+'</td>'+''.join(
                        f'<td>{fmt(value,0)}</td>' for value in counts.values())+'</tr>')
                parts.append('</table></details>')
        elif item['task'].startswith('Pursuit'):
            parts.append(f"<p>目标平均角误差 {fmt(item['mean_target_deg'])}°　估计追随滞后 {fmt(item['last_result'].get('lag_s'))} s</p>")
        elif item['task'] in ('Search','Selection'):
            parts.append(f"<p>确认方式 {html.escape(item['options'].get('mode','—'))}　确认 {item['confirms']} 次　正确 {item['correct']} 次</p>")
        else:
            end = item['last_result']
            parts.append(f"<p>接触 {item['contacts']}　"
                         f"全段持续命中与持有匹配 {fmt(end.get('matches'),0)} / {fmt(end.get('scored'),0)}　"
                         f"同期同物体接触偏差 {fmt(item['mean_contact_mm'])} mm（{item['contact_pairs']} 对）</p>")
        parts.append(interaction_html(item['coordination']))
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
