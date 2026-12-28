"""Synthetic file records and inert CAN-like byte arrays only."""
import struct
from types import SimpleNamespace
import unittest

from feedback import LIMITS, audit, parse_rh5


def glove():
    return [dict(device='glove', kind='FIXTURE', unit='bend01', seq=i, rx=t,
                 target_t=t-.02, target=[.5]*5, measured=[.45]*5)
            for i, t in enumerate((.06,.11,.16))]


class FeedbackTests(unittest.TestCase):
    def test_hold_and_ages(self):
        rows=glove()
        rows[2]['target_t']=rows[1]['target_t']
        rows.insert(1,dict(kind='ACK',seq=1))
        a=audit(rows,'glove','FIXTURE')
        self.assertTrue(a['complete_comparison'])
        self.assertFalse(a['hardware_authorized'])
        self.assertEqual((a['ack_only'],a['paired']),(1,3))
        self.assertAlmostEqual(a['observed_hz'],20)
        self.assertAlmostEqual(a['p95_absolute'],.05)
        self.assertAlmostEqual(a['p95_pair_age_ms'],65)

    def test_disordered_reference(self):
        for time in (.08,.09,.161,.001):
            with self.subTest(time=time):
                rows=glove()
                rows[-1].update(target_t=time,target=[.8]*5)
                a=audit(rows,'glove','FIXTURE')
                self.assertFalse(a['complete_comparison'])
                self.assertEqual(a['paired'],2)
                self.assertEqual(a['faults'][0][0],3)

    def test_ack_fault_cannot_be_ignored(self):
        rows=glove()+[dict(kind='ACK',fault=True)]
        self.assertFalse(audit(rows,'glove','FIXTURE')['stream_consistent'])
        self.assertFalse(audit([dict(kind='ACK')],'glove','FIXTURE')['stream_consistent'])

    def test_inclusive_timeout(self):
        rows=glove()
        rows[-1].update(target_t=.11,rx=.26)
        self.assertTrue(audit(rows,'glove','FIXTURE')['stream_consistent'])
        rows[-1]['rx']+=.000001
        self.assertFalse(audit(rows,'glove','FIXTURE')['stream_consistent'])

    def test_last_feedback_timeout_including_ack_only_tail(self):
        rows=glove()
        self.assertTrue(audit(rows,'glove','FIXTURE',end_rx=.31)['stream_consistent'])
        for events,end in ((rows,.310001),(rows+[dict(kind='ACK',rx=1)],None)):
            a=audit(events,'glove','FIXTURE',end_rx=end)
            self.assertEqual((a['frames'],a['paired']),(3,3))
            self.assertFalse(a['complete_comparison'])
            self.assertEqual(a['faults'],[[0,'timeout after last feedback']])
            self.assertGreater(a['observed_tail_ms'],150)

    def test_invalid_capture_clock(self):
        for t in (-1,False,float('nan')):
            with self.assertRaises(ValueError):
                audit(glove(),'glove','FIXTURE',end_rx=t)
        rows=glove()+[dict(kind='ACK',rx=.18)]
        self.assertFalse(audit(rows,'glove','FIXTURE',end_rx=.17)['stream_consistent'])
        rows.insert(1,dict(kind='ACK',rx=.19))
        self.assertFalse(audit(rows,'glove','FIXTURE')['stream_consistent'])

    def test_reject_malformed_feedback(self):
        for change in (dict(seq=1),dict(seq=5),dict(rx=.11),dict(kind='FAULT'),
                       dict(measured=[.2]*4),dict(measured=[1.1]*5),
                       dict(measured=[float('nan')]*5),dict(unit='deg')):
            rows=glove()
            rows[-1].update(change)
            self.assertFalse(audit(rows,'glove','FIXTURE')['stream_consistent'],change)
        self.assertFalse(audit(glove(),'glove','MEASURED')['stream_consistent'])

    def test_no_fabricated_pairs(self):
        rows=glove()
        for r in rows:
            del r['target'],r['target_t']
        a=audit(rows,'glove','FIXTURE')
        self.assertTrue(a['stream_consistent'])
        self.assertFalse(a['complete_comparison'])
        self.assertNotIn('p95_absolute',a)
        rows[0]['target_t']=0
        self.assertFalse(audit(rows,'glove','FIXTURE')['stream_consistent'])

    def test_plateau_is_channel_local_and_ack_cannot_extend_it(self):
        rows=glove()
        for i in (1,2):
            rows[i]['target'][1]=.5+i*.1
            rows[i]['target'][3]=.9
            rows[i]['measured'][3]=.9
        rows.append(dict(kind='ACK',rx=.22))
        r=audit(rows,'glove','FIXTURE')
        self.assertTrue(r['stream_consistent'])
        self.assertEqual(r['longest_flat_after_change'],
            [None,dict(first_seq=1,last_seq=2,span_ms=50,target_changes=2),None,None,None])
        rows[2]['measured'][1]=.7
        self.assertEqual(audit(rows,'glove','FIXTURE')['longest_flat_after_change'][1]['span_ms'],0)
        rows[2]['seq']=3
        self.assertNotIn('longest_flat_after_change',audit(rows,'glove','FIXTURE'))

    def test_plateau_starts_at_target_change_not_start_of_hold(self):
        rows=glove()
        rows[2]['target'][0]=.8
        result=audit(rows,'glove','FIXTURE')
        self.assertEqual(result['longest_flat_after_change'][0],
                         dict(first_seq=2,last_seq=2,span_ms=0,target_changes=1))

    def test_bounded_jitter_does_not_mask_drift_and_restarts(self):
        rows=glove()
        for i,y in enumerate([.50,.51,.52,.53,.52,.51]):
            if i>=3: rows.append(dict(rows[0],seq=i,rx=.06+.05*i,target_t=.04+.05*i))
            rows[i].update(measured=[y]*5,target=[.2+.1*i]*5)
        rows.append(dict(kind='ACK',rx=.35))
        r=audit(rows,'glove','FIXTURE',resolution=.021)
        self.assertEqual(r['longest_flat_after_change'],[None]*5)
        self.assertEqual(r['longest_bounded_after_change'][1],
            dict(first_seq=2,last_seq=5,span_ms=150,target_changes=4))
        self.assertTrue(audit(rows,'glove','FIXTURE',resolution=.021,end_rx=.46)['stream_consistent'])
        self.assertNotIn('longest_bounded_after_change',
            audit(rows,'glove','FIXTURE',resolution=.021,end_rx=.460001))
        for bad in (True,-.01,float('nan'),float('inf')):
            with self.assertRaises(ValueError):
                audit(rows,'glove','FIXTURE',resolution=bad)

    def test_hold_does_not_hide_changed_channel(self):
        rows=glove()
        for row in rows: row['measured']=[.5]*5
        for row in rows[1:]: row['target'][3]=.9
        rows[2]['measured'][3]=.9
        r=audit(rows,'glove','FIXTURE')
        self.assertEqual(r['changed_target_samples'],[0,0,0,1,0])
        self.assertEqual(r['changed_target_mae'],[None,None,None,.4,None])
        self.assertAlmostEqual(r['mae_per_channel'][3],.4/3)
        del rows[1]['target'],rows[1]['target_t']
        self.assertNotIn('changed_target_mae',audit(rows,'glove','FIXTURE'))

    def test_unidentified_measurements_are_not_a_hand_comparison(self):
        v=[lo/10 for lo,_ in LIMITS]
        # Malformed fixture deliberately self-declares MEASURED.
        rows=[dict(kind='MEASURED',device='rh5',seq=i,rx=i*.05,
                   target_t=i*.05,target=v,measured=v,unit='deg') for i in range(2)]
        a=audit(rows,'rh5','MEASURED')
        self.assertFalse(a['complete_comparison'])
        self.assertIn([1,'unidentified RH5 measurement'],a['faults'])
        self.assertNotIn('changed_target_samples',a)

    def test_transmit_echo_is_not_feedback(self):
        data=struct.pack('<13h',*(lo for lo,_ in LIMITS))
        m=SimpleNamespace(is_fd=True,is_extended_id=True,is_error_frame=False,is_remote_frame=False,
                          is_rx=False,arbitration_id=(26<<20)|(1136<<8)|1,data=data,dlc=26)
        self.assertIsNone(parse_rh5(m,1))
        m.is_rx=True
        self.assertEqual(len(parse_rh5(m,1)),13)

    def test_observed_response_preserves_wrong_direction_and_censoring(self):
        rows=glove()
        for i,row in enumerate(rows):
            row['target']=[.5,.5,.5,.5,.5] if i==0 else [.8,.1,.8,.1,.51]
            row['measured']=[.45,.45,.45,.45,.45] if i==0 else [.45,.48,.45,.45,.45]
        rows[2]['measured'][:2]=[.55,.12]
        rows[2]['target'][2]=.3
        rows.append(dict(kind='ACK',rx=.19))
        r=audit(rows,'glove','FIXTURE',resolution=.02)
        obs=r['observed_changes']
        self.assertEqual(obs[0][0]['status'],'same_direction')
        self.assertAlmostEqual(obs[0][0]['elapsed_ms'],70)
        self.assertEqual(obs[1][0]['status'],'opposite_direction')
        self.assertEqual([x['status'] for x in obs[2]],['superseded','end_of_record'])
        self.assertEqual(obs[3][0]['status'],'end_of_record')
        self.assertIsNone(obs[3][0]['elapsed_ms'])
        self.assertEqual(obs[4],[])
        self.assertNotIn('observed_changes',audit(rows,'glove','FIXTURE',resolution=.02,end_rx=.4))

    def test_first_direction_is_not_tracking_quality(self):
        rows=glove()
        # At a reversal the readback may still lag both targets.
        rows[0].update(target=[.8]*5,measured=[.1]*5)
        rows[1].update(target=[.6]*5,measured=[.3,.95,.4,.9,.6])
        rows[2].update(target=[.6]*5)
        rows[0]['measured'][1]=.5
        rows[0]['measured'][2]=.8
        observations=audit(rows,'glove','FIXTURE',resolution=.01)['observed_changes']
        self.assertEqual(observations[0][0]['status'],'opposite_direction')
        self.assertEqual(observations[0][0]['distance_change'],'closer')
        self.assertEqual(observations[1][0]['distance_change'],'farther')
        self.assertTrue(observations[1][0]['crossed_target'])
        self.assertEqual(observations[2][0]['distance_change'],'within_resolution')
        self.assertTrue(observations[2][0]['crossed_target'])
        self.assertFalse(observations[4][0]['crossed_target'])
        self.assertAlmostEqual(observations[4][0]['remaining_error'],0)

    def test_late_reference_cannot_relabel_an_existing_observation(self):
        rows=glove()
        rows[1].update(target_t=rows[0]['rx'],target=[.8]*5,measured=[.8]*5)
        rows[2].update(target_t=rows[0]['rx'],target=[.8]*5,measured=[.8]*5)
        result=audit(rows,'glove','FIXTURE',resolution=0)
        self.assertTrue(result['complete_comparison'])
        self.assertEqual(result['observed_changes'][0],
            [dict(first_seq=1,response_seq=None,elapsed_ms=None,status='no_prior_sample')])
        self.assertNotIn('observed_changes',audit(rows,'glove','FIXTURE'))

    def test_rh5_isolation(self):
        data=struct.pack('<13h',*(lo for lo,_ in LIMITS))
        m=SimpleNamespace(is_fd=True,is_extended_id=True,is_error_frame=False,is_remote_frame=False,
                          arbitration_id=(26<<20)|(1136<<8)|1,data=data,dlc=26)
        vec=parse_rh5(m,1)
        self.assertEqual((len(vec),vec[3],vec[12]),(13,-15,150))
        self.assertIsNone(parse_rh5(m,2))
        m.data+=bytes(6)
        m.dlc=32
        self.assertEqual(parse_rh5(m,1),vec)
        m.data=bytes(32)
        with self.assertRaises(ValueError):
            parse_rh5(m,1)
        rows=[dict(device='rh5',kind='CANDIDATE',unit='deg',hand_id=1,seq=i,rx=i*.05,
                   measured=vec,target_t=i*.05,target=vec) for i in range(2)]
        a=audit(rows,'rh5','CANDIDATE')
        self.assertTrue(a['stream_consistent'])
        self.assertFalse(a['complete_comparison'])
        self.assertFalse(a['hardware_authorized'])
        for hand in (2,0,None,True):
            rows[-1]['hand_id']=hand
            self.assertFalse(audit(rows,'rh5','CANDIDATE')['stream_consistent'])
