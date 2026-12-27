import unittest

if __package__:
    from .study import plan, trajectory, render
else:
    from study import plan, trajectory, render


class TrainingRules(unittest.TestCase):
    def test_disconnected_tracks_and_stillness(self):
        a = [[i,i*.01,0,0] for i in range(5)]
        b = [[i+25,i*.01+10,0,0] for i in range(5)]
        t = trajectory([a,b],.01)
        self.assertEqual(t["efficiency"],1)
        self.assertEqual(t["length_mm"],80)
        self.assertEqual(t["speed_mm_s"],1000)
        self.assertEqual(t["jerk_rms_m_s3"],0)
        self.assertIsNone(trajectory([a[:1]],.01)["length_mm"])
        self.assertIsNone(trajectory([[[1,0,0,0],[2,0,0,0]]],.01)["efficiency"])
        self.assertIsNone(trajectory([], .02)["jerk_rms_m_s3"])

    def test_rate_invariance_and_no_mutation(self):
        for hz in (50,90,100):
            source = [[i,i/hz,0,0] for i in range(hz+1)]
            result = trajectory([source],1/hz,40)
            self.assertGreater(result["shift_rms_mm"],0)
            self.assertLess(result["length_mm"],1000)
            self.assertAlmostEqual(trajectory([source],1/hz)["length_mm"],1000)

    def test_report_data_cannot_close_script(self):
        page=render([{"layout":"</script><script>alert(1)</script>"}])
        self.assertNotIn("<script>alert(1)",page)
        self.assertIn(r"\u003c/script",page)

    def test_policy_needs_prior_evidence(self):
        success = dict(placed_fraction=1,drops=0,wrong=0)
        failure = dict(placed_fraction=.5,drops=1,wrong=0)
        for n,tau in ((0,40),(2,40),(3,20)):
            before=plan([success]*n,17,0,[101,102])
            self.assertEqual(before["tau_ms"],tau)
            self.assertEqual(len(before["reference_order"]),6 if n==3 else 2)
        retry = plan([failure,success,failure],81,0,list(range(101,113)))
        self.assertEqual((retry["tau_ms"],len(retry["reference_order"])),(80,6))
        self.assertEqual(sorted(plan([success]*3,81,302,[310,311])["reference_order"]),[310,311])
        self.assertEqual(plan([success]*3,17,0,[101,102]),before)


if __name__=="__main__":
    unittest.main()
