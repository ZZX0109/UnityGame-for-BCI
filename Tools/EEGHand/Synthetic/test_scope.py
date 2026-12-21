import unittest
import numpy as np
from eeg_simulator import synthesize, _packet
from monitor import Scope


class ScopeTests(unittest.TestCase):
    def source(self,fault=None):
        return synthesize(6.,250,42,1.,50.,0.,0.,2.,3.,fault=fault,snr_db=10.)

    def feed(self,scope,data,i):
        a,b=i*25,(i+1)*25
        from eeg_simulator import CHANNELS_32
        scope.ingest(_packet('s',i,a,250,list(CHANNELS_32),data[0][a:b],data[1][a:b]),i*.1)

    def test_spectrum_and_loss(self):
        scope=Scope()
        data=self.source()
        for i in range(10):
            self.feed(scope,data,i)
        state,freq,amp,psd=scope.view
        self.assertEqual(state,'REST')
        self.assertEqual(freq[np.argmax(amp[:,0])],10)
        self.assertAlmostEqual(psd[:,0].sum(),scope.history[:,0].var(),delta=6)
        self.feed(scope,data,11)
        self.assertEqual(scope.state,'GAP')
        self.assertIsNone(scope.view)
        scope.expire(2.)
        self.assertEqual(scope.state,'DISCONNECTED')

    def test_duplicate_cannot_refill_entire_window_or_rewind(self):
        from eeg_simulator import CHANNELS_32
        x,v,*_=self.source()
        p=_packet('s',0,0,250,list(CHANNELS_32),x[:250],v[:250])
        scope=Scope()
        scope.ingest(p,1.)
        self.assertIsNotNone(scope.view)
        for change in ({},{'first_sample':250},{'sequence':1}):
            scope.ingest({**p,**change},1.1)
            self.assertEqual(scope.state,'REPLAY')
            self.assertIsNone(scope.view)
            self.assertEqual(scope.next,(1,250))
        scope.ingest({**p,'playback_id':'second'},2.)
        self.assertIsNotNone(scope.view)
        scope.ingest(p,2.1)
        self.assertEqual(scope.last,2.)
        scope.expire(2.55)
        self.assertEqual(scope.state,'DISCONNECTED')
        scope.ingest({**p,'playback_id':'second'},2.6)
        self.assertIsNone(scope.view)

    def test_restarting_same_file_creates_separate_playbacks(self):
        import json
        from pathlib import Path
        from tempfile import TemporaryDirectory
        from types import SimpleNamespace
        from unittest.mock import patch
        from eeg_simulator import stream_dataset, CHANNELS_32
        x,v,*_=self.source()
        with TemporaryDirectory() as tmp, patch('eeg_simulator.socket.socket') as factory:
            path=Path(tmp)/'signal.npz'
            np.savez(path,signal_uv=x[:50],valid=v[:50],sample_rate_hz=250,
                     channels=CHANNELS_32,session_id='same')
            args=SimpleNamespace(input=path,host='127.0.0.1',port=9100,chunk_samples=25,speed=0)
            stream_dataset(args)
            stream_dataset(args)
            packets=[json.loads(c.args[0]) for c in factory.return_value.sendto.call_args_list]
            self.assertEqual([p['sequence'] for p in packets],[0,1,0,1])
            self.assertEqual({p['session_id'] for p in packets},{'same'})
            ids=[p['playback_id'] for p in packets]
            self.assertEqual(ids[::2],ids[1::2])
            self.assertNotEqual(ids[0],ids[2])

    def test_time_reversal(self):
        scope=Scope()
        data=self.source()
        self.feed(scope,data,2)
        self.feed(scope,data,1)
        self.assertEqual(scope.state,'INVALID')
        self.assertEqual(scope.next,(3,75))

    def test_faults(self):
        for kind in ('flat','disconnect','clench','motion','cable'):
            scope=Scope()
            data=self.source(kind)
            observed=set()
            for i in range(45):
                self.feed(scope,data,i)
                observed.add(scope.state)
            self.assertTrue({'INVALID','FLAT'}&observed,kind)

    def test_rest_carry_is_distinct_from_a_new_activation(self):
        from gate_compare import rest_activity
        truth=np.array(['CLOSE','REST','REST','REST','REST','OPEN','REST'])
        pred=np.array(['CLOSE','CLOSE','CLOSE','REST','OPEN','OPEN','CLOSE'])
        self.assertEqual(rest_activity(truth,pred,50),
                         dict(rest_windows=5,active_in_rest=4,carry_in_events=1,
                              active_in_rest_s=.8,active_rest_fraction=.8))
        self.assertIsNone(rest_activity(truth[:1],pred[:1],50)['active_rest_fraction'])

    def test_rest_veto_never_reads_future_samples(self):
        from gate_compare import recent_mu, MOTOR
        x=np.zeros((250,32))
        x[:,MOTOR[0]]=8*np.sin(2*np.pi*10*np.arange(250)/250)
        ends=np.array([100,125,150])
        self.assertTrue(np.allclose(recent_mu(x,ends),8))
        x[150:]=np.nan
        self.assertTrue(np.allclose(recent_mu(x,ends),8))
        with self.assertRaises(ValueError):
            recent_mu(x,np.array([99]))

    def test_interrupted_labels_are_not_calibration_data(self):
        from gate_compare import pure_windows
        labels=np.array(['OPEN','REST','OPEN','OPEN','OPEN'])
        np.testing.assert_array_equal(pure_windows(labels,np.array([3,4,5]),3),[False,False,True])

    def test_opposite_direction_carried_or_started(self):
        from gate_compare import direction_errors
        truth=np.array(['OPEN','CLOSE','CLOSE','CLOSE','CLOSE','OPEN'])
        result=np.array(['OPEN','OPEN','REJECT','OPEN','CLOSE','CLOSE'])
        rows=direction_errors(truth,result)
        self.assertEqual(rows['CLOSE'],dict(windows=4,correct=1,wrong=2,wrong_entries=1,carry_in=1,rejected=1))
        self.assertEqual(rows['OPEN']['carry_in'],1)
        self.assertEqual(rows['OPEN']['wrong_entries'],0)

    def test_trailing_feature_is_causal_and_cannot_mask_invalid_samples(self):
        from gate_compare import features
        x=np.random.default_rng(6).normal(size=(750,32))*4
        valid=np.ones(len(x),bool)
        ends,ok,original=features(x,valid,375,50)
        _,mask,expanded=features(x,valid,375,50,trailing=True)
        np.testing.assert_array_equal(mask,ok)
        np.testing.assert_array_equal(expanded[:,:-1],original)
        x[ends[1]:]=np.nan
        _,mask,changed=features(x,valid,375,50,trailing=True)
        np.testing.assert_allclose(expanded[:2],changed[:2])
        self.assertFalse(mask[2:].any())

    def test_rest_peak_excludes_movement_and_bad_blocks(self):
        from gate_compare import rest_peak,FS,MOTOR
        x=np.zeros((3*FS,32))
        x[:,MOTOR[0]]=np.concatenate([a*np.sin(2*np.pi*f*np.arange(FS)/FS)
                                     for a,f in [(50,8),(7,11),(60,12)]])
        valid=np.ones(len(x),bool)
        valid[-1]=False
        y=np.repeat(['CLOSE','REST','REST'],FS)
        self.assertEqual(rest_peak((x,valid,y)),11)
        valid[FS]=False
        with self.assertRaises(ValueError): rest_peak((x,valid,y))
        with self.assertRaises(ValueError): rest_peak((x*0,np.ones_like(valid),y))

    def test_gate_thresholds_use_calibration_frequency(self):
        from gate_compare import calibrated_gate,stream,rest_peak
        reference=stream(81,mu_hz=9.)
        self.assertEqual(rest_peak(reference),9.)
        tuned=calibrated_gate(reference,9.)
        fixed=calibrated_gate(reference,10.)
        self.assertEqual(fixed['gate_hz'],10.)
        self.assertNotEqual(tuned['entry_bounds'],fixed['entry_bounds'])
        self.assertEqual(tuned['rest_uv'],tuned['entry_bounds']['OPEN'][1])
        with self.assertRaises(ValueError):
            calibrated_gate((reference[0],np.zeros_like(reference[1]),reference[2]),9.)

    def test_event_onset_carry_and_miss(self):
        from gate_compare import event_outcomes
        labels=np.repeat(['REST','OPEN','CLOSE','OPEN'],6)
        ends=np.arange(2,25,2)
        out=np.array(['REST','REST','REST','CLOSE','REJECT','OPEN',
                      'OPEN','REJECT','REJECT','REJECT','OPEN','OPEN'])
        a,b,c=event_outcomes(labels,ends,out)
        self.assertTrue(a['wrong_first'])
        self.assertEqual((a['latency_ms'],a['correct_entries']),(24.,1))
        self.assertEqual((b['first'],b['missed'],b['rejected'],b['latency_ms']),(None,True,2,None))
        self.assertEqual((c['first'],c['latency_ms']),('OPEN',16.))
        self.assertEqual(event_outcomes(labels,np.array([6,12,18,24]),
            np.array(['OPEN']*4))[0]['correct_entries'],0)

    def test_invalid(self):
        s=Scope()
        s.ingest({'schema':None},0)
        self.assertEqual(s.state,'INVALID')
        with self.assertRaises(ValueError):
            self.source('missing')
