"""Read one indoor-2/3 trial without changing the recording. Use --json for machine output."""
import argparse
import csv
import json
import math
from bisect import bisect_left
from collections import Counter, defaultdict, deque
from pathlib import Path

MAX_LEAD_S = .15  # Unity monotonic time. Never compare a look timestamp to physics time.


def number(value):
    try:
        n = float(value)
        return n if math.isfinite(n) else None
    except (TypeError, ValueError):
        return None


def observations(timeline, physical=False):
    by_event = defaultdict(deque)
    sources = defaultdict(lambda: dict(rows=0, valid=0, targets=Counter(), updates=0, rereads=0))
    last = prior = None
    updates = {}
    cup_open = False
    boundary = None
    for r in timeline:
        kind, t = r['event'], number(r.get('unity_time_s'))
        if t is None or t < 0 or (last is not None and t < last):
            t = None
        last = t
        if t is None or r.get('valid') == 'False' or kind in ('pause','resume','blur','focus','input_lost'):
            prior = None
        # An observation may precede the press but must belong to the same table visit.
        if physical and (kind in ('table_enter','table_exit','choice_start','pad_start','cup_failed','cup_placed','cup_reset','dock_cancelled')
                         or (kind=='cup_attempt' and cup_open)):
            prior, boundary, cup_open = None, t, False
        if kind=='cup_attempt':
            cup_open = True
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
                    # A repeated gaze read may still describe the previous attempt.
                    if boundary is not None and (t<=boundary or
                        (read_age is not None and t-read_age<=boundary) or
                        (clock is not None and source in updates and updates[source][1]<=boundary)):
                        continue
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
            if physical and kind=='pad_end':
                # The last pad observation can explain the confirmation, not the ensuing grasp.
                prior, boundary = None, t
    return sources, by_event


PHYSICAL_SEQUENCE = ('attempt','contact','held','lifted','transported','released','settled','placed')


# Unity emits stable physical IDs. Slot numbers are directional labels only.
CHOICE_BODIES = {1:'403', 2:'404', 3:'405'}
CHOICE_LOOKS = {1:'CupLeft', 2:'CupCenter', 3:'CupRight'}
CHOICE_FIELDS = ('attempt','target','pad')
ASSISTED = ('SimulatedMouse','OpenXREye')
PADS = {1:'A', 2:'B', 3:'C'}
MAX_REGRIP_DRIFT_M = .005


def position(fields):
    p = [number(fields.get(k)) for k in ('x_m','y_m','z_m')]
    return p if None not in p else None


def slot_number(value):
    return int(value) if value in ('1','2','3') else 0


def cup_fields(reason):
    return dict(v.split('=',1) for v in reason.split(';') if '=' in v)


