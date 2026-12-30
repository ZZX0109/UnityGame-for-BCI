"""Synthetic exchange controls, including stale, wrong-side and prematurely opened trials."""
import unittest

if __package__:
    from .verify_exchange import validate
else:
    from verify_exchange import validate


class ExchangeIndexTest(unittest.TestCase):
    def setUp(self):
        self.summary = dict(object_id=406, giver=0, acquire=1, transfer=4, release=6,
                            continuous_exchange=True, overlap_steps=2, post_release=None)
        self.pads = {}
        for step in range(1, 7):
            for hand in (0, 1):
                self.pads[406, step, hand] = dict(epoch=8, revision=step, valid=True, mask=3,
                                                   refusal='', held=hand == int(step >= 4) and step < 6)
        self.rows = []
        for seq, phase in enumerate(('start', 'hold', 'hold', 'cancel', 'start', 'hold', 'release'), 1):
            left = seq <= 4
            step = seq if left else seq-1
            self.rows.append(dict(
                seq=seq, source='A', input='SyntheticDesktop', version='1.0', kind='grasp',
                clock='UnityRealtime', frameId='world-m', sourceUnit='s', sourceTime=step/50,
                receivedTime=step/50, runId='run', session='session', epoch=1, sourceEpoch=8,
                sourceSeq=3 if phase == 'cancel' else step, physicsStep=step, objectId=406,
                phase=phase, hand='left' if left else 'right', holdId='first' if left else 'second',
                reason='binding_changed' if phase == 'cancel' else '', tracked=True,
                explicitOpen=phase == 'release', supported=phase in ('hold', 'start'), supportMask=3))
        self.endings = {(406, 1, 8, 6)}

    def run_check(self):
        return validate(self.summary, self.rows, self.pads, self.endings)

    def test_continuous(self):
        self.assertEqual(self.run_check()['transfer'], 4)

    def test_open_request_preserves_owned_hold_until_reset_or_release(self):
        self.rows[2]['explicitOpen'] = True
        self.rows[5]['explicitOpen'] = True
        self.assertEqual(self.run_check()['release'], 6)
        self.rows[5]['tracked'] = False
        with self.assertRaisesRegex(ValueError, 'untracked'):
            self.run_check()

    def test_no_raw_release(self):
        self.endings.clear()
        with self.assertRaisesRegex(ValueError, 'explicit release'):
            self.run_check()

    def test_no_overlapping_hold(self):
        self.summary['continuous_exchange'] = False
        with self.assertRaisesRegex(ValueError, 'raw ownership'):
            self.run_check()

    def test_wrong_event_or_origin(self):
        for i, field, bad in [(1, 'sourceSeq', 1), (2, 'session', 'other'), (2, 'epoch', 9),
                              (3, 'sourceSeq', 1), (3, 'explicitOpen', True), (4, 'hand', 'left'),
                              (4, 'holdId', 'first'), (4, 'physicsStep', 5), (4, 'supportMask', 1),
                              (5, 'holdId', 'first'), (5, 'receivedTime', 0), (5, 'seq', 5),
                              (6, 'tracked', False), (6, 'explicitOpen', False)]:
            with self.subTest(field=field, row=i):
                before = self.rows[i][field]
                self.rows[i][field] = bad
                with self.assertRaises(ValueError):
                    self.run_check()
                self.rows[i][field] = before

    def test_broken_contact_window(self):
        for field, bad in [('valid', False), ('mask', 1), ('epoch', 9), ('revision', 1),
                           ('refusal', 'tracking_lost')]:
            with self.subTest(field=field):
                pad = self.pads[406, 3, 1]
                before, pad[field] = pad[field], bad
                with self.assertRaises(ValueError):
                    self.run_check()
                pad[field] = before

    def test_duplicate_open(self):
        self.rows.append(self.rows[-1].copy())
        with self.assertRaisesRegex(ValueError, 'row count'):
            self.run_check()


if __name__ == '__main__':
    unittest.main()
