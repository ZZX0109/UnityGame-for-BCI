"""Run using python -m unittest discover -s Tools/EyeTracking."""
import math
import unittest
from collections import defaultdict

from analyze_gaze import analyze, page, interaction


def sample(t, angle=0, valid=True):
    r = defaultdict(str, task="NinePoints", source="SimulatedMouse", event='sample', valid=str(int(valid)), time_s=str(t))
    if valid:
        a = math.radians(angle)
        for p in ('dir_', 'filtered_d'):
            for c, val in zip('xyz', (math.sin(a), 0, math.cos(a))):
                r[p+c] = str(val)
        for c in 'xyz':
            r['origin_'+c] = '0'
            r['stimulus_'+c] = str(int(c=='z'))
        r.update(expected_id='1', error_deg=str(abs(angle)), offset_m=str(abs(math.tan(a))))
    return r


class ReplayTests(unittest.TestCase):
    def test_straightness_and_gaps(self):
        def step(kind,t,x,y):
            return defaultdict(str,event=kind,time_s=str(t),hand='Left',hand_source='MANUAL',
                               point_x=str(x),point_y=str(y),point_z='0')
        r=interaction([step('reach_start',0,0,0),step('wrist',.1,1,0),step('reach_stop',.2,1,1),
                       step('reach_start',1,0,0),step('reach_stop',2,1,0)])
        self.assertEqual(len(r['reaches']),1)
        self.assertAlmostEqual(r['reaches'][0]['straightness'],math.sqrt(.5))

    def test_device_coverage_excludes_proxies_and_stale_input(self):
        from pico_coverage import evidence
        rows = [sample(i/60) for i in range(12)]
        rows.append(defaultdict(str,rows[-1],event='end'))
        for source in ('SimulatedMouse','HeadDirection','OpenXREye'):
            for row in rows:
                row.update(source=source,source_time_s='0.2')
            report=evidence([analyze(rows)])
            self.assertEqual(len(report),12)
            self.assertTrue(report[0][1].startswith('0 '))
        for row in rows:
            row['source_time_s']=row['time_s']
        self.assertTrue(evidence([analyze(rows)])[0][1].startswith('1 '))
        self.assertTrue(evidence([analyze(rows[:-1])])[0][1].startswith('0 '))

    def test_separate_hands_reject_late_and_count_cancel(self):
        def event(kind,t,side='',target='',obj='',info=''):
            return defaultdict(str,event=kind,time_s=str(t),hand=side,target_id=target,object_id=obj,result=info)
        group=[event('intent_before_contact',1,'Left','A','A','lead_s=0.105'),
               event('intent_before_contact',1,'Right','A','A','lead_s=0.035'),
               event('intent_result',1.1,'Right','','A'),event('intent_result',1.2,'Left','','A'),
               event('trial_begin',2),event('trial_cancel',3),event('trial_begin',4),
               event('trial_end',5,info='outcome=lifted')]
        output=interaction(group)
        self.assertEqual(output['counts'],dict(abstain=1,match=1))
        self.assertEqual([e['outcome'] for e in output['trials']],['cancelled','lifted'])

    def test_wrist_gap_not_motion_and_no_double_counted_input_times(self):
        group=[sample(0),sample(.02)]
        for r in group:
            r.update(source='OpenXREye',source_time_s='12')
        for t,x in [(0,'0'),(.1,'0.1'),(.5,'1')]:
            group.append(defaultdict(str,time_s=str(t),event='wrist',hand_source='MANUAL',hand='Left',
                point_x=x,point_y='0',point_z='0'))
        output=interaction(group)
        self.assertEqual(output['distinct_eye_updates'],1)
        self.assertAlmostEqual(output['hands']['MANUAL/Left']['path_m'],.1)

    def test_known_offset_and_loss(self):
        group=[sample(0,1), sample(.06,1), sample(.12,1), sample(.13,0,False), sample(.34,2), sample(.6,2)]
        group[2]['ivt']='1'
        metrics=analyze(group)
        self.assertEqual(1,metrics['lost'])
        self.assertEqual(1,metrics['gap'])
        self.assertAlmostEqual(.21,metrics['recoveries_s'][0])
        self.assertAlmostEqual(1.4,metrics['mean_target_deg'])
        self.assertAlmostEqual(0,metrics['static_rms_raw_deg'])
        self.assertEqual(0,metrics['ivt_disagreements'])
        self.assertIn('SimulatedMouse',page([metrics]))

    def test_recomputes_and_detects_false_label(self):
        group=[sample(0),sample(.05,10),sample(.1,20)]
        group[1]['ivt']='1'
        group[2]['world_deg_s']='100'
        metrics=analyze(group)
        self.assertEqual(0,metrics['ivt_runs'])
        self.assertEqual(1,metrics['ivt_disagreements'])
        self.assertAlmostEqual(100,metrics['speed_mae_deg_s'])

    def test_unknown_or_missing_ray(self):
        r=sample(1)
        r['valid']='0'
        with self.assertRaises(ValueError):
            analyze([r])
        r=sample(1)
        r['dir_z']='nan'
        with self.assertRaises(ValueError):
            analyze([r])

    def test_raw_and_filtered_are_not_mixed(self):
        group=[sample(0,0),sample(.05,2)]
        group[1]['filtered_dx']='0'
        group[1]['filtered_dz']='1'
        metrics=analyze(group)
        self.assertAlmostEqual(2,metrics['static_rms_raw_deg'])
        self.assertAlmostEqual(0,metrics['static_rms_filtered_deg'])
        self.assertAlmostEqual(1,metrics['mean_target_deg'])


if __name__=='__main__':
    unittest.main()
