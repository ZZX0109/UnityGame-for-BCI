import dataclasses as dc
import math
import unittest

import numpy as np

from .common import pose
from .geometry import configurations
from .envelope import inspect
from .guide_fit import register, adjust, landmarks, witness, PITCH_STEP, LATERAL_STEP


class Registration(unittest.TestCase):
    def setUp(self):
        self.m = next(configurations())
        self.points = lambda m: landmarks(m,'link',pose(0),np.random.default_rng(2),0.)

    def test_known_adjustment_and_unseen_pose(self):
        for m in configurations():
            fixture=dc.replace(m, shift=.003, tilt=-.04)
            fit=register(*self.points(fixture))
            self.assertTrue(fit.in_range)
            nominal=adjust(fixture,fit,'link','registered')
            self.assertLessEqual(abs(nominal.shift), LATERAL_STEP/2)
            self.assertLessEqual(abs(nominal.tilt), PITCH_STEP/2)
            np.testing.assert_array_equal(fixture.joints(pose(.7)), nominal.joints(pose(.7)))
            self.assertEqual(fixture,adjust(fixture,fit,'link','stock'))

    def test_missing_or_reversed_marker_cannot_supply_fit(self):
        a,b=self.points(self.m)
        with self.assertRaisesRegex(ValueError,'missing_marker'):
            register(a,b[:-1])
        with self.assertRaisesRegex(ValueError,'side_or_degenerate'):
            register(a,b*[-1,1,1])
        b[1,1]=math.nan
        with self.assertRaisesRegex(ValueError,'missing_marker'):
            register(a,b)

    def test_out_of_slot_or_deformed_mount_is_not_clamped_to_a_pass(self):
        for shift,tilt in [(.005,0.),(0.,.08)]:
            m=dc.replace(self.m,shift=shift,tilt=tilt)
            fit=register(*self.points(m))
            self.assertFalse(fit.in_range)
            self.assertEqual(m,adjust(m,fit,'capture','registered'))
        a,b=self.points(self.m)
        b[1,0]+=.002
        self.assertFalse(register(a,b).in_range)

    def test_independent_check_rejects_false_clearance(self):
        row=inspect(self.m,pose(0.),'tendon',True,True)
        self.assertTrue(row['clash'])
        witness(self.m,pose(0.),'tendon',True,row)
        row['clearance_mm']=1.
        with self.assertRaisesRegex(ValueError,'witness'):
            witness(self.m,pose(0.),'tendon',True,row)
