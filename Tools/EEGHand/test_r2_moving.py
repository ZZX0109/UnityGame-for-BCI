import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
import numpy as np
from r2_moving import alignment, objects, sample_at, motion


class MovingTests(unittest.TestCase):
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