def physical_event(a, event, index):
    """Read the first contact and constraint for this hand and cup only."""
    stage, us = event['event'][4:], event['t_us']
    fields = cup_fields(event['reason'])
    if (fields.get('mode','physical') != 'physical' or
        fields.get('hand') != a['hand'] or event['object_id'] != a['object_id'] or
        fields.get('id') != a['body_id'] or
        any(fields.get(k) != a['choice_fields'][k] for k in CHOICE_FIELDS) or
        (stage == 'released' and fields.get('binding') != a['binding'])):
        a['reason'] = 'mixed_identity'
        return
    stamps = a['stages_us']
    if stage == 'contact':
        a['contacts'].append(dict(finger=fields.get('finger'), t_us=us,
                                  distance_m=number(fields.get('distance_m'))))
        if stage not in stamps:
            a['precontact_look'] = event['prior_look']
    elif stage not in PHYSICAL_SEQUENCE and stage != 'failed':
        return
    if stage in stamps:
        return
    stamps[stage] = us
    a['stage_events'][stage] = index
    if stage == 'held':
        a['binding'] = fields.get('binding')
        a['grasp'] = fields.get('grasp')
    if stage == 'settled':
        a['stable_s'] = number(fields.get('stable_s'))
        a['settled_pad'] = fields.get('actual_pad')
        a['settled_position_m'] = position(fields)
    if stage in ('held','lifted','transported','released','settled'):
        a[stage] = True
    if stage in ('placed','failed'):
        a['actual_pad'] = fields.get('actual_pad')
        a['end_position_m'] = position(fields)
        reason = event['reason'].partition(';')[0]
        if a['reason']=='mixed_identity':
            return
        if stage=='placed' or reason=='wrong_pad':
            if (tuple(stamps) != PHYSICAL_SEQUENCE[:-1]+(stage,) or not a['body_id'] or
                not a['binding'] or a['binding']=='0' or
                not a['contacts'][0]['finger'] or not a['after_dock'] or not a['object_id'] or not a['hand']):
                a['reason'] = 'incomplete_evidence'
                return
            pad = a['choice_fields']['pad']
            if pad in PADS.values() or reason=='wrong_pad':
                if (a['actual_pad'] not in PADS.values() or a['settled_pad']!=a['actual_pad'] or
                    (a['actual_pad']==pad)!=(stage=='placed') or (stage=='placed' and reason!='placed') or
                    not a['end_position_m'] or not a['settled_position_m'] or
                    math.dist(a['end_position_m'],a['settled_position_m'])>MAX_REGRIP_DRIFT_M):
                    a['reason'] = 'invalid_landing'
                    return
                if (a['stable_s'] or 0)<.25-1e-6 or stamps['settled']-stamps['released']<249999:
                    a['reason'] = 'unstable'
                    return
        a.update(outcome=stage, reason=reason)


def physical_durations(a):
    # Keep event times in physics microseconds, never subtract the gaze clock.
    ts = a['stages_us']
    for start,end,key in [('attempt','contact','attempt_to_contact_s'),
                          ('contact','held','contact_to_hold_s'),('held','lifted','hold_to_lift_s'),
                          ('lifted','transported','lift_to_transport_s'),
                          ('transported','released','transport_to_release_s'),
                          ('held','released','hold_to_release_s'),
                          ('released','settled','release_to_settle_s'),
                          ('settled','placed','settle_to_place_s'),
                          ('attempt','failed' if 'failed' in ts else 'placed','duration_s')]:
        a[key] = (ts[end]-ts[start])/1e6 if end in ts and start in ts and ts[end]>=ts[start] else None


