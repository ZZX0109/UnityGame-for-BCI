"""Adversarial checks on a recorded R6 cylinder trial. No device or Unity required."""
import argparse
import json
from pathlib import Path
import tempfile
import unittest

from check_adaptive import audit, FINGERS, MODEL, Pads, frame
from verify_record import inspect


class AdaptiveChecks(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.lines = cls.file.read_bytes().splitlines()
        cls.pads = Pads(cls.model, FINGERS)
        cls.index = next(i for i, line in enumerate(cls.lines)
                         if json.loads(line)['setup']['request']=='rotate')
        cls.tmp = tempfile.TemporaryDirectory()
        cls.sample = Path(cls.tmp.name)/'trial.jsonl'

    @classmethod
    def tearDownClass(cls):
        cls.tmp.cleanup()

    def changed(self, change, i=None):
        i = self.index if i is None else i
        row = json.loads(self.lines[i])
        change(row)
        data = self.lines.copy()
        data[i] = json.dumps(row, separators=(',',':')).encode()
        self.sample.write_bytes(b'\n'.join(data)+b'\n')
        return self.sample

    def reject(self, change):
        with self.assertRaises(ValueError):
            inspect(self.changed(change), self.model)

    def test_reference(self):
        self.assertGreater(audit(self.file,self.model,self.pads,0)['simultaneous_frames'],200)

    def test_illegal_dimension(self):
        self.reject(lambda r:r['setup'].update(diameter=.075))

    def test_swapped_profile(self):
        self.reject(lambda r:r['setup'].update(profile=4))

    def test_non_unit_attitude(self):
        self.reject(lambda r:r['setup']['attitude'].update(w=0))

    def test_wrong_shape(self):
        self.reject(lambda r:r['solid']['item'].update(shape=0))

    def test_ghost_pad(self):
        self.reject(lambda r:r['solid'].update(padMask=63))

    def test_skip_sweep(self):
        self.reject(lambda r:r['solid'].update(sweepHits=1,sweepQueries=0))

    def test_wall_without_geometry(self):
        self.reject(lambda r:r['solid'].update(meshImpacts=1,wall=True))

    def test_time_gap(self):
        self.reject(lambda r:r['input'].update(time=55))

    def test_wrist_jump(self):
        self.reject(lambda r:r['solid']['wrist'].update(x=.13))

    def test_stale_ring_sensor(self):
        row=json.loads(self.lines[self.index])
        row['feedback']['contacts'][3]['center']['y']+=.004
        with self.assertRaises(ValueError):
            frame(row,self.pads,self.index,0)

    def test_flipped_normals(self):
        row=json.loads(self.lines[self.index])
        row['feedback']['contacts'][4]['normal']=row['feedback']['contacts'][0]['normal']
        with self.assertRaises(ValueError):
            frame(row,self.pads,self.index,0)

    def test_quaternion_hemisphere(self):
        row=json.loads(self.lines[self.index])
        for key in 'xyzw':
            row['solid']['wristQ'][key]*=-1
        self.assertTrue(frame(row,self.pads,self.index,0).all_five)

    def test_external_impulse(self):
        with self.assertRaises(ValueError):
            audit(self.changed(lambda r:r['solid']['impulse'].update(z=.1)),self.model,self.pads,0)


if __name__ == '__main__':
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('directory',type=Path)
    parser.add_argument('--model',type=Path,default=MODEL)
    args=parser.parse_args()
    AdaptiveChecks.file=args.directory/'adaptive-0.jsonl'
    AdaptiveChecks.model=args.model
    unittest.main(argv=['test_adaptive'],verbosity=2)
