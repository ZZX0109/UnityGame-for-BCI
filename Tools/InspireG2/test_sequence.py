"""Negative controls for check_sequence.py plus independent rotation fixtures."""
import argparse
import csv
import io
import json
import math
from pathlib import Path
import subprocess
import sys
from types import SimpleNamespace
import unittest

from check_sequence import (DT, MODEL, Pads, audit, handoff, large_rotation, spin)


def spin_rows(angles, axis=0):
    rows = []
    for i, theta in enumerate(angles):
        theta = math.radians(theta)
        q = [0., 0., 0., math.cos(.5*theta)]
        q[axis] = math.sin(.5*theta)
        velocity = math.radians(angles[max(0, i-1)] - angles[min(len(angles)-1, i+1)])
        speed = -velocity/(DT if i in [0, len(angles)-1] else 2*DT)
        omega = [0., 0., 0.]
        omega[axis] = speed
        rows.append(SimpleNamespace(frame=i, trial='angle', q=q, o=omega))
    return rows


class SpinGates(unittest.TestCase):
    def test_signed_450_degrees(self):
        rows = spin_rows(list(range(0, 451, 3)))
        for r in rows[::2]:
            r.q = [-v for v in r.q]
        s = large_rotation(rows)
        self.assertAlmostEqual(s['twist_x_deg'], 450)
        self.assertAlmostEqual(s['projected_x_deg'], 450)
        self.assertAlmostEqual(s['angular_rate_x_deg'], 450)
        self.assertAlmostEqual(s['endpoint_deg'], 90)

    def test_oscillation_is_not_a_large_turn(self):
        angles = (list(range(0, 22, 2))+list(range(18, -2, -2)))*10
        rows = spin_rows(angles)
        self.assertGreater(spin(rows)['unsigned_path_deg'], 360.)
        with self.assertRaisesRegex(ValueError, 'insufficient signed'):
            large_rotation(rows)

    def test_partial_turn_is_insufficient(self):
        with self.assertRaisesRegex(ValueError, 'insufficient signed'):
            large_rotation(spin_rows(list(range(0, 351, 2))))

    def test_wrong_spin_sign(self):
        with self.assertRaisesRegex(ValueError, 'insufficient signed'):
            large_rotation(spin_rows(list(range(0, -440, -2))))

    def test_wrong_spin_axis(self):
        with self.assertRaisesRegex(ValueError, 'off-axis'):
            large_rotation(spin_rows(list(range(0, 190, 3)), 2))

    def test_zero_spin_rate(self):
        rows = spin_rows(list(range(401)))
        for r in rows:
            r.o[0] = 0
        with self.assertRaisesRegex(ValueError, 'spin rate'):
            large_rotation(rows)

    def test_insufficient_or_non_alternating_regrips(self):
        def fixtures(digits):
            rows = []
            for digit in digits:
                for off in (False, True, True, False):
                    pads, gaps = [(0., 0., 0.)]*3, [-.0005]*3
                    if off:
                        pads[digit], gaps[digit] = (.001, 0., 0.), .0005
                    rows.append(SimpleNamespace(frame=len(rows), mask=7 ^ ((1 << digit) if off else 0),
                                                gaps=gaps, pads=pads))
            return rows
        self.assertEqual(len(handoff(fixtures([1, 2]*6))), 12)
        for digits in ([1, 2]*5, [1]*10+[2]*10):
            with self.assertRaisesRegex(ValueError, 'six alternating'):
                handoff(fixtures(digits))

    def test_chatter_without_finger_separation(self):
        rows = [SimpleNamespace(frame=i, mask=m, gaps=[0.]*3, pads=[(0., 0., 0.)]*3)
                for i, m in enumerate([7, 5, 5, 7, 3, 3, 7])]
        with self.assertRaisesRegex(ValueError, 'distinct'):
            handoff(rows)


