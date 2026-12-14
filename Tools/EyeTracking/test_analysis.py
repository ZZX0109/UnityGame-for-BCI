"""Run using python -m unittest discover -s Tools/EyeTracking."""
import math
import unittest
from collections import defaultdict

from analyze_gaze import analyze, page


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
