"""Mutation tests. Run against a fresh, synthetic Unity Compare export only.
python Tools/InspireG2/test_strict.py <results>/ab.csv <URDF>
"""
import csv
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest

from analyze import assess, GATES
from audit_cases import reproduce

HERE = Path(__file__).resolve().parent


class AnalyzerReview(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.rows = [row.copy() for row in self.fixture]
        self.names = [k for k in self.rows[0] if k.startswith('right_')]

    def write(self):
        with (self.root/'ab.csv').open('w', newline='', encoding='utf8') as f:
            writer = csv.DictWriter(f, fieldnames=list(self.rows[0]))
            writer.writeheader()
            writer.writerows(self.rows)

    def reject(self, expected):
        self.write()
        audit = assess(self.root, self.urdf, strict=True)
        self.assertEqual(audit['status'], 'FAIL')
        self.assertIn(expected, audit['rules'])

    def test_synthetic_compare_passes(self):
        self.write()
        result = assess(self.root, self.urdf, strict=True)
        self.assertEqual(result['status'], 'PASS', result['rules'])
        b = result['summary'][1]
        self.assertEqual(b['actual_B'], GATES['expected_B'])
        self.assertEqual(b['middle_actual_B_n'], 263)
        self.assertEqual(b['outside_domain'], 60)
        self.assertEqual(b['invalid'], 40)
        self.assertEqual(b['fallback'], 0)

    def test_all_zero_request_B_never_ran(self):
        d = self.root/'never_B'
        reproduce(self.project, self.urdf, d)
        cmd = [sys.executable, '-B', str(HERE/'analyze.py'), str(d), str(self.urdf)]
        report = subprocess.run(cmd, capture_output=True, text=True)
        self.assertEqual(report.returncode, 0, report.stderr)
        self.assertIn("REPORT_ONLY", report.stdout)
        strict = subprocess.run(cmd+['--strict'], capture_output=True, text=True)
        self.assertEqual(strict.returncode, 2, strict.stderr)
        data = json.loads((d/'audit.json').read_text())
        b = data['summary'][1]
        self.assertEqual(b['actual_B'], 0)
        self.assertEqual(b['middle_actual_B_n'], 0)
        self.assertIsNone(b['middle_actual_B_mae_mm'])
        self.assertAlmostEqual(b['middle_mae_mm'], 129.88292, places=4)
        self.assertIn('coverage', data['rules'])
        self.assertIn('plateau_step_mm', data['rules'])

    def test_pair_digest_mismatch(self):
        self.rows[1]['input_hash'] = hashlib.sha256(b'wrong').hexdigest()
        self.reject('input_mismatch')

    def test_duplicate_frame(self):
        self.rows[3]['frame'] = self.rows[2]['frame']
        self.reject('frame_order_or_duplicate')

    def test_misordered(self):
        self.rows[75], self.rows[76] = self.rows[76], self.rows[75]
        self.reject('frame_order_or_duplicate')

    def test_missing_segment(self):
        del self.rows[500:560]
        self.reject('missing_frame')

    def test_disallow_mixed_human_rows(self):
        self.rows[0]['source'] = 'OPENXR_RIGHT'
        self.reject('file_or_format')
        self.assertEqual(json.loads((self.root/'audit.json').read_text())['summary'], [])

    def test_invalid_everywhere(self):
        for row in self.rows:
            row.update(gap='-1', mode='', status='tracking_lost')
            row.update(dict.fromkeys(self.names, ''))
        self.reject('no_valid_frames')

    def test_fallback(self):
        r = next(r for r in self.rows if r['mode'] == 'B')
        r.update(mode='A', status='A fallback: numerical/limits')
        self.reject('numerical_fallback')

    def test_refuse_nonfinite(self):
        self.rows[5][self.names[0]] = 'NaN'
        self.reject('non_finite_or_negative_time')

    def test_match_physical_gap(self):
        self.rows[0]['gap'] = '.2'
        self.reject('fk_mismatch_mm')

    def test_plateau_moved(self):
        other = next(row for row in self.rows if row['mode']=='B' and row['frame']=='510')
        changed = next(row for row in self.rows if row['mode']=='B' and row['frame']=='580')
        for key in ['gap', *self.names]:
            changed[key] = other[key]
        self.reject('jitter_mm')


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit(__doc__)
    AnalyzerReview.urdf = Path(sys.argv[2]).resolve()
    AnalyzerReview.project = HERE.parents[1]
    with Path(sys.argv[1]).open(encoding='utf-8-sig', newline='') as f:
        AnalyzerReview.fixture = list(csv.DictReader(f))
    unittest.main(argv=[sys.argv[0]], verbosity=2)
