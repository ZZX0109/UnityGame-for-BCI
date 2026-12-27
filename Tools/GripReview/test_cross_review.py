from copy import deepcopy
import math
import unittest

from cross_review import audit,compare


def sample(enabled=False):
    def v(x,y,z):
        return dict(x=x,y=y,z=z)
    rows=[]
    for frame in range(3):
        for side in ("Left","Right"):
            coords=[v(-.1,.1,0),v(.055,.016,0)]
            for f in range(5):
                if f: coords.append(v(-.05,0,0))
                coords.extend(v(x,0,0) for x in (0,.025,.045,.066))
            rotation=math.radians(-12 if enabled else 0)
            before=[dict(position=c) for c in coords]
            after=deepcopy(before)
            for j in [2,7,12,17,22]:
                for i in range(j,j+4):
                    x=coords[i]["x"]
                    after[i]["position"]=v(x*math.cos(rotation),x*math.sin(rotation),0)
            cross=dict(schema="cross-palm/1",enabled=enabled,blockedMask=0,status="paired",
                       wristShift=v(0,0,0),oppositePalm=v(.055,.016,0),oppositeRadius=.020,
                       radii=[.007]*5,degrees=[12 if enabled else 0]*5,
                       axes=[v(0,0,-1)]*5,before=coords,depthBeforeMm=11,depthAfterMm=0 if enabled else 11,
                       displacementMm=132*abs(math.sin(rotation*.5)))
            rows.append(dict(source="synthetic/test",session="test",trial="t1",clock="engine",build="example",
                             dynamicSequence=frame+1,frame=frame,time=1+frame*.02,receivedTime=.99+frame*.02,
                             side=side,units="m",valid=[True]*26,modelVisible=True,isRigidOrigin=True,
                             tracked=deepcopy(before),corrected=after,model=deepcopy(after),crossPalm=cross,
                             crossPalmMeasured=True,head={},trackingToWorld={}))
    return rows


def event(owner):
    return dict(schema="tracked-training/1",attempt=1,mode=0,step=1,id=601,owner=owner,
                secondHolder=-1,leftPairs=0,rightPairs=0,support=0,scorePaused=True,success=False)


class Review(unittest.TestCase):
    def test_paired(self):
        a,b=audit(sample()),audit(sample(True))
        self.assertIsNone(compare(a,b)["same_ownership"])
        self.assertEqual(b["pairs"],3)
        self.assertEqual(b["layers"]["pre_extra"]["penetration_ms"],40)
        self.assertEqual(b["layers"]["model"]["penetration_ms"],0)
        self.assertEqual(a["layers"]["corrected"]["penetration_fraction"],1)
        self.assertTrue(compare(audit(sample()+[event(0)]),
                                audit(sample(True)+[event(0)]))["same_ownership"])

    def test_exclusions_and_gaps(self):
        rows=sample()
        rows[2]["valid"][12]=False
        result=audit(rows)
        self.assertEqual(result["pairs"],2)
        self.assertEqual(result["skipped"],{"invalid_joint":1})
        self.assertIsNone(result["layers"]["model"]["penetration_ms"])
        rows[0]["modelVisible"]=False
        rows.pop()
        self.assertIsNone(audit(rows)["layers"]["model"]["depth_p95_mm"])

    def test_tamper(self):
        rows=sample(True)
        rows[1]["crossPalm"]["axes"][3]["z"]=1
        with self.assertRaises(ValueError): audit(rows)
        rows=sample()
        rows[0]["crossPalm"]["depthAfterMm"]=0
        with self.assertRaises(ValueError): audit(rows)
        rows=sample()
        rows[0]["model"][1]["position"]["y"]=.05
        with self.assertRaises(ValueError): audit(rows)

    def test_identity(self):
        rows=sample(True)
        rows[-1]["tracked"][3]["position"]["x"]+=.01
        with self.assertRaisesRegex(ValueError,"input trace"):
            compare(audit(sample()),audit(rows))
        rows=sample(True)
        rows[0]["modelVisible"]=False
        with self.assertRaisesRegex(ValueError,"paired frames"):
            compare(audit(sample()),audit(rows))
        with self.assertRaisesRegex(ValueError,"holding"):
            compare(audit(sample()+[event(-1)]),audit(sample(True)+[event(1)]))
        with self.assertRaises(ValueError): audit(sample()+sample())
        rows=sample()
        rows[-1]["session"]="another"
        with self.assertRaises(ValueError): audit(rows)