def table_checks(drive, sessions, attempts, fixed_dt, route):
    """Table events precede their physics step. Exit is the first unlocked tick."""
    # Neutral confirmation also works on the keyboard. Require an explicit
    # hand event at the authorized tick to count a joystick regrip.
    grips = {e['t_us'] for e in route if e['event']=='drive_enabled' and e['reason']=='hand'}
    ticks = [int(r['t_us']) for r in drive]
    if any(a>=b for a,b in zip(ticks,ticks[1:])):
        raise ValueError('Expected increasing drive times')

    def pose(row):
        return [number(row.get(k)) for k in ('x_m','z_m','yaw_deg')]

    def moving(row):
        return any(abs(number(row.get(k)) or 0)>1e-6 for k in ('actual_v','actual_yaw_rate'))

    for i,table in enumerate(sessions):
        start, end = table['enter_us'], table['exit_us']
        if end is None:
            continue
        nxt = sessions[i+1]['enter_us'] if i+1<len(sessions) else ticks[-1]+1
        start_idx, stop_idx = bisect_left(ticks,start), bisect_left(ticks,end)
        rows = drive[start_idx:stop_idx]
        unknown = not rows or not fixed_dt or fixed_dt<=0
        if not unknown:
            instants = ticks[start_idx:stop_idx]+[end]
            unknown = (instants[0] != start or
                       any(abs(b-a-fixed_dt*1e6)>1.1 for a,b in zip(instants,instants[1:])))
        prior_exit = sessions[i-1]['exit_us'] if i else 0
        prior_idx = bisect_left(ticks,prior_exit) if prior_exit is not None else start_idx
        table['approached'] = any(r.get('authorized')=='True' and moving(r) for r in drive[prior_idx:start_idx])
        ref = pose(drive[max(0,start_idx-1)])
        locked = True
        for r in rows:
            speed = [number(r.get(k)) for k in ('cmd_v','cmd_yaw_rate','actual_v','actual_yaw_rate')]
            p = pose(r)
            if None in p+ref+speed or r.get('authorized') not in ('True','False') or r.get('valid')=='False':
                unknown = True
            if (r.get('authorized') == 'True' or any(abs(v)>1e-6 for v in speed if v is not None)
                or any(abs(v-w)>1e-5 for v,w in zip(p,ref) if v is not None and w is not None)):
                locked = False
                break
        table['locked'] = None if unknown and locked else locked
        table['lock_steps'] = len(rows)
        for r in drive[stop_idx:bisect_left(ticks,nxt)]:
            t = int(r['t_us'])
            if r.get('valid')!='True' or r.get('authorized')!='True':
                if table['reauthorized_us'] is not None:
                    break
                continue
            if table['reauthorized_us'] is None:
                if r.get('confirm')!='True':
                    break
                table['reauthorized_us'] = t
                if t in grips:
                    table['regripped_us'] = t
            if moving(r):
                table['resumed_us'] = t
                break
        for a in attempts:
            if a['table_session']==i+1:
                a['table_locked'] = table['locked']
                if (a['outcome']=='placed' and table['approached'] and table['locked']
                    and (not a['choice_fields']['attempt'] or a.get('verified_placement'))
                    and table['regripped_us'] is not None and table['resumed_us'] is not None
                    and table['exit_reason'] not in ('interrupted','dock_lost')):
                    table['completed_cycle'] = True


def confirmation_ok(result):
    # The recorded click may deliberately override the preceding candidate.
    return (result['candidate']==result['selected'] if result['assisted']
            else result['assist'] in ('MouseProxy','RightController'))


def confirm_choice(c, item, index):
    fields = cup_fields(item['reason'])
    c.update(selection=item['reason'].partition(';')[0], selected=slot_number(fields.get('selected')),
             candidate=slot_number(fields.get('candidate')), assist=fields.get('assist','None'),
             body_id=fields.get('id'), end_us=item['t_us'])
    c['stage_events']['choice_end'] = index
    c['assisted'] = c['assist'] in ASSISTED
    cue_ok = (fields.get('multi')=='1' and fields.get('requested')=='0' and c['pad']=='pending'
              if c['multi'] else c['requested']==c['selected'] and c['pad']=='teal')
    c['matched'] = (c['selection']=='confirmed' and c['after_dock'] and cue_ok and c['selected']!=0 and
                    c['attempt']>0 and fields.get('attempt')==str(c['attempt']) and
                    fields.get('requested')==str(c['requested']) and fields.get('pad')==c['pad'] and
                    c['body_id']==CHOICE_BODIES[c['selected']] and confirmation_ok(c))


def pad_event(c, item, index):
    fields = cup_fields(item['reason'])
    stage = item['event']
    if (not c['multi'] or not c['matched'] or stage in c['stage_events'] or
        fields.get('attempt')!=str(c['attempt']) or fields.get('id')!=c['body_id'] or
        (stage=='pad_end' and 'pad_start' not in c['stage_events'])):
        c['invalidated_by'] = 'mixed_identity'
        return
    c['stage_events'][stage] = index
    if stage=='pad_start':
        return
    assist = fields.get('assist','None')
    result = dict(selection=item['reason'].partition(';')[0], selected=slot_number(fields.get('selected')),
                  candidate=slot_number(fields.get('candidate')), assist=assist, assisted=assist in ASSISTED,
                  pad=fields.get('pad'), end_us=item['t_us'])
    result['matched'] = (result['selection']=='confirmed' and result['selected']!=0 and
                         result['pad']==PADS[result['selected']] and confirmation_ok(result))
    c['pad_choice'] = result
    if result['matched']:
        c['pad'] = result['pad']


