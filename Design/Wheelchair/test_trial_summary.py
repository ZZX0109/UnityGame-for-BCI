"""Synthetic offline records. No headset, device or participant data."""
import unittest

from trial_summary import summarize


class TrialTests(unittest.TestCase):
    session = dict(trial_id='X', scene_version='indoor-2', input_source='Replay', door_width_m=.9)
    drive = [dict(trial_id='X', t_us='500000', dock_error_m='0.05', heading_error_deg='-2')]

    def event(self, kind, reason=''):
        return dict(trial_id='X', t_us='500000', event_type=kind, reason=reason, object_id='', chair_part='')

    def trace(self, kind, t, valid='True', target='Cup', reason=''):
        return dict(trial_id='X', t_us='500000', unity_time_s=t, event=kind, valid=valid,
                    target_id=target, source='SimulatedMouse', reason=reason)

    def test_reread_is_not_a_new_input(self):
        obs = [dict(self.trace('look',t),source='OpenXREye',source_time_s='121.0',
                    input_age_s=age) for t,age in [(1.01,'.01'),(1.14,'.14')]]
        def event_at(t, observations=obs):
            a = summarize(self.session, self.drive, [self.event('door_cleared')],
                          observations+[self.trace('door_cleared',t)])
            return a['events'][0]['prior_look']
        m = event_at(1.25)
        self.assertAlmostEqual(m['lead_s'],.11)
        self.assertAlmostEqual(m['event_input_age_s'],.25)
        self.assertFalse(m['fresh_input'])
        late = summarize(self.session,self.drive,[self.event('door_cleared')],
                         obs+[self.trace('door_cleared',1.25)])
        self.assertEqual(late['candidate_comparison']['OpenXREye']['paired'],1)
        self.assertEqual(late['fresh_input_pairs']['OpenXREye'],0)
        self.assertFalse(m['new_update'])
        self.assertTrue(event_at(1.05, obs[:1])['fresh_input'])
        self.assertIsNone(event_at(1.25,[dict(obs[-1], input_age_s='')])['fresh_input'])
        self.assertIsNone(event_at(1.25,[dict(obs[-1], input_age_s='-1')])['fresh_input'])
        self.assertIsNone(event_at(1.25, [obs[0],dict(obs[1],source_time_s='120')])['fresh_input'])
        # Same source timestamp with an implausibly young age cannot reset freshness.
        self.assertFalse(event_at(1.25,[obs[0],dict(obs[1],input_age_s='.001')])['fresh_input'])

    def test_first_attempt_without_reset_records_slot_and_origin(self):
        r = self.event('cup_attempt','press;mode=kinematic;slot=center;x_m=2.1;y_m=0.805;z_m=4.4')
        r.update(chair_part='Elena_R',object_id='Cup')
        a = summarize(self.session,self.drive,[r])['kinematic_attempts'][0]
        self.assertEqual((a['slot'],a['hand'],a['mode']),('center','Elena_R','kinematic'))
        self.assertEqual(a['start_position_m'],[2.1,.805,4.4])
        legacy = summarize(self.session,self.drive,[self.event('cup_attempt','press')])
        self.assertIsNone(legacy['kinematic_attempts'][0]['slot'])

    def test_old_replay(self):
        events = [self.event(e) for e in ['door_cleared','park','docked','input_lost','dock_cancelled']]
        s = summarize(self.session, self.drive, events)
        self.assertEqual(s['provenance'], 'Replay')
        self.assertEqual(s['events'][1]['dock_error_m'], .05)
        self.assertEqual(s['counts']['docked'], 1)
        self.assertFalse(s['ended_docked'])
        self.assertIsNone(s['candidate_comparison'])
        self.assertEqual([e['event'] for e in s['events']], [e['event_type'] for e in events])

    def test_pairing_uses_only_prior_unity_time_even_at_same_tick(self):
        for gap in [self.trace('look',2.01,'False'),self.trace('look',''),self.trace('blur',2.01),
                    self.trace('look',2.01,target=''),self.trace('look',1.99),self.trace('look',2.3)]:
            traces = [self.trace('look',2),gap,self.trace('cup_attempt',2.02),self.trace('look',2.03)]
            s = summarize(self.session,self.drive,[self.event('cup_attempt')],traces)
            self.assertIsNone(s['events'][0]['prior_look'])
        with self.assertRaises(ValueError):
            summarize(self.session,self.drive,[dict(self.event('park'), trial_id='Y')])

    def test_post_dock_failure_then_placed(self):
        events = [self.event(k) for k in ('docked','table_enter','cup_attempt')]
        events.append(self.event('cup_failed','missed;mode=kinematic'))
        events.extend(self.event(k) for k in ('cup_attempt','cup_held','cup_lifted','cup_placed'))
        traces = [self.trace('look',1,target='Dock'),self.trace('cup_attempt',1.04),
                  self.trace('look',1.05),self.trace('cup_attempt',1.06)]
        s = summarize(dict(self.session,scene_version='indoor-3',provenance='Synthetic'),self.drive,events,traces)
        a,b = s['kinematic_attempts']
        self.assertEqual(a['reason'],'missed')
        self.assertTrue(b['after_dock'] and b['held'] and b['lifted'])
        self.assertEqual(b['outcome'],'placed')
        self.assertEqual(s['candidate_comparison']['SimulatedMouse'],dict(paired=2,route_hits=2,look_hits=1))