class TraceGates(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.raw = cls.file.read_bytes()
        cls.pads = Pads(cls.model)
        result = audit(cls.raw, cls.pads)
        if result['status'] != 'PASS':
            raise ValueError(result['errors'])

    def setUp(self):
        self.rows = list(csv.DictReader(io.StringIO(self.raw.decode('utf-8-sig'))))

    def phase(self, phase):
        return [r for r in self.rows if r['phase'] == phase]

    def result(self):
        out = io.StringIO(newline='')
        w = csv.DictWriter(out, fieldnames=list(self.rows[0]))
        w.writeheader()
        w.writerows(self.rows)
        return audit(out.getvalue().encode('utf8'), self.pads)

    def reject(self, rule):
        report = self.result()
        self.assertEqual(report['status'], 'FAIL')
        self.assertIn(rule, ' '.join(report['errors']))

    def test_optimized_python(self):
        cmd = [sys.executable, '-B', '-O', str(Path(__file__).with_name('check_sequence.py')),
               str(self.file), '--model', str(self.model)]
        r = subprocess.run(cmd, capture_output=True, check=True)
        self.assertEqual(json.loads(r.stdout)['status'], 'PASS')

    def test_whole_quaternion_inversion(self):
        for prefix in ('q', 'wr'):
            for r in self.rows[::2]:
                for c in 'xyzw':
                    r[prefix+c] = str(-float(r[prefix+c]))
        result = self.result()
        self.assertEqual(result['errors'], [])
        self.assertEqual(result['status'], 'PASS')

    def test_trial_rename(self):
        self.rows[-1]['trial'] = 'second_ball'
        self.reject('expected ball')

    def test_missing_phase(self):
        for r in self.phase('walk'):
            r['phase'] = 'turn'
        self.reject('phase')

    def test_duplicate_frame(self):
        self.rows[6]['frame'] = self.rows[5]['frame']
        self.reject('clock')

    def test_clock_restart(self):
        self.phase('release')[0]['time'] = '0'
        self.reject('clock')

    def test_nonfinite_data(self):
        self.rows[1]['wrz'] = 'nan'
        self.reject('nonfinite')

    def test_non_unit(self):
        self.phase('turn')[0]['qw'] = '1.2'
        self.reject('quaternion norm')

    def test_joint_unreachable(self):
        self.phase('shift')[-1]['j5'] = '1'
        self.reject('joint limits')

    def test_deep_penetration(self):
        self.phase('walk')[1]['pen'] = '.009'
        self.reject('penetration')

    def test_pre_attached(self):
        self.rows[0]['mask'] = '7'
        self.reject('initial object')

    def test_false_support(self):
        self.phase('carry')[-1]['ground'] = '1'
        self.reject('table-assisted')

    def test_no_lift(self):
        self.phase('lift')[-1]['pz'] = '.030'
        self.reject('lift below')

    def test_no_carry(self):
        for k in ('px', 'py'):
            self.phase('carry')[-1][k] = self.phase('lift')[-1][k]
        self.reject('carry below')

    def test_teleport(self):
        self.phase('carry')[1]['px'] = '1.3'
        self.reject('translation integration')

    def test_external_lift_assist(self):
        self.phase('carry')[1]['iz'] = '.100'
        self.reject('linear impulse')

    def test_external_torque(self):
        self.phase('walk')[3]['tx'] = '.001'
        self.reject('angular impulse')

    def test_unsupported_force(self):
        self.phase('walk')[3].update(mask='0', ix='.001')
        self.reject('impulse without contact')

    def test_wrist_assistance(self):
        r = self.phase('walk')[1]
        r['wx'] = str(float(r['wx'])+.0002)
        self.reject('wrist moved')

    def test_incompatible_joint_motion(self):
        for r in self.phase('shift'):
            for k in (4, 5, 9):
                r['j'+str(k)] = '0'
        self.assertEqual(self.result()['status'], 'FAIL')

    def test_no_regrip(self):
        for r in self.phase('walk'):
            r['mask'] = '7'
        self.assertEqual(self.result()['status'], 'FAIL')

    def test_suspended_by_one_finger(self):
        self.phase('walk')[3]['mask'] = '1'
        self.reject('lost load')

    def test_missed_release(self):
        self.phase('retreat')[-1]['mask'] = '7'
        self.reject('reattached')

    def test_no_withdrawal(self):
        for k in ('wx', 'wy', 'wz'):
            self.rows[-1][k] = self.phase('release')[-1][k]
        self.reject('withdrawal')

    def test_unsettled_load(self):
        self.rows[-1]['ground'] = '0'
        self.reject('final support')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('csv', type=Path)
    parser.add_argument('--model', type=Path, default=MODEL)
    args = parser.parse_args()
    TraceGates.file = args.csv
    TraceGates.model = args.model
    unittest.main(argv=[sys.argv[0]], verbosity=2)
