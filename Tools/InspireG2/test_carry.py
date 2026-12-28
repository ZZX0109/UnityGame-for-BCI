"""Run mutations in memory against a fresh Unity MotionMatrix CSV."""
import csv
import io
import json
from pathlib import Path
import subprocess
import sys
import unittest

from check_carry import audit


class CarryReview(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.sample = cls.file.read_bytes()
        result = audit(cls.sample)
        if result['status'] != 'PASS':
            raise ValueError(result['errors'])
        cls.reference = result['trials']

    def setUp(self):
        self.rows = list(csv.DictReader(io.StringIO(self.sample.decode('utf-8-sig'))))

    def at(self, trial, frame):
        return next(r for r in self.rows if r['trial'] == trial and int(r['frame']) == frame)

    def reject(self, rule=None):
        out = io.StringIO(newline='')
        w = csv.DictWriter(out, fieldnames=list(self.rows[0]))
        w.writeheader()
        w.writerows(self.rows)
        result = audit(out.getvalue().encode('utf-8'))
        self.assertEqual(result['status'], 'FAIL')
        if rule:
            self.assertIn(rule, ' '.join(result['errors']))

    def test_unmodified_cli_optimized(self):
        cmd = [sys.executable, '-B', '-O', str(Path(__file__).with_name('check_carry.py')), str(self.file)]
        run = subprocess.run(cmd, capture_output=True, check=True)
        self.assertEqual(json.loads(run.stdout)['status'], 'PASS')

    def test_missing_trial(self):
        self.rows = [r for r in self.rows if r['trial'] != 'lost']
        self.reject('missing trials')

    def test_missing_frame(self):
        self.rows.remove(self.at('box_carry', 55))
        self.reject('sequence')

    def test_duplicate_time(self):
        self.at('cylinder_carry', 145)['time'] = self.at('cylinder_carry', 144)['time']
        self.reject('sequence')

    def test_invalid_source(self):
        self.at('cylinder_carry', 160)['valid'] = '0'
        self.reject('grip without valid opposition')

    def test_too_few_contacts(self):
        self.at('box_carry', 175)['contacts'] = '1'
        self.reject('grip without valid opposition')

    def test_nonfinite(self):
        self.at('box_carry', 12)['vz'] = 'NaN'
        self.reject('nonfinite')

    def test_airborne_table_support(self):
        self.at('cylinder_slip', 170)['supported'] = '1'
        self.reject('support')

    def test_teleport(self):
        self.at('box_carry', 204)['obj_x'] = '.5'
        self.reject('position jump')

    def test_zero_traction_still_follows_hand(self):
        for row in self.rows:
            if row['trial'] == 'box_carry':
                row.update(mu='0', limit_N='0')
        self.reject('insufficient traction')

    def test_insufficient_nonzero_force(self):
        self.at('cylinder_carry', 209).update(limit_N='0.01')
        self.reject('insufficient traction')

    def test_lift_labels_without_clearance(self):
        for row in self.rows:
            if row['trial'] == 'box_carry':
                row.update(obj_z='0', supported='1', vz='0')
        self.reject()

    def test_no_horizontal_transport(self):
        for row in self.rows:
            if row['trial'] == 'cylinder_carry':
                row.update(obj_x='0', obj_y='0', vx='0', vy='0')
        self.reject()

    def test_moved_object_without_wrist(self):
        for row in self.rows:
            if row['trial'] == 'box_carry':
                row.update(hand_x='0', hand_y='0')
        self.reject('unreported slip')

    def test_invalid_gravity(self):
        name = 'box_carry'
        i = self.reference[name]['event_frame']+1
        row = self.at(name, i)
        # A 5 mm/s change is far below the speed change over one 40 Hz step.
        # The displacement envelope still holds, but gravity no longer does.
        row['vz'] = str(float(row['vz']) - .005)
        self.reject('ballistic fall')

    def test_unchanged_friction(self):
        for row in self.rows:
            if row['trial'] == 'box_slip' and row['phase'] == 'slip':
                # Keep implied normal load intact to isolate the friction switch.
                row['limit_N'] = str(float(row['limit_N'])*.85/float(row['mu']))
                row['mu'] = '.85'
        self.reject('low-friction slip')

    def test_slip_only_in_labels(self):
        for row in self.rows:
            if row['trial'] == 'cylinder_slip':
                for axis in 'xyz':
                    row['hand_'+axis] = row['obj_'+axis]
        self.reject('slip trace mismatch')

    def test_lost_treated_as_release(self):
        self.at('lost', self.reference['lost']['event_frame']).update(released='1', dropped='0')
        self.reject('event type')

    def test_empty_hand_grip(self):
        self.at('empty', 40).update(grip='1', contacts='3')
        self.reject('unexpected empty-hand grip')

    def test_repeated_event(self):
        self.at('box_carry', 299)['released'] = '1'
        self.reject('expected one release')


if __name__ == '__main__':
    if len(sys.argv) != 2:
        sys.exit('python -B test_carry.py motion.csv')
    CarryReview.file = Path(sys.argv[1])
    unittest.main(argv=[sys.argv[0]], verbosity=2)
