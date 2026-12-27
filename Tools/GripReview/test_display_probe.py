from copy import deepcopy
import unittest

import display_probe as d


class DisplayTests(unittest.TestCase):
    def test_reversibility_and_separation(self):
        rows=list(d.demo())
        original=deepcopy(rows)
        result=d.analyze(rows)
        self.assertEqual(rows,original)
        a=result["frames"]
        self.assertEqual([(r["step"],r["owner"]) for r in rows],[f["event"] for f in a])
        self.assertEqual(a[0]["beforeMm"],11)
        self.assertEqual(a[0]["afterMm"],0)
        self.assertEqual(a[0]["rotationAxis"],[0,0,-1])
        self.assertTrue(all(r["maxLengthErrorMm"]<1e-8 for r in a))
        self.assertTrue(all(x["angleDeg"]>y["angleDeg"]>0 for x,y in zip(a[4:],a[5:])))
        self.assertEqual(result["displayJumps"],0)

    def test_no_solution_preserves_residual(self):
        a=next(d.demo())
        a["oppositePalmMm"]=[0,0,0]
        self.assertEqual(d.analyze([a])["frames"][0]["afterMm"],27)

    def test_hidden_frames_clear_filter(self):
        rows=list(d.demo())
        rows[4]["valid"]=False
        trace=d.analyze(rows)["frames"]
        self.assertIsNone(trace[4]["beforeMm"])
        self.assertEqual(trace[5]["angleDeg"],0)

    def test_thin_wall_and_proxy(self):
        probes=d.analyze(d.demo())["surfaces"]
        self.assertEqual(len(probes),12)
        self.assertEqual(probes[9]["crossings"],1)
        self.assertGreater(probes[9]["gapMm"],0)
        self.assertLess(probes[11]["gapMm"],0)
        self.assertEqual(d.cup_gap([36,49,0],37.5,50,3),-1)

    def test_reject_bad_time_geometry_and_mixed_inputs(self):
        for bad in (dict(step=0),dict(timeS=-1),dict(palmRadiusMm=0),
                    dict(chainMm=[[1,1,1]]*4),dict(source="XRHands/inferred")):
            rows=list(d.demo())
            rows[1].update(bad)
            with self.assertRaises(ValueError):
                d.analyze(rows)
