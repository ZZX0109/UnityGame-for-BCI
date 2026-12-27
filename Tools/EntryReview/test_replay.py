"""Fully synthetic regression streams, including incomplete and ambiguous inputs."""
import tempfile
from pathlib import Path
import unittest

from acceptance import puzzles
from entry import audit, provenance
from replay import claw, lock, pointer, sokoban, towers, traffic
from street import street
from test_acceptance import puzzle_case
from test_entry import event, trace


def record(t, kind, **data):
    return dict(ms=t, event=kind, **data)


class Review(unittest.TestCase):
    def test_channels(self):
        self.assertEqual(provenance([(1, "bci"), (2, "bci")])["group"], "bci")
        self.assertEqual(provenance([(1, "mouse")])["group"], "mouse")
        mixed = provenance([(1, "mouse")], "bci")
        self.assertEqual(mixed["group"], "mixed")
        self.assertTrue(mixed["mouse_takeover"])
        result = provenance([(1,"bci"), (2,None), (2,"bci"), (3,"unknown")])
        self.assertTrue(result["unknown"])
        self.assertEqual(len(result["spans"]), 3)
        data = trace("rhythm", event(1,"down","bci"), event(101,"up","unknown"),
                     event(105,"finish"), hold_ms=100)
        self.assertFalse(audit(dict(data,source="export"))["eligible_bci"])

    def test_mode_scoring(self):
        data = [record(1,"start",input="mouse",mode="pursuit"),
                record(2,"sample",input="mouse",error=.2), record(3,"finish"),
                record(5,"start",input="mouse",mode="aim",declared="bci"),
                record(6,"shot",input="host",trial=1,distance=.1,radius=1,blocked=False,hit=True),
                record(7,"finish")]
        runs = pointer(data)
        self.assertEqual(runs[0]["score"],dict(sample_mae=.2))
        self.assertEqual(runs[1]["channels"]["group"],"host")
        self.assertEqual(runs[1]["score"]["hits"],1)
        for channel in ("keyboard", "host", "bci"):
            data[0]["input"] = channel
            self.assertIsNone(pointer(data)[0]["score"])
        data[4]["blocked"] = True
        self.assertIsNone(pointer(data)[1]["score"])
        data[4]["blocked"] = False
        data.insert(5, data[4])
        self.assertIsNone(pointer(data)[1]["score"])

    def test_focus_change_and_screen(self):
        opts = dict(scale=1.25, draw_frame=2,input_frame=2,origin_px=[-800,50],
                    screen_px=[-675,175],drawn_logical=[100,100])
        other = dict(opts,scale=1.5,origin_px=[0,0],screen_px=[150,150])
        data = trace("pointer", event(1,"shot","mouse",**opts),event(2,"blur"),
                     event(3,"shot","mouse",**opts),event(4,"resume"),
                     event(5,"shot","mouse",**other),event(6,"finish"))
        result = audit(data)
        self.assertEqual(result["alignment_error"], [0,0])
        self.assertEqual(result["issues"][0]["reason"],"during_pause")

    def test_pause_release(self):
        data = trace("rhythm", event(1,"down","keyboard"),event(51,"pause"),event(5051,"resume"),
                     event(5052,"up","keyboard"),event(5053,"down","keyboard"),
                     event(5103,"up","keyboard"),event(5104,"finish"),hold_ms=100,pause_policy="release")
        result = audit(data)
        self.assertEqual(result["hold_ms"],[50])
        self.assertEqual(result["counters"],dict(cancelled_holds=1,orphan_release=1,short=1))

    def test_island_and_gaze_gap(self):
        pos = dict(same_lane=False,player=[1,2],vehicle=[2,3],at_goal=False)
        data = trace("traffic",event(0,"direction","host",direction=1),event(2,"hazard"),
                     event(3,"withdraw","host"),event(4,"position",delta=0,**pos),
                     event(5,"island_enter"),event(6,"gaze",sensor="eye",valid=False),
                     event(7,"gaze",sensor="eye",valid=True,on_target=False),
                     event(15005,"direction","host",direction=1),event(15005,"island_exit"),
                     event(15006,"finish"))
        result = audit(data)
        self.assertEqual(result["invalid_gaze_ms"], [[6,7]])
        self.assertEqual(result["counters"]["island_wait_ms"],15000)
        self.assertEqual(result["timeline"][3]["withdraw_stop_ms"], 1)
        self.assertEqual(result["hazard_stop_ms"],[2])
        self.assertEqual(result["issues"], [])

    def test_traffic_boundaries(self):
        events = [record(1,"level",seed=71,finish=5),
                  record(2,"collision",position=1,half_width=.25,half_depth=.25,
                         lane=[1,2],vehicle_length=2,vehicle_offset=1.25),
                  record(3,"motion",position=5),record(4,"goal")]
        self.assertEqual(traffic(events),traffic(events))
        self.assertEqual(traffic(events)["issues"],[])
        events[1]["position"] = .75
        events[2]["position"] = 4.99
        self.assertEqual(len(traffic(events)["issues"]),2)

    def test_board_counts(self):
        data = [record(1,"level"),record(5,"request",action="left",input="mouse"),
                record(6,"result",action="left",outcome="blocked_push"),record(9,"undo",input="mouse")]
        self.assertEqual(sokoban(data)["first_decision_ms"], [4])
        self.assertEqual(sokoban(data)["counters"],dict(blocked_push=1,undo=1))
        data[2]["action"] = "right"
        self.assertNotIn("blocked_push",sokoban(data)["counters"])
        with self.assertRaises(ValueError):
            sokoban(list(reversed(data)))

    def test_claw_preview_and_cancellation(self):
        events = []
        for n, outcome in enumerate(("success","near","miss")):
            events.extend([record(4*n,"trial",id=n), record(4*n+1,"preview"),
                           record(4*n+2,"confirm",id=n,input="keyboard"),
                           record(4*n+3,"result",id=n,outcome=outcome,hit=n==0)])
        self.assertEqual(claw(events)["awards"],0)
        events.append(record(13,"finish"))
        self.assertEqual(claw(events)["awards"],1)
        self.assertEqual(claw(events)["outcomes"],dict(success=1,near=1,miss=1))
        events[1]["error"] = 1
        self.assertEqual(claw(events)["awards"],0)
        del events[1]["error"]
        events[-1]["event"] = "cancel"
        self.assertEqual(claw(events)["awards"],0)
        del events[2]
        self.assertIn("3_unconfirmed_result",claw(events)["issues"])

    def test_towers(self):
        logs = []
        for level in range(1,6):
            state, goal = [[1],[],[]], [[],[1],[]]
            logs.extend([record(level,"preview",goal=goal),
                         record(level,"level",level=level,initial=state,goal=goal,capacities=[1,1,1],
                                game="hanoi" if level<4 else "london"),
                         record(level,"reject",to=0,**{"from":2}),
                         record(level,"place",piece=1,to=1,**{"from":0}),
                         record(level,"complete",level=level,moves=1,illegal=1)])
        self.assertEqual(towers(logs)["issues"],[])
        logs[3]["piece"] = 9
        self.assertIn("4_illegal_progress", towers(logs)["issues"])

    def test_lock_discontinuity(self):
        logs = []
        for n in range(1,6):
            logs.extend([record(n,"level",level=n,pieces=1),
                         record(n,"partial",piece=1,before=[0,0,0],after=[0,1,0]),
                         record(n,"undo",piece=1),
                         record(n,"extract",piece=1,before=[0,0,0],after=[0,2,0]),
                         record(n,"complete",level=n)])
        self.assertEqual(lock(logs)["issues"],[])
        logs[3]["before"] = [0,1,0]
        self.assertIn("4_discontinuity",lock(logs)["issues"])

    def test_combined_layout(self):
        with tempfile.TemporaryDirectory() as root:
            doc = puzzle_case(Path(root))
            doc["layout"] = "combined"
            for name, selection in (("hanoi",slice(3)),("london",slice(3,None))):
                doc["reference"][name] = doc["reference"][name][selection]
                for run in doc["runs"]:
                    if run["game"] == name:
                        run["levels"] = run["levels"][selection]
            self.assertEqual(len(puzzles(doc,root)["reviews"]),20)
            self.assertEqual(puzzles(doc,root)["issues"],[])
            doc["runs"].reverse()
            self.assertIn("tower_mouse_order",puzzles(doc,root)["issues"])


