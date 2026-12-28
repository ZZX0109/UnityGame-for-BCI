import unittest
from .gaze import classify, angle, sight, replay
from .motion_audit import metrics


class RecordedTests(unittest.TestCase):
    @staticmethod
    def frame(i):
        f = dict(timestamp=i*.01,tgtNumber=0,returnInitNeutralPosture=False,expeInPause=False)
        for arm in ('Cust','Virt'):
            f['endEff'+arm+'Pos'] = dict(x=0.,y=0.,z=0.)
            f['endEff'+arm+'Quat'] = dict(x=0.,y=0.,z=0.,w=1.)
        for side in ('left','right'):
            f[side+'EyeValidity'] = 31
            f[side+'EyeOriginPos'] = dict(x=0.,y=0.,z=0.)
            f[side+'EyeDirectionPos'] = dict(x=0.,y=1.,z=0.)
        f['tgtPos'] = dict(x=1.,y=0.,z=0.)
        return f

    def test_pause_and_half_open_interval(self):
        frames = [self.frame(i) for i in range(8)]
        frames[0]['expeInPause'] = True
        mask = dict(indexs=[5],timestamps=[.05],number_of_original_data=8)
        actual = [s for _,s in classify(frames,mask,[.03,.04],[])]
        self.assertEqual(actual,['pause_and_two']*3+['sensor','ok','sensor','ok','last'])
        mask['timestamps'][0] = .051
        with self.assertRaisesRegex(ValueError,'index_clock'):
            list(classify(frames,mask,[],[]))

    def test_sign_eye_and_invalid(self):
        self.assertEqual(angle([0,1],[0,-1],True),0.)
        frame = self.frame(0)
        self.assertEqual(sight(frame),90)
        frame['rightEyeValidity']=0
        self.assertIsNone(sight(frame))
        frame['rightEyeValidity']=31
        frame['rightEyeDirectionPos']['y']=0
        self.assertIsNone(sight(frame))

    def test_replay_does_not_use_labels(self):
        frames = [self.frame(i) for i in range(4)]
        mask = dict(indexs=[],timestamps=[],number_of_original_data=4)
        a = replay(frames,mask,[],[1],'case')
        for frame in frames:
            frame.update(nbTgtsValidated=99,tgtRed=True)
        self.assertEqual(a,replay(frames,mask,[],[1],'case'))
        self.assertEqual((len(a[0]),a[0][1]['status'],a[2]),(200,'excluded',3))

    def test_subject_isolation(self):
        group = dict(motions={'14_20':dict(rows=[])},training=['14_05'])
        with self.assertRaisesRegex(ValueError,'subject_overlap'):
            metrics(group,['14_05'],group['motions'])
        with self.assertRaisesRegex(ValueError,'cohort'):
            metrics(group,[],{})
