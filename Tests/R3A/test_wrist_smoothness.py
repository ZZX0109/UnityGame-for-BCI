import importlib.util
import unittest

READY=importlib.util.find_spec("numpy") is not None
if READY:
    from Tools.R3A.wrist_smoothness import analyse,fixture


@unittest.skipUnless(READY,"requires R3A scientific environment")
class Smoothness(unittest.TestCase):
    def test_quintic_reference(self):
        for hz in (30,60,90,120):
            for jitter in (0.,.2):
                x=analyse(fixture(hz,jitter,0.,2))
                self.assertLess(abs(x["polynomial"]/720-1),.025)
                self.assertLess(abs(x["raw"]/720-1),.10)

    def test_uneven_cubic_normalization(self):
        for d,t in ((.2,1.),(.4,2.),(.05,.6)):
            rows=fixture(60,.2,0.,9,t,d)
            for r in rows:
                u=r["t_us"]/1e6/t
                r["p_m"]=[.3,.2+d*u**3,-.01]
            result=analyse(rows)
            for method in ("raw","polynomial"):
                self.assertAlmostEqual(result[method],36.,places=6)

    def test_zero_and_return(self):
        rows=fixture(60,0.,0.,4)
        rows[-1]["p_m"]=rows[0]["p_m"]
        self.assertEqual(analyse(rows)["reason"],"small_net_displacement")
        self.assertIsNone(analyse(fixture(60,0.,0.,1,distance=0.))["raw"])

    def test_invalid_history(self):
        for change in (dict(valid=False),dict(frame="moved"),dict(t_us=0),dict(seq=999),
                       dict(clock="reset"),dict(hand="L"),dict(p_m=None)):
            rows=fixture(60,.1,0.,4)
            rows[15].update(change)
            self.assertIsNone(analyse(rows)["raw"])

    def test_insufficient_support(self):
        few=analyse(fixture(10,0.,0.,1))
        self.assertIsNotNone(few["raw"])
        self.assertEqual(few["reason"],"insufficient_fit_support")
        self.assertEqual(analyse(fixture(30,0.,0.,0)[:3])["reason"],"short_segment")

    def test_noise_amplification(self):
        value=analyse(fixture(90,.2,.1,5))
        self.assertGreater(value["raw"],value["polynomial"])
        self.assertGreater(value["polynomial"],720)
