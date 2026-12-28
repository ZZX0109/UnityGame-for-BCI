import csv
import json
import tempfile
import unittest
from pathlib import Path

from feedback import audit
from hand_sync_feedback import analyze, check_zones, fixture, model_contract, run


class HandSyncFeedbackTests(unittest.TestCase):
    def test_backward_compatibility_and_untrusted_feedback(self):
        frames=[dict(kind="FIXTURE",seq=i,device="glove",target_t=i*.025,rx=i*.025+.010,
                     unit="bend01",target=[.5]*5,measured=[v]*5,clock="sim_tick_25ms",
                     target_clock="sim_tick_25ms") for i,v in enumerate([.3,.4,.5])]
        self.assertAlmostEqual(audit(frames,'glove','FIXTURE')['mae_per_channel'][0],.1)
        for key,value in [('is_rx',False),('independent',False),('target_clock','other'),
                          ('kind','CANDIDATE'),('kind','MEASURED')]:
            rows=[dict(row,**{key:value}) for row in frames]
            result=audit(rows,'glove',rows[0]['kind'])
            self.assertFalse(result['complete_comparison'])
            self.assertNotIn('p95_absolute',result)
            self.assertNotIn('p95_pair_age_ms',result)
            self.assertNotIn('mae_per_channel',result)
        frames[-1].update(clock='new_epoch',target_clock='new_epoch')
        self.assertIn([3,'mixed feedback clocks'],audit(frames,'glove','FIXTURE')['faults'])

    def test_one_bad_observation_suppresses_partial_score(self):
        for fault in ('packet_loss','duplicate','stale','split_clock','echo_only','ack_only','estimate_only'):
            with self.subTest(fault=fault):
                result=analyze(fixture('rh5',fault,'test'))
                self.assertFalse(result['complete_comparison'])
                self.assertNotIn('mae_per_channel',result)
                self.assertNotIn('observed_changes',result)
                self.assertEqual(result['ack_only'],8)
                self.assertFalse(result['hardware_authorized'])

    def test_zone_and_hand(self):
        frames=fixture('rh5','normal','test')
        zones=frames[0]['zones']
        check_zones(zones)
        self.assertIsNone(zones[-1]['level01'])
        for case in ('zone_order','zone_validity','wrong_hand'):
            with self.assertRaises(ValueError):
                analyze(fixture('rh5',case,'test'))
        for patch in [dict(valid=0),dict(level01=float('nan')),dict(level01=None)]:
            with self.assertRaises(ValueError):
                check_zones([dict(zones[0],**patch),*zones[1:]])
        frames[-1]['measured']=[0]*13
        with self.assertRaises(ValueError): analyze(frames)

    def test_model_limit_is_not_hardware_calibration(self):
        mapping=model_contract()
        self.assertIsNone(mapping['conversion'])
        self.assertIsNone(mapping['hardware_zone_order'])
        self.assertEqual(len(mapping['channels']),13)
        self.assertEqual(mapping['channels'][0]['table40_candidate_deg'],[90.,165.])
        self.assertEqual(mapping['channels'][0]['model_rad'][0],0.)
        self.assertEqual(mapping['channels'][0]['name'],'right_pinky_mcp_joint')

    def test_replay_and_exports(self):
        with tempfile.TemporaryDirectory() as output:
            folder=Path(output)
            result=run(folder,'test')
            self.assertEqual((result['passed'],result['total']),(26,26))
            self.assertIsNone(result['hardware_accuracy'])
            self.assertIsNone(result['end_to_end_latency_ms'])
            rows=[json.loads(line) for line in (folder/'replay.ndjson').read_text().splitlines()]
            self.assertEqual(len(rows),26*8)
            self.assertTrue(all(r['measured'] is None and r['pressure'] is None for r in rows))
            with (folder/'channels.csv').open() as f:
                curves=list(csv.DictReader(f))
            self.assertEqual(len(curves),8*(14*13+12*5))
            self.assertFalse(any(r['measured'] for r in curves))
            self.assertTrue(all(not r['fixture_readback'] for r in curves if r['trial']=='fault-echo_only'))
            saved=json.loads((folder/'summary.json').read_bytes())
            normal=[r for r in rows if r['device']=='glove' and r['trial']=='fault-normal']
            actual=next(c for c in saved['cases'] if c['trial']=='fault-normal' and c['device']=='glove')
            self.assertEqual(actual['audit'],analyze(normal))
