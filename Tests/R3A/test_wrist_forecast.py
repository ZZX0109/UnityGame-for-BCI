import unittest
from Tools.R3A.wrist_forecast import acceleration, benchmark, forecast


def row(seq,ms,x):
    return dict(v="r3/1",session="demo",trial="wrist",stream="hand",clock="fixture_us",
                t_us=int(ms*1000),seq=seq,source="sim",nature="preset",assist="none",hand="L",
                kind="motion",point="wrist",p_m=[x,0.,0.],frame="desk",valid=True,ref=None)


class WristForecast(unittest.TestCase):
    def test_irregular_sampling(self):
        rows=[row(i,t,t/1000) for i,t in enumerate([0,24,63,109,177])]
        stats,scored,_=benchmark(rows)
        self.assertEqual(len(scored),2)
        self.assertAlmostEqual(stats["all"]["linear_mae_mm"],0.)
        self.assertAlmostEqual(stats["all"]["hold_mae_mm"],100.)
        self.assertEqual(stats["target_status"],{"missing_targets":2})

    def test_quadratic_acceleration(self):
        samples=[row(i,t,1.5*(t/1000)**2) for i,t in enumerate([0,11,89])]
        self.assertAlmostEqual(acceleration(*samples)[0],3.)
        self.assertAlmostEqual(benchmark(samples)[2][0]["norm_m_s2"],3.)

    def test_no_label_or_future_in_prediction(self):
        a,b=row(0,0,0.),row(1,50,.01)
        b["targets_m"]={"right":[1.,0.,0.],"left":[-1.,0.,0.]}
        result=forecast(a,b)
        self.assertEqual(result[1],"right")
        b.update(command="CLOSE",object_id="left",target_id="left",outcome="win")
        self.assertEqual(forecast(a,b),result)
        b["targets_m"]["tie"]=[1.,0.,0.]
        self.assertEqual(forecast(a,b)[2],"tie")

    def test_invalid_intervals(self):
        for change in (dict(valid=False),dict(frame="other"),dict(clock="other"),dict(assist="guided"),
                       dict(t_us=50000),dict(p_m=None),dict(alignment="unsynced")):
            samples=[row(i,50*i,i*.005) for i in range(4)]
            samples[2].update(change)
            self.assertFalse(benchmark(samples)[1])
        self.assertFalse(benchmark([row(i,t,0.) for i,t in enumerate([0,50,210,260])])[1])

    def test_interleaved_hands_do_not_share_points(self):
        samples=[row(i,50*i,i*.005) for i in range(4)]
        samples[2].update(hand="R",p_m=[99.,0.,0.])
        stats,scores,_=benchmark(samples)
        self.assertEqual(len(scores),1)
        self.assertAlmostEqual(stats["all"]["linear_mae_mm"],0.)
        samples[-1].update(hand="R")
        self.assertFalse(benchmark(samples)[1])

    def test_missing_wrist(self):
        event=dict(row(0,0,0.),kind="event",name="first_contact")
        stats,_,_=benchmark([event])
        self.assertEqual(stats["status"],"no_scorable_wrist")
        self.assertIsNone(stats["all"]["linear_mae_mm"])

    def test_stationary_and_reset(self):
        samples=[row(i,50*i,0.) for i in range(4)]
        stats,rows,_=benchmark(samples)
        self.assertEqual(stats["all"]["linear_mae_mm"],0)
        self.assertEqual(stats["movement_over_1mm"]["n"],0)
        self.assertEqual(len(rows),1)
        samples.insert(2,dict(row(0,60,0.),kind="event",stream="events",name="tracking_lost"))
        self.assertFalse(benchmark(samples)[1])
