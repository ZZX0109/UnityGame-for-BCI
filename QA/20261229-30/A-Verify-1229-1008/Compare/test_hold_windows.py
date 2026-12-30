"""Synthetic negative controls for the offline fixed-step classifier."""
import unittest
from collections import defaultdict
import hold_windows as h

class Windows(unittest.TestCase):
    def fixture(self):
        inputs={i:{'step':i,'fixedS':i*.02,'left':False,'right':True} for i in range(51)}
        pts=defaultdict(dict)
        for i in inputs:
            pts[(605,1)][i]={d:dict(valid=True,gap=.012,held=False,mask=0,state='Unheld',
                                    generation=0,epoch=1,revision=i,refusal='') for d in range(5)}
        geo={605:{'enter':.001,'dimensions':{'x':.05,'y':.122,'z':.05}}}
        return inputs,{},geo,pts,'fixture'
    def check(self,raw):return h.analyse(raw,(605,1))

    def test_no_contact_uses_closest_step_and_marks_short_pre_window(self):
        r,w=self.check(self.fixture())
        self.assertEqual(r['诊断'],'没有指端进入距离范围')
        self.assertTrue(r['前窗不足'])
        self.assertFalse(r['后窗不足'])
        self.assertEqual(len(w),26)

    def test_no_intent_does_not_become_failure(self):
        f=self.fixture()
        for v in f[0].values():v['right']=False
        r,w=self.check(f)
        self.assertEqual(r['诊断'],'该手未请求持有')
        self.assertFalse(w)

    def test_both_fingers_in_range_without_binding(self):
        f=self.fixture()
        for d in (0,1):f[3][(605,1)][25][d]['gap']=.001
        r,w=self.check(f)
        self.assertEqual(r['有效持有步'],0)
        self.assertEqual(r['首次二指步'],25)
        self.assertEqual(len(w),51)

    def test_alternating_touches_never_form_a_pair(self):
        f=self.fixture()
        for i,d in ((26,0),(27,1)):f[3][(605,1)][i][d]['gap']=.0008
        r,w=self.check(f)
        self.assertEqual(r['首次二指步'],'')
        self.assertEqual(r['中心步'],26)
        self.assertTrue(r['后窗不足'])

    def test_missing_digit_and_invalid_distance(self):
        for g in (None,float('nan')):
            f=self.fixture()
            if g is None:del f[3][(605,1)][30][0]
            else:f[3][(605,1)][30][0]['gap']=g
            r,w=self.check(f)
            self.assertEqual(r['诊断'],'指部采样不足')
            self.assertEqual(r['中心步'],30)

    def test_gap_in_input_is_not_interpolated(self):
        f=self.fixture()
        del f[0][13]
        r,w=self.check(f)
        self.assertEqual(r['诊断'],'输入缺步')
        self.assertFalse(w)

    def test_inconsistent_ownership_is_rejected(self):
        f=self.fixture()
        f[3][(605,1)][16][0]['held']=True
        with self.assertRaises(ValueError):self.check(f)

    def test_open_and_lost_are_distinct(self):
        f=self.fixture()
        for d in f[3][(605,1)][15].values():d['held']=True
        self.assertEqual(self.check(f)[0]['中心步'],16)
        f[0][16]['right']=False
        self.assertEqual(self.check(f)[0]['中心步'],15)
if __name__=='__main__':
    unittest.main()
