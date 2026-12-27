import unittest
from copy import deepcopy
from math import sqrt

from protocol import examples, plan, stamp, redon
from station import compare, observation


def fixture():
    cal,cfg=examples()
    cal.update(source="local",schema="reach-cal/2",axes="desk-front",table_mm=700,tip_mm=[9,8,8,7,6])
    now=stamp(cal["at"])
    lock=plan(cal,cfg,now)
    config=dict(calibration=cal,protocol=cfg,current=cal["setup"])
    return config,lock,observation(config,lock,now)


def frames(profile):
    base=dict(schema="w02-desk/1",profile=deepcopy(profile),contactSession="synthetic-actor",frame=1,session=profile["session"],plan=profile["plan"],
              origin=dict(x=.1,y=.2,z=.3), axes=dict(x=0,y=sqrt(.5),z=0,w=sqrt(.5)))
    def poses(offset):
        return [dict(position=dict(x=.4+offset,y=.3,z=.3)) for _ in range(26)]
    f=dict(frame=1,trial="wrist02",side="Left",session="synthetic-actor",source="editor",build="example",units="m",
           time=1,receivedTime=.99,clock="realtimeSinceStartup",trackingToWorld={"m00":1},
           isRigidOrigin=True,dynamicSequence=1,modelVisible=True,valid=[True]*26,tracked=poses(0),
           model=poses(.005),radii=[0]*26)
    return [base,f,dict(schema="w02-desk-end/1",session=profile["session"],reason="operator")]


class StationTest(unittest.TestCase):
    def setUp(self):
        self.config,self.lock,self.profile=fixture()
        self.rows=frames(self.profile)

    def review(self,*extra):
        return compare(self.config,self.lock,{"turn":[1,3]},[*self.rows[:2],*extra,self.rows[2]])

    def test_new_calibration(self):
        cal=self.config["calibration"]
        second=deepcopy(cal)
        second.update(at="2026-01-01T09:05:00Z",table_mm=701,tip_mm=[9,8,7,7,6])
        second["setup"]["mount"]="M2"
        diff=redon(cal,second)
        self.assertEqual(diff["tip_delta_mm"],[0,0,-1,0,0])
        self.assertEqual(diff["table_delta_mm"],1)
        for bad in ([1,2],[1,2,3,4,False],[1,2,3,4,float("nan")]):
            second["tip_mm"]=bad
            with self.assertRaises(ValueError):
                redon(cal,second)

    def test_paired(self):
        result=self.review(dict(self.rows[1],frame=2,side="Right"))
        self.assertEqual(result["frames"][0]["tracked"][1],[0,100,300])
        self.assertEqual(result["frames"][0]["tipRadiusMm"],[None]*5)
        self.assertEqual(result["medianModelDeltaMm"],[5]*6)
        self.assertEqual(result["missingPoses"],["neutral","cross","reach"])
        self.assertFalse(result["deviceAccepted"] or result["complete"])

    def test_invalid_frame_not_zero(self):
        self.rows[1]["modelVisible"]=False
        r=self.review(dict(self.rows[1],frame=2),dict(self.rows[1],frame=3,receivedTime=.1))
        self.assertEqual(r["exclusions"],dict(hidden=1,duplicate=1,stale=1))
        self.assertIsNone(r["medianModelDeltaMm"])

    def test_outside(self):
        self.rows[1]["tracked"][0]["position"]["x"]=1
        r=self.review()
        self.assertEqual(r["usable"],0)
        self.assertEqual(r["exclusions"],dict(outside=1))

    def test_no_join(self):
        for diff in [dict(build="different"),dict(session="S2"),dict(source="synthetic"),dict(trackingToWorld={}),
                     dict(isRigidOrigin=False),dict(frame=1),dict(dynamicSequence=0)]:
            extra=dict(self.rows[1],frame=2)
            extra.update(diff)
            with self.assertRaises(ValueError):
                self.review(extra)
        self.rows[0]["plan"]="stale"
        with self.assertRaises(ValueError):
            self.review()

    def test_require_journal_and_frames(self):
        self.rows[2]["reason"]="task_success"
        journal=[dict(schema="w02-journal/1",session=self.profile["session"],plan=self.profile["plan"],
                      event="started",complete=False),dict(event="ended",reason="task_success",complete=True)]
        for rows,log,complete in ((self.rows,journal,True),(self.rows[::2],journal,False),
                                  (self.rows,None,False),(self.rows,journal[:1],False),
                                  (self.rows[:-1],journal,False)):
            self.assertIs(compare(self.config,self.lock,{},rows,log)["complete"],complete)
        journal[1]["reason"]="operator"
        with self.assertRaises(ValueError):
            compare(self.config,self.lock,{},self.rows,journal)

    def test_actual_session_and_profile(self):
        for k,v in (("session","WRONG"),("trial","other")):
            row=dict(self.rows[1],**{k:v})
            with self.assertRaises(ValueError):
                compare(self.config,self.lock,{},[self.rows[0],row])
        for k,v in (("limitMs",1),("restMs",2),("side","Right"),("lowMm",[-300,0,-1000])):
            self.rows[0]["profile"]=dict(self.profile,**{k:v})
            with self.assertRaises(ValueError):
                self.review()

    def test_no_completion_on_exit(self):
        r=compare(self.config,self.lock,{},self.rows[:-1])
        self.assertIsNone(r["end"])
        self.assertFalse(r["complete"])
        with self.assertRaises(ValueError):
            compare(self.config,self.lock,{"neutral":[1,10],"cross":[10,20]},self.rows)
        self.config["calibration"]["table_mm"]=800
        with self.assertRaises(ValueError):
            self.review()
