import unittest
from entry import audit


def event(ms, kind, channel="system", **opts):
    return dict(ms=ms, event=kind, input=channel, **opts)


def trace(game,*events,**kwargs):
    return dict(schema="host-trace/1", module=game, seed=97, source="fixture",
                events=[event(0,"start","mouse",mode="aim" if game=="pointer" else game),*events],**kwargs)


class Tests(unittest.TestCase):
    def test_nine_points(self):
        for scale in (1,1.25,1.5):
            events = [event(i,"shot","bci",scale=scale,draw_frame=i,input_frame=i,
                            origin_px=[-100,100],screen_px=[x*scale-100,y*scale+100],drawn_logical=[x,y])
                      for i,(x,y) in enumerate((x,y) for x in (10,100,190) for y in (10,50,90))]
            d = trace("pointer",*events,event(10,"finish"))
            self.assertEqual(audit(d)["alignment_error"],[0]*9)
            d["events"][3]["draw_frame"] = 4
            self.assertEqual(audit(d)["issues"][0]["row"],4)
            d["events"][0]["input"]="host"
            self.assertEqual(audit(d)["issues"][0]["reason"],"start_rejected")

    def test_takeover(self):
        for channel, kind in [(("bci","bci"),"bci"),(("bci","mouse"),"mixed"),(("mouse","mouse"),"mouse")]:
            d = trace("rhythm",event(0,"down",channel[0]),event(50,"pause"),event(500,"resume"),
                      event(525,"up",channel[1]),event(600,"finish"),hold_ms=100)
            r = audit(d)
            self.assertEqual((r["input"],r["hold_ms"],r["counters"]["short"]),(kind,[75],1))
            self.assertFalse(r["eligible_bci"])
            self.assertEqual(audit(dict(d,source="export"))["eligible_bci"],kind=="bci")

    def test_hazard(self):
        base = dict(same_lane=True,player=[100,120],vehicle=[90,110],at_goal=False)
        d = trace("traffic",event(10,"hazard"),event(15,"withdraw","bci"),
                  event(18,"position",delta=10,**base),event(31,"position",delta=0,**base),
                  event(35,"gaze",sensor="head",valid=True,on_target=True))
        r = audit(d)
        self.assertEqual(r,audit(d))
        self.assertEqual(r["hazard_stop_ms"],[21])
        self.assertEqual(r["counters"]["collision_samples"],2)
        self.assertIsNone(r["eye_hits"])
        self.assertEqual(r["issues"][0]["reason"],"movement_after_stop")

    def test_claw(self):
        d = trace("claw",event(1,"preview","keyboard",error=1),event(5,"cancel"))
        self.assertEqual(audit(d)["counters"]["awards"],0)
        self.assertEqual(audit(d)["issues"][0]["reason"],"early_disclosure")

    def test_discrete(self):
        for game in ("sokoban","hanoi","luban"):
            d = trace(game,event(1,"move","mouse",before="a",after="b",legal=True),
                      event(2,"undo","mouse",before="b",after="a"),
                      event(3,"move","mouse",before="a",after="b",legal=False),initial="a")
            self.assertEqual(audit(d)["counters"],dict(moves=1,undos=1,refused=1))
            self.assertEqual(audit(d)["issues"][0]["reason"],"illegal_progress")