def check_regrips(c, physical):
    # A new press alone is not a regrip. The cup must still rest on the previous
    # pad, at the measured position, when a different constraint takes ownership.
    wrong = None
    bindings = set()
    for n in c['physical_attempts']:
        a = physical[n-1]
        if (a['choice_fields']!=dict(attempt=str(c['attempt']),target=str(c['selected']),pad=c['pad']) or
            a['table_session']!=c['table_session'] or a['body_id']!=c['body_id'] or a['reason']=='mixed_identity'):
            return 'mixed_identity'
        if a['outcome']=='incomplete':
            return a['reason']
        if not a['held']:
            continue
        key = a['binding']
        if not key or not key.isdecimal() or len(key)>20 or int(key)<=0 or int(key) in bindings:
            return 'mixed_identity'
        bindings.add(int(key))
        if wrong:
            start, end = a['start_position_m'], wrong['end_position_m']
            if (a['start_pad']!=wrong['actual_pad'] or start is None or end is None or
                math.dist(start,end)>MAX_REGRIP_DRIFT_M or a['t_us']<=wrong['stages_us']['failed'] or
                a['hand']!=wrong['hand'] or a['object_id']!=wrong['object_id']):
                return 'invalid_regrip'
            a['regrip_from'] = wrong['binding']
            a['regrip_distance_m'] = math.dist(start,end)
            c['regrasps'] += 1
            wrong = None
        if a['reason']=='wrong_pad':
            wrong = a
            c['wrong_placements'] += 1
        elif a['outcome']=='placed':
            if n!=c['physical_attempt']:
                return 'mixed_identity'
            c['corrections'] = int('regrip_from' in a)


def placement_result(c, physical):
    if c['invalidated_by']:
        return c['invalidated_by']
    if not c['matched']:
        return 'mixed_identity' if c['selection']=='confirmed' else c['selection']
    if c['multi']:
        pad = c['pad_choice']
        if not pad:
            return 'missing_pad'
        if not pad['matched']:
            return 'mixed_identity' if pad['selection']=='confirmed' else pad['selection']
        error = check_regrips(c,physical)
        if error:
            return error
    if not c['physical_attempt']:
        return 'no_grasp'
    a = physical[c['physical_attempt']-1]
    expected = dict(attempt=str(c['attempt']),target=str(c['selected']),pad=c['pad'])
    if a['choice_fields']!=expected or a['body_id']!=c['body_id'] or a['table_session']!=c['table_session']:
        return 'mixed_identity'
    if a['outcome']!='placed':
        return a['reason']
    if min(a['stable_s'] or 0, a['release_to_settle_s'] or 0)<.25-1e-6:
        return 'unstable'
    a['verified_placement'] = c['placed'] = True
    return 'placed'


def attempt_id(fields):
    raw = fields.get('attempt','')
    return int(raw) if raw.isdecimal() and len(raw)<=10 else 0


def tray_snapshot(item, index):
    fields = cup_fields(item['reason'])
    def occupant(pad):
        body = fields.get(pad)
        return int(body) if body=='0' or body in CHOICE_BODIES.values() else None
    return dict(t_us=item['t_us'], event_index=index, stage=item['reason'].partition(';')[0],
                attempt=attempt_id(fields), pads={k:occupant(k) for k in PADS.values()},
                drift_m=number(fields.get('drift_m')))