class PhysicalCupTests(unittest.TestCase):
    def setUp(self):
        self.session = dict(trial_id='A',scene_version='indoor-3',input_source='Desktop',
                            table_mode='physical',provenance='Synthetic',door_width_m=.9,fixed_dt_s=.02)
        self.drive = [dict(trial_id='A',t_us=str(i*20000),authorized=str(i>=14),
                           confirm=str(i==14),valid='True',cmd_v='0',cmd_yaw_rate='0',
                           actual_v='0',actual_yaw_rate='0',x_m='1.47',z_m='4.50',yaw_deg='90')
                      for i in range(16)]
        self.drive[0].update(actual_v='.05',cmd_v='.05',authorized='True')
        self.drive[-1].update(actual_v='.15',cmd_v='.15',x_m='1.473')
        self.events, self.timeline = [], []

    def log(self, tick, kind, reason='', t=None, z=4.40, body=404, **extra):
        cup = kind.startswith('cup_')
        if cup:
            reason += f';mode=physical;hand=Right;id={body};x_m=2.10;y_m=.805;z_m={z}'
        line = dict(trial_id='A',t_us=str(tick*20000),reason=reason)
        if kind != 'look':
            self.events.append(dict(line,event_type=kind,object_id='Cup' if cup else '',
                                    chair_part='Elena_R' if cup else ''))
        self.timeline.append(dict(line,event=kind,unity_time_s=10+tick*.02 if t is None else t,
                                  source='OpenXREye',target_id='Cup',valid='True',**extra))

    def run_summary(self):
        return summarize(self.session,self.drive,self.events,self.timeline)

    def full_route(self, linked=False):
        self.log(0,'docked')
        self.log(1,'table_enter')
        if linked:
            self.log(1,'choice_start','start;attempt=1;requested=2;pad=teal')
            self.log(2,'choice_end','confirmed;attempt=1;requested=2;selected=2;assist=SimulatedMouse;candidate=2;id=404;pad=teal')
        self.log(2,'look',source_time_s='704.00',input_age_s='.01')
        self.log(3,'cup_attempt','press;slot=center;input=mouse')
        self.log(4,'cup_contact','touch;finger=Index')
        self.log(5,'look',source_time_s='704.06',input_age_s='.015')
        self.log(5,'cup_contact','touch;finger=Thumb',t=10.11)
        self.log(6,'cup_held','held;binding=17')
        self.log(7,'cup_lifted')
        self.log(8,'cup_transported')
        self.log(9,'cup_released','open;binding=17')
        delay = 11 if linked else 0
        self.log(11+delay,'cup_settled','stable;stable_s=.26')
        self.log(11+delay,'cup_placed','placed')
        self.log(12+delay,'table_exit')
        self.log(14+delay,'drive_enabled','hand')
        self.log(14+delay,'dock_cancelled')
        if linked:
            self.drive[10:10] = [self.drive[10].copy() for _ in range(delay)]
            for i,row in enumerate(self.drive):
                row['t_us'] = str(20000*i)
            for rows,key in [(self.events,'event_type'),(self.timeline,'event')]:
                for r in rows:
                    if r[key].startswith('cup_'):
                        r['reason'] += ';attempt=1;target=2;pad=teal'

    def multi_route(self, landings=('A','B'), batch=()):
        # A single V5 round or several V6 rounds on the same tabletop.
        self.log(0,'docked')
        self.log(1,'table_enter')
        t, binding = 2, 17
        pads = dict.fromkeys('ABC',0)
        for attempt,(slot,goal,stops) in enumerate(batch or [(2,'B',landings)],1):
            body, dest = 402+slot, 'ABC'.index(goal)+1
            phase = f'attempt={attempt};requested=0'
            self.log(t,'choice_start',f'start;{phase};pad=pending;multi=1'+(';batch=1' if batch else ''))
            if not stops:
                self.log(t+1,'choice_end',f'cancelled;{phase};selected=0;assist=None;candidate=0;id=0;pad=pending;multi=1')
                t += 2
                continue
            self.log(t+1,'choice_end',f'confirmed;{phase};selected={slot};assist=SimulatedMouse;candidate={slot};id={body};pad=pending;multi=1')
            self.log(t+1,'pad_start',f'start;attempt={attempt};id={body}')
            self.log(t+2,'pad_end',f'confirmed;attempt={attempt};selected={dest};candidate={dest};assist=OpenXREye;id={body};pad={goal}')
            t += 3
            start = 'none'
            for pad in stops:
                def cup(i,event,reason,actual='none'):
                    self.log(t+i,'cup_'+event,reason+f';attempt={attempt};target={slot};pad={goal};actual_pad={actual}',
                             body=body,z={'none':4.4,'A':4.48,'B':4.36,'C':4.24}[actual])
                cup(0,'attempt','press;slot='+('left','center','right')[slot-1]+';input=mouse',start)
                cup(1,'contact','touch;finger=Index')
                cup(2,'held',f'held;binding={binding}')
                cup(3,'lifted','clear')
                cup(4,'transported','over_pad')
                cup(5,'released',f'open;binding={binding}')
                cup(18,'settled','stable;stable_s=.26',pad)
                if pad==goal:
                    cup(18,'placed','placed',pad)
                    if batch:
                        pads[pad] = body
                        state = f';attempt={attempt};'+''.join(f'{k}={v};' for k,v in pads.items())+'drift_m=.0001'
                        self.log(t+18,'tray_snapshot','placed'+state)
                else:
                    cup(18,'failed','wrong_pad',pad)
                t += 20
                binding += 1
                start = pad
        if batch:
            self.log(t,'tray_snapshot','exit'+state)
        self.log(t,'table_exit')
        self.log(t+1,'drive_enabled','hand')
        self.log(t+1,'dock_cancelled')
        self.drive[1:-2] = [dict(self.drive[1],t_us=str(i*20000)) for i in range(1,t+1)]
        for i,row in enumerate(self.drive):
            row['t_us'] = str(i*20000)

    def test_batch_preserves_three_confirmed_cups_through_regrip_and_reselection(self):
        self.multi_route(batch=[(2,'C','AC'),(1,'A',''),(1,'B','B'),(3,'A','A')])
        data = self.run_summary()
        self.assertEqual([data[k] for k in ('linked_placements','corrections','batch_completed','batch_cycles')],[3,1,1,1])
        tray = data['table_sessions'][0]['tray_snapshots']
        self.assertEqual([snap['attempt'] for snap in tray],[1,3,4,4])
        self.assertEqual(tray[-1]['pads'],dict(A=405,B=403,C=404))
        self.session.update(input_source='Replay',replay_of='source')
        data = self.run_summary()
        self.assertEqual((data['batch_completed'],data['batch_cycles'],data['linked_cycles']),(1,0,0))

    def test_batch_requires_distinct_cups_pads_and_continuous_support(self):
        for batch in ([(2,'C','C')],[(2,'C','C'),(2,'B','B'),(3,'A','A')],
                      [(2,'C','C'),(1,'C','C'),(3,'A','A')]):
            self.setUp()
            self.multi_route(batch=batch)
            data = self.run_summary()
            self.assertEqual((data['batch_completed'],data['linked_cycles']),(0,0))
        self.setUp()
        self.multi_route(batch=[(2,'C','C'),(1,'B','B'),(3,'A','A')])
        end = next(i for i,e in enumerate(self.events) if e['reason'].startswith('exit;'))
        for i,old,new in [(end,'C=404','C=403'),(end,'drift_m=.0001','drift_m=.006'),
                          (end,'exit','placed'),(end,'attempt=3','attempt=1')]:
            rows = self.events.copy()
            rows[i] = dict(rows[i],reason=rows[i]['reason'].replace(old,new))
            self.assertEqual(summarize(self.session,self.drive,rows)['linked_cycles'],0)
        self.events.insert(end,dict(self.events[end],event_type='tray_invalid'))
        self.assertEqual(self.run_summary()['batch_completed'],0)

    def test_pad_choice_and_regrip_are_independent(self):
        self.multi_route()
        data = self.run_summary()
        c, = data['linked_attempts']
        self.assertEqual((c['assist'],c['pad_choice']['assist']),('SimulatedMouse','OpenXREye'))
        self.assertEqual(c['physical_attempts'],[1,2])
        a,b = data['physical_attempts']
        self.assertEqual((a['actual_pad'],b['start_pad'],b['actual_pad']),('A','A','B'))
        self.assertEqual((b['regrip_from'],b['binding'],b['regrip_distance_m']),('17','18',0))
        for key in ('wrong_placements','regrasps','corrections','linked_cycles','linked_placements'):
            self.assertEqual(data[key],1,key)
        self.session.update(input_source='Replay',replay_of='source')
        self.assertEqual(self.run_summary()['linked_cycles'],0)

    def test_wrong_landing_never_completes_a_cycle(self):
        self.multi_route(('A',))
        data = self.run_summary()
        self.assertEqual(data['linked_attempts'][0]['result'],'wrong_pad')
        self.assertEqual(data['wrong_placements'],1)
        for key in ('regrasps','corrections','linked_cycles','linked_placements'):
            self.assertEqual(data[key],0,key)

    def test_direct_pad_choice_and_correct_first_landing(self):
        self.multi_route(('B',))
        p = next(r for r in self.events if r['event_type']=='pad_end')
        p['reason'] = p['reason'].replace('OpenXREye','RightController').replace('candidate=2','candidate=1')
        data = self.run_summary()
        self.assertFalse(data['linked_attempts'][0]['pad_choice']['assisted'])
        self.assertEqual((data['linked_placements'],data['linked_cycles']),(1,1))
        self.assertEqual((data['wrong_placements'],data['regrasps'],data['corrections']),(0,0,0))

    def test_invalid_destination_or_discontinuous_regrip(self):
        self.multi_route()
        for kind,old,new in [('pad_end','confirmed','cancelled'),('pad_end','id=404','id=405'),
                             ('pad_end','candidate=2','candidate=1'),('pad_end','pad=B','pad=A'),
                             ('cup_attempt','z_m=4.48','z_m=4.36'),('cup_attempt','actual_pad=A','actual_pad=C'),
                             ('cup_placed','actual_pad=B','actual_pad=A'),('cup_failed','actual_pad=A','actual_pad=B')]:
            with self.subTest(kind=kind,old=old,new=new):
                rows = [dict(r,reason=r['reason'].replace(old,new)) if r['event_type']==kind else r for r in self.events]
                self.assertNotEqual(rows,self.events)
                s = summarize(self.session,self.drive,rows)
                self.assertEqual((s['linked_placements'],s['linked_cycles'],s['corrections']),(0,0,0))
        for missing in ('pad_start','pad_end'):
            rows = [r for r in self.events if r['event_type']!=missing]
            self.assertEqual(summarize(self.session,self.drive,rows)['linked_cycles'],0)
        for r in self.events:
            r['reason'] = r['reason'].replace('binding=18','binding=17')
        self.assertEqual(self.run_summary()['regrasps'],0)
        self.assertEqual(self.run_summary()['linked_cycles'],0)

    def test_missed_click_is_not_a_regrip_and_keyboard_is_not_regrip(self):
        self.multi_route()
        i = max(i for i,r in enumerate(self.events) if r['event_type']=='cup_attempt')
        press = self.events[i]
        self.events[i:i] = [press,dict(press,event_type='cup_failed',reason=press['reason'].replace('press','missed'))]
        next(r for r in self.events if r['event_type']=='drive_enabled')['reason']=''
        data = self.run_summary()
        self.assertEqual((data['wrong_placements'],data['regrasps'],data['corrections']),(1,1,1))
        self.assertEqual((data['linked_placements'],data['linked_cycles']),(1,0))

    def test_choice_links_to_same_body_and_regrip(self):
        self.full_route(linked=True)
        data = self.run_summary()
        c, = data['linked_attempts']
        self.assertEqual((c['requested'],c['candidate'],c['selected'],c['body_id']),(2,2,2,'404'))
        self.assertTrue(c['matched'] and c['linked_cycle'] and c['assisted'])
        self.assertEqual(c['assist'],'SimulatedMouse')
        self.assertTrue(data['table_sessions'][0]['linked_cycle'])
        self.session.update(input_source='Replay',replay_of='source')
        c, = self.run_summary()['linked_attempts']
        self.assertTrue(c['replayed'])
        self.assertFalse(c['linked_cycle'])

    def test_three_placements_share_one_exit_and_regrip(self):
        self.full_route(linked=True)
        end = next(i for i,e in enumerate(self.events) if e['event_type']=='table_exit')
        # Repeat the table segment only. Keep exactly one approach, exit and restart.
        seq, departure = self.events[2:end], self.events[end:]
        width = (int(departure[0]['t_us'])-int(seq[0]['t_us']))//20000
        self.events = self.events[:2]
        for i in range(3):
            for e in seq:
                reason = e['reason'].replace('attempt=1',f'attempt={i+1}').replace('id=404',f'id={403+i}')
                for key in ('requested','selected','candidate','target'):
                    reason = reason.replace(key+'=2',f'{key}={i+1}')
                self.events.append(dict(e,t_us=str(int(e['t_us'])+i*width*20000),reason=reason))
        for e in departure:
            self.events.append(dict(e,t_us=str(int(e['t_us'])+2*width*20000)))
        self.drive[10:10] = [self.drive[10].copy() for _ in range(2*width)]
        for i,r in enumerate(self.drive):
            r['t_us'] = str(i*20000)
        data = summarize(self.session,self.drive,self.events)
        self.assertEqual([c['result'] for c in data['linked_attempts']],['placed','placed','completed'])
        self.assertEqual((data['linked_placements'], data['linked_cycles']),(3,1))

    def test_choice_does_not_join_foreign_or_interrupted_events(self):
        self.full_route(linked=True)
        for kind,old,new in [('choice_end','confirmed','wrong_target'),('choice_end','confirmed','cancelled'),
                             ('choice_end','selected=2','selected=1'),('choice_end','id=404','id=403'),
                             ('choice_end','candidate=2','candidate=1'),('cup_attempt','attempt=1','attempt=2'),
                             ('cup_held','target=2','target=3'),('cup_settled','stable_s=.26','stable_s=.06'),
                             ('cup_placed','pad=teal','pad=red'),('table_exit','','interrupted'),
                             ('drive_enabled','hand','')]:
            with self.subTest(kind=kind,change=new):
                e = next(e for e in self.events if e['event_type']==kind)
                original = e['reason']
                e['reason'] = original.replace(old,new)
                data = self.run_summary()
                e['reason'] = original
                self.assertFalse(data['linked_attempts'][0]['linked_cycle'])
                self.assertFalse(data['table_sessions'][0]['linked_cycle'])

    def test_pointer_retry_but_no_silent_reuse_after_reset(self):
        self.full_route(linked=True)
        end = self.events[3]
        end['reason'] = end['reason'].replace('SimulatedMouse','MouseProxy').replace('candidate=2','candidate=0')
        press = self.events[4]
        self.events[4:4] = [press, dict(press,event_type='cup_failed',reason=press['reason'].replace('press','missed'))]
        c, = self.run_summary()['linked_attempts']
        self.assertTrue(c['linked_cycle'])
        self.assertFalse(c['assisted'])
        self.assertEqual(c['physical_attempt'],2)
        self.events.insert(6,dict(press,event_type='cup_reset'))
        c, = self.run_summary()['linked_attempts']
        self.assertFalse(c['linked_cycle'])

    def test_first_touch_not_later_finger_and_full_cycle(self):
        self.full_route()
        data = self.run_summary()
        self.assertEqual(data['kinematic_attempts'], [])
        a, = data['physical_attempts']
        self.assertEqual([r['finger'] for r in a['contacts']],['Index','Thumb'])
        self.assertEqual((a['slot'],a['binding'],a['outcome']),('center','17','placed'))
        self.assertEqual((a['body_id'],a['stages_us']['contact']),('404',80000))
        self.assertEqual((a['contact_to_hold_s'],a['release_to_settle_s']),(.04,.04))
        self.assertAlmostEqual(a['precontact_look']['lead_s'],.04)
        self.assertAlmostEqual(a['precontact_look']['event_input_age_s'],.05)
        self.assertTrue(a['precontact_look']['fresh_input'])
        table, = data['table_sessions']
        self.assertTrue(table['locked'] and table['completed_cycle'])
        self.assertEqual(table['regripped_us'],280000)
        self.assertEqual((table['reauthorized_us'],table['resumed_us']),(280000,300000))

    def test_failed_and_incomplete_are_not_placements(self):
        self.log(0,'docked')
        self.log(1,'table_enter')
        self.log(2,'cup_attempt','press')
        self.log(2,'look',t=10.05)
        self.log(3,'cup_failed','out_of_reach')
        self.log(4,'cup_attempt','press')
        self.log(5,'cup_contact','touch;finger=Thumb')
        self.log(6,'cup_placed','placed')
        self.log(7,'table_exit')
        a,b = self.run_summary()['physical_attempts']
        self.assertEqual((a['outcome'],a['reason']),('failed','out_of_reach'))
        self.assertIsNone(b['precontact_look'])
        self.assertIsNone(b['contact_to_hold_s'])
        self.assertEqual(b['outcome'],'incomplete')

    def test_look_must_be_after_table_entry_and_precede_contact(self):
        self.log(0,'docked')
        self.log(1,'look')
        self.log(2,'table_enter')
        self.log(2,'cup_attempt')
        self.log(3,'cup_contact','touch;finger=Thumb')
        self.log(4,'look')
        self.log(5,'cup_failed','no_binding')
        self.log(6,'cup_attempt')
        self.log(11,'look',t=10.23,source_time_s='4.23',input_age_s='.12')
        self.log(14,'cup_contact','touch;finger=Index')
        self.log(15,'cup_failed','no_binding')
        a,b = self.run_summary()['physical_attempts']
        self.assertIsNone(a['precontact_look'])
        self.assertFalse(b['precontact_look']['fresh_input'])
        self.assertIsNone(a['table_locked'])  # never exited

    def test_locked_missing_motion_and_unauthorized_restart(self):
        self.full_route()
        for fields in (dict(authorized='True'),dict(actual_yaw_rate='0.01'),dict(x_m='1.55')):
            with self.subTest(fields=fields):
                saved = self.drive[5]
                self.drive[5] = dict(saved,**fields)
                s = self.run_summary()['table_sessions'][0]
                self.assertFalse(s['locked'])
                self.assertFalse(s['completed_cycle'])
                self.drive[5] = saved
        self.drive[14]['confirm']='False'
        self.assertIsNone(self.run_summary()['table_sessions'][0]['reauthorized_us'])
        del self.drive[5]
        self.assertIsNone(self.run_summary()['table_sessions'][0]['locked'])

    def test_resume_by_keyboard_does_not_prove_manual_grip(self):
        self.full_route()
        next(e for e in self.events if e['event_type']=='drive_enabled')['reason']=''
        table, = self.run_summary()['table_sessions']
        self.assertEqual(table['resumed_us'],300000)
        self.assertIsNone(table['regripped_us'])
        self.assertFalse(table['completed_cycle'])

    def test_cannot_join_different_hands_bodies_or_bindings(self):
        self.full_route()
        for kind,old,new in [('cup_held','hand=Right','hand=Left'),
                             ('cup_lifted','id=404','id=405'),
                             ('cup_released','binding=17','binding=18')]:
            with self.subTest(kind=kind):
                event = next(e for e in self.events if e['event_type']==kind)
                original = event['reason']
                event['reason'] = original.replace(old,new)
                data = self.run_summary()
                event['reason'] = original
                self.assertEqual(data['physical_attempts'][0]['outcome'],'incomplete')
                self.assertFalse(data['table_sessions'][0]['completed_cycle'])
