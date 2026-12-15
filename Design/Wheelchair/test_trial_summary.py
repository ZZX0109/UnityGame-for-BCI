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