def batch_complete(table, choices, physical):
    # Reconstruct occupancy from independently verified placements. An exported
    # snapshot alone cannot prove a pickup, a correction or a complete visit.
    snapshots = table['tray_snapshots']
    pads = dict.fromkeys(PADS.values(),0)
    if table.get('tray_invalid') or not table['locked'] or table.get('exit_reason')!='' or len(snapshots)!=len(pads)+1:
        return False
    drift = 0
    for snap in snapshots:
        if snap['drift_m'] is None or not drift<=snap['drift_m']<=MAX_REGRIP_DRIFT_M:
            return False
        drift = snap['drift_m']
    count = previous = 0
    for c in choices:
        if not previous and not c['batch']:  # Earlier single rounds can precede N.
            continue
        if not c['batch'] or not c['multi'] or c['attempt']<=previous or count==len(pads):
            return False
        previous = c['attempt']
        if not c['placed']:
            if c['physical_attempts'] or c['result'] not in ('cancelled','miss','timeout'):
                return False
            continue
        pad, body = c['pad'], int(c['body_id'])
        if pads[pad] or body in pads.values():
            return False
        for n in c['physical_attempts']:
            grip = physical[n-1]
            if grip['reason']=='wrong_pad' and pads[grip['actual_pad']]:
                return False
        placed = physical[c['physical_attempt']-1]
        pads[pad] = body
        snap = snapshots[count]
        if (snap['stage']!='placed' or snap['attempt']!=previous or snap['pads']!=pads or
            snap['t_us']!=placed['stages_us']['placed'] or snap['event_index']<=placed['stage_events']['placed']):
            return False
        count += 1
    end = snapshots[-1]
    return (count==len(pads) and end['stage']=='exit' and end['attempt']==previous and
            end['t_us']==table['exit_us'] and end['pads']==pads)


def choice_result(c, tables):
    """Many valid placements can share one exit, joystick regrip and departure."""
    if not c['placed']:
        return c['result']
    table = tables[c['table_session']-1]
    table['linked_placements'] += 1
    if c['replayed']:
        return 'replayed'
    if c['next_prompt']:
        return 'placed'
    if not table['completed_cycle'] or table['exit_reason']:
        return 'incomplete_cycle'
    c['linked_cycle'] = table['linked_cycle'] = True
    return 'completed'


