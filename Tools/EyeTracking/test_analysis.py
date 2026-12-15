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



class QualityTests(unittest.TestCase):
    def test_duplicate_rendering_keeps_update_precision(self):
        for repeat in (1, 2):
            rows = []
            for i in range(50):
                for j in range(repeat):
                    r = sample((i+j/repeat)*.02, i%2)
                    r['source_time_s'] = str(i*.02)
                    rows.append(r)
            m = analyze(rows)
            self.assertAlmostEqual(m['static_rms_raw_deg'], math.sqrt(49/(50*repeat-1)))
            u = m['updates']
            self.assertEqual(u['count'], 50)
            self.assertAlmostEqual(u['repeat_fraction'], (repeat-1)/repeat)
            self.assertAlmostEqual(u['rms_raw_deg'], 1)
            self.assertAlmostEqual(u['hz'], 50)
            self.assertAlmostEqual(m['targets']['1']['update_time_s'], .98)

    def test_gaps_loss_backwards_and_missing_do_not_join_pairs(self):
        rows = []
        for i, stamp in enumerate(('0', '.02', '.01', '.02', '.04', '', '.06', 'lost', '.08', '.40', '.42')):
            r = sample(i*.02, 0 if i < 2 else 10, stamp!='lost')
            r.update(source='OpenXREye', source_time_s=stamp)
            rows.append(r)
        u = analyze(rows)['updates']
        self.assertEqual((u['repeated'],u['reversed'],u['missing'],u['gaps']), (1,1,1,1))
        self.assertEqual((u['count'],u['intervals']), (7,2))
        self.assertAlmostEqual(u['rms_raw_deg'], 0)
        self.assertIsNone(u['hz'])
        self.assertEqual([i['kind'] for i in u['anomalies']],
                         ['clock_reversed','clock_missing','tracking_invalid','source_gap'])
        self.assertIsNone(analyze([sample(0)])['updates']['rms_raw_deg'])

    def test_loss_and_end_reason_are_independent(self):
        rows = []
        for region in range(1,10):
            for j in range(50):
                r = sample(region+j*.02, .1, region not in (3,7))
                r.update(expected_id=str(region),source='OpenXREye',source_time_s=r['time_s'])
                rows.append(r)
        for reason in ('complete','stopped'):
            m = analyze(rows+[dict(event='end',result=reason+';duration_s=10')])
            self.assertTrue(m['complete_record'])
            self.assertEqual(m['task_completed'],reason=='complete')
            self.assertEqual(m['end_reason'],reason)
            self.assertFalse(m['evaluable'])
            self.assertEqual(m['missing_ids'],['3','7'])
            self.assertEqual(m['coverage'],'7/9')
            self.assertAlmostEqual(m['targets']['2']['valid_time_s'], .98)
            self.assertIn('7/9',page([m]))
            self.assertEqual([i['first_sample'] for i in m['updates']['anomalies'] if i['kind']=='tracking_invalid'],[101,301])
            self.assertIn('异常片段',page([m]))
        self.assertFalse(analyze(rows)['complete_record'])

    def test_retry_is_not_full_coverage_and_stopped_is_not_complete(self):
        from pico_coverage import evidence
        rows = [defaultdict(str,sample(0),event='begin',result='planned_ids=3|7;retry_of=first.csv')]
        for i in range(16):
            r = sample(i*.02)
            r.update(expected_id='3' if i<8 else '7',source_time_s=r['time_s'])
            rows.append(r)
        rows.append(defaultdict(str,sample(.4),event='end',result='complete;duration_s=0.4'))
        for r in rows:
            r['source']='OpenXREye'
        m = analyze(rows)
        self.assertEqual(m['coverage'],'2/2')
        self.assertTrue(m['evaluable'])
        self.assertFalse(m['full_nine'])
        self.assertTrue(evidence([m])[3][1].startswith('0 '))
        rows[-1]['result']='stopped;duration_s=0.4'
        self.assertFalse(analyze(rows)['evaluable'])

    def test_render_or_source_boundaries_split_measurement(self):
        a,b,c = sample(.05),sample(.04,20),sample(.07,30)
        for i,r in enumerate((a,b,c)):
            r['source_time_s']=str(i*.01)
        c['source']='HeadDirection'
        m = analyze([a,b,c])
        self.assertIsNone(m['updates']['rms_raw_deg'])
        self.assertIsNone(m['static_rms_raw_deg'])
        self.assertEqual(m['updates']['render_reversed'],1)


if __name__=='__main__':
    unittest.main()
