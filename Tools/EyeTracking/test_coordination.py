"""Offline E3 regression with synthetic Unity event rows."""
import unittest
from collections import defaultdict

from analyze_gaze import analyze, interaction, page


def row(event, t, *, task='ManualDesk', expected='A', target='', obj='', result='', **extra):
    return defaultdict(str, event=event, time_s=str(t), task=task, source='SimulatedMouse',
                       expected_id=expected, target_id=target, object_id=obj, result=result, **extra)


class CoordinationTests(unittest.TestCase):
    def test_attempt_denominators_and_actual_object(self):
        rows = []
        for n, (outcome, contact, held, comparison) in enumerate([
                ('wrong_object', 'B', 'B', 'mismatch'), ('no_contact', '', '', 'unscored'),
                ('contact_only', 'A', '', 'unscored'), ('placed', 'A', 'A', 'match'),
                ('missing', '', '', 'unscored')]):
            def add(event, dt, extra='', **kw):
                meta = f'attempt_id={n};hold_kind=physical_constraint;elapsed_s={dt}'
                rows.append(row(event, n+dt, hand_source='MANUAL', result=meta+extra, **kw))
            add('attempt_begin', 0)
            add('attempt_look', .1, target='A')
            if held:
                add('attempt_bound', .2, obj=held, source_time_s=str(10+n), point_x='1', point_y='2', point_z='3')
            if outcome == 'placed':
                add('attempt_lifted', .3, obj=held)
                add('attempt_released', .5, obj=held)
            add('attempt_end', .8, f';contact_id={contact};prior={"A" if held else ""};comparison={comparison}'
                f';outcome={outcome};gaze_missing={outcome in ("missing", "placed")};stable_s={".25" if outcome=="placed" else ""}',
                obj=held, target='A' if held else '')
        report = analyze(rows)
        stats = report['coordination']
        self.assertEqual(stats['attempt_summary'], dict(total=5, scored=2, matches=1))
        wrong, missed, touched, placed, missing = stats['attempts']
        self.assertEqual((wrong['target'],wrong['prior'],wrong['held']), ('A','A','B'))
        self.assertEqual((missed['looked'],missed['contact_id']), (['A'],''))
        self.assertEqual((touched['contact_id'],touched['held']), ('A',''))
        self.assertEqual((placed['bound_s'],placed['lifted_s'],placed['released_s'],placed['stable_s']), (.2,.3,.5,.25))
        bound = next(e for e in stats['events'] if e['event']=='attempt_bound')
        self.assertEqual((bound['point_m'],bound['source_clock'],bound['source_time_s']), ((1,2,3),'physics',10))
        self.assertTrue(placed['gaze_missing'])  # reacquired before grasp, valid comparison
        self.assertEqual(missing['outcome'], 'missing')
        self.assertIn('可评分 2', page([report]))

    def test_unfinished_and_legacy_lift_are_not_placement(self):
        data = analyze([row('trial_begin', 0), row('first_fixation', .1, target='A'),
                        row('trial_end', .5, obj='A', result='outcome=lifted'),
                        row('attempt_begin', 1, result='attempt_id=2;hold_kind=physical_constraint'),
                        row('attempt_end', 2, result='attempt_id=99;outcome=placed;comparison=match')])
        c = data['coordination']
        self.assertEqual(c['attempt_summary'], dict(total=1, scored=0, matches=0))
        self.assertEqual(c['attempts'][0]['outcome'], 'incomplete')
        self.assertEqual(c['trials'][0]['outcome'], 'lifted')
        self.assertIn('持续命中', page([data]))

    def test_constraint_sources_are_separate(self):
        c = interaction([row('task_hold', 0, task='ADL/Cup', hand_source='ADL_KINEMATIC'),
                         row('constraint_acquired', 1, task='Replay/Test'),
                         row('constraint_acquired', 2, hand_source='MANUAL')])
        self.assertEqual(c['hold_counts'], dict(replay=1, kinematic=1, physical_constraint=1))
        self.assertEqual(c['attempt_summary']['total'], 0)

    def test_selection_counts_attempts_not_only_final_hits(self):
        def select(t, target, expected='1'):
            return row('select', t, task='Selection', target=target, expected=expected,
                       result=f'via=SimulatedClick;correct={target==expected};elapsed_s={t}')
        data = analyze([row('begin', 0, task='Selection', expected='1', result='mode=NearPinch'),
                        row('near_attempt', .1, task='Selection', expected='1', result='wrong_side'),
                        select(.3,'2'), select(.4,'1'), select(.6,'6','6'), select(.8,'3','2'),
                        row('end', 1, task='Selection', expected='', result='stopped;duration_s=1')])
        s = data['coordination']['selection']
        self.assertEqual((s['first_correct'],s['confirmed_targets'],s['retries'],s['wrong_confirms']), (1,3,1,2))
        self.assertEqual((s['completed'],s['unfinished'],s['presented']), (2,7,3))
        self.assertAlmostEqual(s['first_accuracy'], 1/3)
        self.assertIsNone(s['completion_s'])
        self.assertIn('首选正确', page([data]))

    def test_search_missing_confirmation_has_no_first_accuracy(self):
        rows = [row('begin', 0, task='Search', expected='2')]
        self.assertIsNone(interaction(rows)['selection']['first_accuracy'])
        rows.extend([row('select', 1, task='Search', expected='2', target='2', result='correct=True;elapsed_s=1'),
                     row('end', 1, task='Search', expected='', result='complete;duration_s=1')])
        s = interaction(rows)['selection']
        self.assertEqual((s['first_accuracy'], s['completion_s'], s['unfinished']), (1, 1, 0))

    def test_corrected_selection_keeps_the_initial_error(self):
        rows = [row('begin', 0, task='Selection', expected='1', result='mode=Dwell'),
                row('select', .2, task='Selection', expected='1', target='4', result='correct=False')]
        for i in range(9):
            target = str(i*5%9+1)
            rows.append(row('select', i+1, task='Selection', expected=target, target=target,
                            result='via=Dwell;correct=True;elapsed_s=1'))
        rows.append(row('end', 9, task='Selection', expected='', result='complete;duration_s=9'))
        data = analyze(rows)
        s = data['coordination']['selection']
        self.assertEqual((data['confirms'],data['correct'],s['first_correct']), (10,9,8))
        self.assertEqual((s['retries'],s['wrong_confirms'],s['unfinished'],s['completion_s']), (1,1,0,9))
        self.assertEqual(s['targets']['1']['first_choice'], '4')