def summarize(session, drive, events, timeline=()):
    trial = session['trial_id']
    for rows in (drive, events, timeline):
        if not trial or any(r.get('trial_id') != trial or None in r or None in r.values() for r in rows):
            raise ValueError('Mixed trial IDs or malformed CSV')
    steps = {r['t_us']: r for r in drive}
    if not steps or len(steps) != len(drive):
        raise ValueError('Missing drive log or duplicate physics time')
    uses_physics = session.get('table_mode')=='physical' or any(
        r['event_type']=='cup_attempt' and cup_fields(r['reason']).get('mode')=='physical' for r in events)
    sources, pairs = observations(timeline,uses_physics)
    route, attempts, counts = [], [], Counter()
    scores = defaultdict(lambda: dict(paired=0, route_hits=0, look_hits=0))
    fresh_pairs = Counter()
    docked = passed = at_table = False
    pending = slot = None
    physical, tables, linked = [], [], []
    choice = None
    replayed = session['input_source']=='Replay' or session.get('provenance')=='Replay' or bool(session.get('replay_of'))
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
        if route and item['t_us'] < route[-1]['t_us']:
            raise ValueError('Reversed physical event time')
        route.append(item)
        counts[kind] += 1
        # Paired descriptive check only. Both candidates precede the same observed milestone.
        label = {'door_cleared':'Door', 'cup_attempt':'Cup'}.get(kind)
        if kind == 'park' and reason == 'in_zone':
            label = 'Dock'
        if kind=='pad_end' and choice and choice['multi'] and reason.startswith('confirmed;'):
            pad = cup_fields(reason).get('pad')
            if pad in PADS.values():
                label = 'Pad'+pad
        if label and look:
            baseline = 'Cup' if at_table else 'Dock' if passed else 'Door'
            if kind=='pad_end':
                baseline = 'PadB'
            if kind=='cup_attempt' and choice and choice['matched']:
                # Three cups are visible. A generic "Cup" must not mask a wrong-side look.
                label = CHOICE_LOOKS[choice['selected']]
                baseline = CHOICE_LOOKS[2]  # fixed centre prior, no cue access
            if look['fresh_input'] is True:
                fresh_pairs[look['source']] += 1
            score = scores[look['source']]
            score['paired'] += 1
            score['route_hits'] += int(baseline == label)
            score['look_hits'] += int(look['target'] == label)
        if kind in ('table_enter','table_exit','cup_reset','dock_cancelled','choice_start','input_lost'):
            pending = None
            if choice and kind!='table_exit' and choice['matched']:
                if kind=='choice_start':
                    choice['next_prompt'] = True
                else:
                    choice['invalidated_by'] = kind
            choice = None
        if kind == 'choice_start':
            fields = cup_fields(reason)
            choice = dict(batch=fields.get('batch')=='1',
                          multi=fields.get('multi')=='1' and fields.get('requested')=='0',pad_choice=None,
                          physical_attempts=[], wrong_placements=0, regrasps=0, corrections=0,
                          attempt=attempt_id(fields),
                          requested=slot_number(fields.get('requested')), pad=fields.get('pad'),
                          table_session=len(tables) if at_table else None, after_dock=docked and at_table,
                          start_us=int(stamp), end_us=None, stage_events=dict(choice_start=len(route)-1),
                          selected=0, candidate=0, assist='None', assisted=False, body_id=None,
                          selection='missing_end', matched=False, physical_attempt=None,
                          invalidated_by=None, next_prompt=False, replayed=replayed, placed=False, linked_cycle=False)
            linked.append(choice)
            if at_table and choice['batch']:
                tables[-1]['batch'] = True
        elif kind == 'tray_invalid' and at_table:
            tables[-1].update(batch=True,tray_invalid=reason or 'invalid')
        elif kind == 'tray_snapshot' and at_table:
            tables[-1]['batch'] = True
            tables[-1]['tray_snapshots'].append(tray_snapshot(item,len(route)-1))
        elif kind == 'choice_end' and choice:
            if choice['end_us'] is not None:
                choice['invalidated_by'] = 'mixed_identity'
            else:
                confirm_choice(choice,item,len(route)-1)
        elif kind in ('pad_start','pad_end') and choice:
            pad_event(choice,item,len(route)-1)
        elif kind == 'door_cleared':
            passed = True
        elif kind in ('docked','dock_cancelled'):
            docked = kind == 'docked'
        elif kind == 'table_enter':
            at_table = True
            tables.append(dict(enter_us=int(stamp), exit_us=None, locked=None, reauthorized_us=None,
                               regripped_us=None, resumed_us=None, completed_cycle=False,
                               linked_placements=0, linked_cycle=False,
                               batch=False, batch_complete=False, tray_snapshots=[]))
        elif kind == 'table_exit' and at_table:
            at_table = False
            tables[-1].update(exit_us=int(stamp), exit_reason=reason)
        elif kind == 'cup_reset':
            slot = reason.split(';')[0]
        elif kind == 'cup_attempt':
            fields = cup_fields(reason)
            mode = fields.get('mode',session.get('table_mode'))
            pending = dict(slot=fields.get('slot',slot), hand=fields.get('hand') or r['chair_part'],
                           mode=mode, pointer=fields.get('input'), reach_m=number(fields.get('reach_m')),
                           start_position_m=position(fields),
                           after_dock=docked and at_table, prior_look=look, held=False,
                           lifted=False, outcome='incomplete', reason='missing_end', t_us=int(stamp))
            if mode == 'physical':
                pending.update(start_pad=fields.get('actual_pad'), actual_pad=None,
                               choice_fields={k:fields.get(k) for k in CHOICE_FIELDS},
                               stages_us=dict(attempt=int(stamp)), stage_events=dict(attempt=len(route)-1),
                               contacts=[], binding=None, body_id=fields.get('id'), grasp=None, stable_s=None,
                               object_id=r['object_id'], precontact_look=None, table_locked=None,
                               table_session=len(tables) if at_table else None,
                               transported=False, released=False, settled=False)
                physical.append(pending)
                # A missed grasp may be retried without reselecting the cup.
                if choice and choice['matched']:
                    if choice['multi'] and not choice['pad_choice']:
                        choice['invalidated_by'] = 'missing_pad'
                    choice['physical_attempt'] = len(physical)
                    choice['physical_attempts'].append(len(physical))
            else:
                attempts.append(pending)
        elif pending and pending['mode']=='physical' and kind.startswith('cup_'):
            physical_event(pending, item, len(route)-1)
            if kind in ('cup_failed','cup_placed'):
                pending = None
        elif pending and kind in ('cup_held','cup_lifted'):
            pending[kind[4:]] = True
        elif pending and kind in ('cup_failed','cup_placed'):
            pending.update(outcome=kind[4:], reason=reason.partition(';')[0])
            pending = None
    for a in physical:
        physical_durations(a)
    for c in linked:
        c['result'] = placement_result(c,physical)
    table_checks(drive,tables,physical,number(session.get('fixed_dt_s')),route)
    for i,table in enumerate(tables,1):
        if table['batch']:
            choices = (c for c in linked if c['table_session']==i)
            table['batch_complete'] = batch_complete(table,choices,physical)
            if not table['batch_complete'] or replayed:
                table['completed_cycle'] = False
    for c in linked:
        c['result'] = choice_result(c,tables)
    source = session['input_source']
    return dict(trial_id=trial, scene=session['scene_version'], build_sha=session.get('build_sha'),
                input_source=source, provenance=session.get('provenance') or ('Replay' if source=='Replay' else 'unknown'),
                door_width_m=session['door_width_m'], drive_rows=len(drive), event_rows=len(events),
                timeline_rows=len(timeline), counts=counts, ended_docked=docked, events=route,
                table_mode=session.get('table_mode'), kinematic_attempts=attempts,
                physical_attempts=physical, table_sessions=tables, linked_attempts=linked,
                linked_placements=sum(t['linked_placements'] for t in tables),
                linked_cycles=sum(t['linked_cycle'] for t in tables),
                batch_completed=sum(t['batch_complete'] for t in tables),
                batch_cycles=sum(t['batch_complete'] and t['linked_cycle'] for t in tables),
                wrong_placements=sum(c['wrong_placements'] for c in linked),
                regrasps=sum(c['regrasps'] for c in linked), corrections=sum(c['corrections'] for c in linked),
                look_sources=sources, max_lead_s=MAX_LEAD_S,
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
            values = cup_fields(r['reason'])
            point = position(values)
            if point:
                r['cup_m'] = point
            if 'actual_pad' in values:
                r.update(pad=values.get('pad'), actual_pad=values['actual_pad'])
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
    if s['linked_attempts']:
        yield (f"三目标选择 {len(s['linked_attempts'])} 次，指定杯落稳 {s['linked_placements']} 次，"
               f"完成重握并恢复驾驶 {s['linked_cycles']} 次。回放不重复计入重握。")
    if any(t['batch'] for t in s['table_sessions']):
        yield f"三杯连续放妥 {s['batch_completed']} 批，完成重握并恢复驾驶 {s['batch_cycles']} 批。"
    if any(c['multi'] for c in s['linked_attempts']):
        yield (f"错垫落稳 {s['wrong_placements']} 次，原位重抓 {s['regrasps']} 次，"
               f"纠正到目标垫 {s['corrections']} 次。")
    for c in s['linked_attempts']:
        mode = '回放原输入' if c['replayed'] else '辅助' if c['assisted'] else '直接确认' if c['matched'] else '未确认'
        cue = '自由选择' if c['multi'] else f"提示 {c['requested']}"
        yield (f"三目标 {c['attempt']}　{cue}　候选 {c['candidate'] or '无'}　选择 {c['selected'] or '无'}"
               f"　{mode} {c['assist']}　杯体 {c['body_id'] if c['matched'] else '无'}　联动 {c['result']}")
        if c['multi']:
            p = c['pad_choice']
            yield (f"  杯垫候选 {PADS.get(p['candidate'],'无')}　确认 {p['pad'] if p['matched'] else '无'}"
                   f"　{p['assist']}　{p['selection']}") if p else '  缺少杯垫确认'
    def seconds(t):
        return f'{t:.3f} s' if t is not None else '缺测'
    for i,a in enumerate(s['physical_attempts'],1):
        fingers = ' / '.join(dict.fromkeys(c['finger'] for c in a['contacts'] if c['finger']))
        look = a['precontact_look']
        obs = '缺测' if not look else f"{look['source']}/{look['target']}　读取提前 {seconds(look['lead_s'])}"
        if look:
            obs += '　' + {None:'输入年龄未知',True:'输入在窗内',False:'输入已过期'}[look['fresh_input']]
        yield f"Unity 物理取放 {i}　{a['slot']}　{a['hand']}　{a['outcome']} / {a['reason']}"
        if a['choice_fields']['pad'] in PADS.values():
            yield f"  目标垫 {a['choice_fields']['pad']}　结束时支撑 {a['actual_pad'] or '缺测'}"
        if 'regrip_from' in a:
            yield (f"  原位重抓　约束 {a['regrip_from']} → {a['binding']}　"
                   f"两次操作之间位移 {a['regrip_distance_m']*1000:.2f} mm")
        yield f"  首触前观察 {obs}　触指 {fingers or '无记录'}　约束 {a['binding'] or '无记录'}"
        yield (f"  接触至持有 {seconds(a['contact_to_hold_s'])}　持有至释放 {seconds(a['hold_to_release_s'])}"
               f"　释放至落稳 {seconds(a['release_to_settle_s'])}")
    for i,table in enumerate(s['table_sessions'],1):
        lock = {True:'锁定', False:'检测到授权或运动', None:'证据不足'}[table['locked']]
        yield (f"桌面阶段 {i}　车体{lock}　重新授权{'已记录' if table['reauthorized_us'] is not None else '未记录'}"
               f"　重新握杆{'已记录' if table['regripped_us'] is not None else '未记录'}"
               f"　恢复行驶{'已记录' if table['resumed_us'] is not None else '未记录'}")
        for snap in table['tray_snapshots']:
            slots = '　'.join(f"{pad} {body if body else '空' if body==0 else '缺测'}" for pad,body in snap['pads'].items())
            drift = '缺测' if snap['drift_m'] is None else f"{1000*snap['drift_m']:.3f} mm"
            yield f"  {snap['t_us']/1e6:.3f} s　{snap['stage']}　{slots}　已放杯最大漂移 {drift}"
    if not s['kinematic_attempts'] and not s['physical_attempts']:
        yield '取放未测。'
    if not s['look_sources']:
        yield '无 look 记录，观察未测。'
    for source, stats in s['look_sources'].items():
        yield f"{source}  有效观察 {stats['valid']}/{stats['rows']}，独立更新 {stats['updates']}，重复读取 {stats['rereads']}，带时钟目标 {dict(stats['targets'])}"
    if not s['candidate_comparison']:
        yield '缺少可配对的先前目标，未比较候选。'
    if s['linked_attempts'] and s['candidate_comparison']:
        yield '三目标取杯的路线基准固定为中间杯。多杯垫选择的基准固定为 B 垫。'
    for source, score in (s['candidate_comparison'] or {}).items():
        yield (f"{source} 离线事件对照 {score['paired']} 对，路线阶段命中 {score['route_hits']}，"
               f"先前目标命中 {score['look_hits']}，确认输入年龄在窗内 {s['fresh_input_pairs'][source]} 对。仅计事件，不能证明驾驶收益。")
    yield '无匹配视线时按缺测处理。Unity 模拟接触与约束不代表真实眼动、握力或手部追踪。'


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
