"""Fault-injection tests for the R4 audit. Supply a fresh Unity dexterity.csv."""
import argparse
import csv
import io
import json
import math
from pathlib import Path
import subprocess
import sys
import unittest

from check_dexterity import MODEL, Pads, audit


class DexterityReview(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.raw = cls.file.read_bytes()
        cls.pads = Pads(cls.model) if cls.model else None
        result = audit(cls.raw, cls.pads)
        if result['status'] != 'PASS':
            raise ValueError(result['errors'])

    def setUp(self):
        self.rows = list(csv.DictReader(io.StringIO(self.raw.decode('utf-8-sig'))))

    def trial(self, name):
        return [r for r in self.rows if r['trial'] == name]

    def check(self):
        stream = io.StringIO(newline='')
        writer = csv.DictWriter(stream, fieldnames=list(self.rows[0]))
        writer.writeheader()
        writer.writerows(self.rows)
        return audit(stream.getvalue().encode('utf-8'), self.pads)

    def reject(self, rule=''):
        result = self.check()
        self.assertEqual(result['status'], 'FAIL')
        self.assertIn(rule, ' '.join(result['errors']))

    def test_original_cli_optimized(self):
        cmd = [sys.executable, '-B', '-O', str(Path(__file__).with_name('check_dexterity.py')), str(self.file)]
        if self.model:
            cmd.extend(['--model', str(self.model)])
        run = subprocess.run(cmd, capture_output=True, check=True)
        self.assertEqual(json.loads(run.stdout)['status'], 'PASS')

    def test_whole_quaternion_sign_equivalence(self):
        for r in self.rows[::2]:
            for k in ['qx', 'qy', 'qz', 'qw', 'wrw']:
                r[k] = str(-float(r[k]))
        self.assertEqual(self.check()['status'], 'PASS')

    def test_missing_box(self):
        self.rows = [r for r in self.rows if r['trial'] != 'box']
        self.reject('expected 160 frames')

    def test_duplicate_time(self):
        self.trial('shift')[53]['time'] = '1.3'
        self.reject('sequence')

    def test_nonfinite(self):
        self.trial('turn')[64]['vy'] = 'nan'
        self.reject('nonfinite')

    def test_stationary_wrist_translation(self):
        self.trial('shift')[56]['wy'] = '.001'
        self.reject('moving wrist')

    def test_stationary_wrist_rotation(self):
        self.trial('turn')[56].update(wrz=str(math.sin(.1)), wrw=str(math.cos(.1)))
        self.reject('moving wrist')

    def test_invalid_ball_orientation(self):
        self.trial('turn')[56].update(qx='0', qy='0', qz='0', qw='0')
        self.reject('quaternion norm')

    def test_unmatched_start(self):
        self.trial('turn')[30].update(j3='.15')
        self.reject('unequal starting states')

    def test_teleport(self):
        self.trial('shift')[73].update(px='.5')
        self.reject('translation integration')

    def test_fake_spin(self):
        for r in self.trial('turn')[64:66]:
            r.update(oz='12')
        self.reject('rotation integration')

    def test_unsupported_load(self):
        self.trial('turn')[50].update(iz='0')
        self.reject('linear momentum')

    def test_nonphysical_torque(self):
        self.trial('shift')[50].update(tx='.001')
        self.reject('angular momentum')

    def test_spurious_support(self):
        self.trial('shift')[50].update(ground='1')
        self.reject('table-assisted')

    def test_no_fingers(self):
        self.trial('shift')[60].update(mask='0')
        self.reject('impulse without fingers')

    def test_missing_middle_contact(self):
        for r in self.trial('turn')[40:]:
            r['mask'] = '3'
        self.reject('insufficient finger contact')

    def test_frozen_joints(self):
        shift = self.trial('shift')
        for r in shift[40:]:
            for j in range(13):
                r['j'+str(j)] = shift[39]['j'+str(j)]
        self.reject('insufficient finger motion')

    def test_opposite_translation(self):
        rows = self.trial('shift')
        start = float(rows[39]['py'])
        for r in rows[40:]:
            r['py'] = str(2*start-float(r['py']))
            for k in ('vy', 'iy'):
                r[k] = str(-float(r[k]))
        self.reject('translation along +Y')

    def test_opposite_turn(self):
        for r in self.trial('turn')[40:]:
            for k in ('qx', 'qz', 'ox', 'oz', 'tx', 'tz'):
                r[k] = str(-float(r[k]))
        self.reject('rotation about +Z')

    def test_invalid_joint(self):
        self.trial('turn')[50].update(j8='2')
        self.reject('joint limits')

    def test_unreachable_contact(self):
        if not self.pads:
            self.skipTest('requires --model G2Model.json')
        self.trial('turn')[58].update(j4='0')
        self.reject('pad FK/contact mismatch')

    def test_relabelled_hold(self):
        for r, s in zip(self.trial('shift'), self.trial('still')):
            r.update(s, trial='shift')
        self.reject('insufficient finger motion')

    def test_slide_instead_of_roll(self):
        for r in self.trial('roll'):
            r.update(qx='0', qy='0', qz='0', qw='1', ox='0', oy='0', oz='0')
        self.reject('no sustained rolling')

    def test_impossible_deck_correction(self):
        rows=self.trial('open')
        grounded=[r for r in rows if r['ground']=='1' and r['wall']=='0' and r['mask']=='0']
        grounded[3]['pz']=str(float(grounded[3]['pz'])-.006)
        self.reject('deck integration')

    def test_airborne_roll(self):
        for r in self.trial('drum'):
            r.update(ground='0')
        self.reject('no sustained rolling')

    def test_no_wall(self):
        for r in self.trial('impact'):
            r.update(wall='0')
        self.reject('missing ball or wall')

    def test_unresponsive_peer(self):
        for r in self.trial('impact'):
            r.update(bx='0', by='0', bz='0')
        self.reject('no transfer')

    def test_remote_peer(self):
        for r in self.trial('impact'):
            r['by'] = str(float(r['by'])-.04)
        self.reject('invalid ball contact')

    def test_fake_wall(self):
        self.trial('impact')[18].update(wall='1')
        self.reject('invalid rail location')

    def test_hovering_box(self):
        for r in self.trial('box'):
            r['pz'] = str(float(r['pz'])+.003)
        self.reject('box support height')

    def test_deep_overlap(self):
        self.trial('box')[111].update(pen='.015')
        self.reject('penetration')

    def test_unsettled_box(self):
        self.trial('box')[-1].update(ground='0')
        self.reject('did not settle')


if __name__ == '__main__':
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('csv', type=Path)
    parser.add_argument('--model', type=Path, default=MODEL if MODEL.is_file() else None)
    args = parser.parse_args()
    DexterityReview.file = args.csv
    DexterityReview.model = args.model
    unittest.main(argv=[sys.argv[0]], verbosity=2)