class Street(unittest.TestCase):
    common = dict(sessionId="a",scenarioId="s",attempt=1,simulationSeconds=0)

    def test_research_missing(self):
        absent = dict(self.common,signal="eye-gaze",source="none",measured=False)
        head = dict(self.common,signal="camera-orientation",source="player-camera",measured=True)
        sample = dict(self.common,signal="eye-gaze",source="tracker",measured=True,unit="deg",
                      yawDeg=0,pitchDeg=0,note="",simulationSeconds=1)
        run = street([absent,head,dict(sample,note="registered"),sample])["attempts"][0]
        self.assertEqual(run["eye_samples"],1)
        self.assertIsNone(run["eye_hits"])
        self.assertEqual(run["gaze_absent_ms"],[[0,1000]])
        self.assertEqual(street([absent])["attempts"][0]["gaze_absent_ms"],[[0,None]])

    def test_separate_sessions(self):
        row = dict(self.common,eventName="NearMiss")
        with self.assertRaises(ValueError):
            street([row,dict(row,sessionId="b")])
        with self.assertRaises(ValueError):
            street([row,dict(self.common,signal="bci",measured=False)])
        self.assertIsNone(street([row])["attempts"][0]["hazard_stop_ms"])

    def test_explicit_timeline(self):
        events = [dict(self.common,eventName=kind,simulationSeconds=t/10,detail="id=x;seed=55")
                  for t,kind in enumerate(("AttemptStarted","HazardOnset","InputWithdrawn","MotionStopped",
                                           "Collision","CrossingEnd"))]
        run = street(events)["attempts"][0]
        self.assertEqual(run["seed"],55)
        self.assertEqual(run["hazard_stop_ms"],[200])
        with self.assertRaises(ValueError):
            street(events+[events[1]])
