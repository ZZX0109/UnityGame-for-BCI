import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
import numpy as np
from r2_moving import alignment, objects, sample_at, motion, tapped_features, movement_metrics, compare


class MovingTests(unittest.TestCase):
    def test_actual_observations_survive_dropouts(self):
        t=np.array([0.,.25,.35,.45,.550001])
        v=np.arange(len(t),dtype=float)[:,None]
        np.testing.assert_array_equal(sample_at(t,v,t),v)
        q=np.array([-.01,.2,.4,.5,.56])
        np.testing.assert_allclose(sample_at(t,v,q).ravel(),[np.nan,np.nan,2.5,np.nan,np.nan])
        for bad in (t[::-1],np.array([0.,0.,.1,.15,.2]),t*np.nan):
            with self.assertRaisesRegex(ValueError,'invalid motion'):
                sample_at(bad,v,q)

    def test_no_future_data_or_negative_indices(self):
        x=np.arange(200.)[None,:]
        q=np.array([1.])
        out=tapped_features(x,q,100)
        np.testing.assert_array_equal(out,[[99,89,79,59]])
        x[:,100:]=999
        np.testing.assert_array_equal(out,tapped_features(x,q,100))
        with self.assertRaises(ValueError): tapped_features(x,np.array([.2]),100)

    def test_delay_never_crosses_missing_samples_or_trials(self):
        t=np.r_[np.arange(60)*.05,10+np.arange(60)*.05]
        y=np.random.default_rng(3).normal(size=(120,1))
        pred=np.roll(y,2,axis=0)
        scores=movement_metrics(y,pred,t)
        self.assertEqual(scores['lag_scan'][0]['lag_ms'],100)
        self.assertEqual(scores['adjacent_pairs'],118)
        self.assertIsNone(movement_metrics(y,np.ones_like(y),t)['lag_scan'][0])
        with self.assertRaises(ValueError): movement_metrics(y,pred,t[::-1])

    def test_failed_optimizer_never_reaches_holdout(self):
        from unittest.mock import patch
        from sklearn.exceptions import ConvergenceWarning
        times=np.arange(0,85,.05)
        marks=np.tile(2.+np.arange(8)*10,(17,1)).T
        # A deliberately invalid holdout would raise an indexing error if
        # accessed before model selection finishes.
        marks[6:,4]+=100
        with patch('r2_moving.MLPRegressor.fit',side_effect=ConvergenceWarning('abnormal')):
            with self.assertRaisesRegex(ValueError,'no converged'):
                compare(times,np.ones((len(times),5)),marks,np.ones((3,8500)),100)

    def test_reject_adjacent_train_test_windows(self):
        with self.assertRaisesRegex(ValueError,'overlapping'):
            compare(None,None,np.zeros((8,17)),None,500)

    def test_stream_integrity(self):
        with TemporaryDirectory() as d:
            path=Path(d)/'f'
            path.write_text('[{"id":1}, {"id":2}')
            with self.assertRaises(ValueError):
                list(objects(path))
            path.write_text('[{"id":1}]{}')
            with self.assertRaises(ValueError):
                list(objects(path))

    def test_time_and_duplicate_controls(self):
        def position(x):
            return dict(x=x,y=0,z=0)
        def frame(t,length=.06):
            fingers=[dict(Type=i,TipPosition=position(length)) for i in reversed(range(5))]
            h=dict(PalmPosition=position(0),PalmNormal=position(1),PalmWidth=.08,
                   Fingers=fingers,IsLeft=False)
            return dict(Timestamp={'$numberLong':str(t)},Hands=[h])
        with TemporaryDirectory() as d:
            path=Path(d)/'f'
            path.write_text(json.dumps([frame(20000),frame(0),frame(20000),frame(30000),frame(30000,.04)]))
            time,y,a=motion(path)
            self.assertEqual([0.,.02],list(time))
            np.testing.assert_allclose(y[:,:5],.75)
            self.assertEqual(a['unordered'],1)
            self.assertEqual(a['conflicts'],1)
            self.assertEqual(a['duplicates'],2)

    def test_no_extrapolation_across_loss(self):
        values=np.array([[1],[2],[3]])
        y=sample_at(np.array([0,.05,1]),values,np.array([-.1,.025,.5,1.1]))
        np.testing.assert_allclose(y[:,0],[np.nan,1.5,np.nan,np.nan])

    def test_never_estimate_offset_from_all_cycles(self):
        with self.assertRaises(ValueError):
            alignment(None,None,np.zeros((8,17)))
