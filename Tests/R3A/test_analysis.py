"""Standard-library tests. All examples here are deterministic protocol fixtures."""
import csv
import json
from argparse import Namespace
from pathlib import Path
import tempfile
import unittest
from Tools.R3A.contract import FIXTURES,audit,dump,fresh,lines,obj,sha,write_json
from Tools.R3A.examples import demo,rule_table
from Tools.R3A.exchange import process,publish,read,reconcile,regression,verify
from Tools.R3A.fusion import run,outcome
from Tools.R3A.motion import analyse,fixture,trajectory
from Tools.R3A.score import score,summarize
from Tools.R3A.report import build,trial


def metrics(rows):
    return {r["metric"]:r["value"] for r in analyse(rows)["metrics"]}


def path():
    return lines(FIXTURES/"01_motion_ok.ndjson")


def points(xs,dt=50000):
    return [dict(p_m=[x,0,0],t_us=i*dt) for i,x in enumerate(xs)]


class Movement(unittest.TestCase):
    def test_exact(self):
        self.assertEqual(len(regression()),4)
        m=fixture(path())
        self.assertAlmostEqual(m["efficiency"],5/7)
        self.assertEqual(m["length_mm"],70)
        self.assertEqual(m["duration_s"],.1)
        self.assertIsNone(m["grasp_success"])

    def test_gap_retains_independent_events(self):
        p=path()
        p.pop(2)
        self.assertEqual(fixture(p)["reason"],"sequence_gap")
        self.assertIsNone(metrics(p)["length_mm"])
        self.assertEqual(metrics(p)["duration_s"],.1)

    def test_still(self):
        r=trajectory(points([0,0,0]))
        self.assertIsNone(r["efficiency"])
        self.assertEqual(r["peak_m_s"],0)

    def test_constant_resampling(self):
        for rate in (10,20,50,100):
            r=trajectory(points([i*.3/rate for i in range(rate+1)],1000000//rate))
            self.assertEqual(r["speed_peaks"],0)
            self.assertAlmostEqual(r["peak_m_s"],.3)
            self.assertAlmostEqual(r["length_mm"],300)
            self.assertAlmostEqual(r["efficiency"],1)

    def test_return_independent(self):
        rows=demo("Touch")
        m=metrics(rows)
        self.assertAlmostEqual(m["return_length_mm"],m["length_mm"])
        self.assertEqual(m["return_s"],.8)
        self.assertGreater(m["return_efficiency"],.9)
        self.assertIsNone(metrics([r for r in rows if r.get("name")!="Return"])["return_s"])

    def test_support(self):
        rows=demo("PourMilk")
        s=analyse(rows)["support"]
        self.assertEqual((s["intersection_s"],s["union_s"],s["first"]),(1,3,"L"))
        self.assertEqual(s["intervals_us"],[[1000000,2000000]])
        self.assertAlmostEqual(s["iou"],1/3)
        next(r for r in rows if r["stream"]=="supportL")["clock"]="unmapped"
        self.assertIsNone(metrics(rows)["iou"])

    def test_dropout(self):
        for overrides in (dict(valid=False),dict(frame="new"),dict(clock="other"),
                          dict(t_us=0),dict(t_us=100001),dict(p_m=[0,0,float("nan")])):
            p=path()
            p[2].update(overrides)
            self.assertIsNone(metrics(p)["efficiency"],overrides)
        p=path()
        p[1]["hz"]=50
        self.assertEqual(fixture(p)["reason"],"time_gap")

    def test_no_wrist_or_start(self):
        rows=demo(fault="missing")
        self.assertIsNone(metrics(rows)["length_mm"])
        self.assertEqual(trial(rows)["diagnosis"],"输入缺失")
        self.assertIsNone(metrics(path()[1:])["duration_s"])

    def test_invalid_events(self):
        p=path()
        p[-1]["valid"]=False
        self.assertIsNone(metrics(p)["duration_s"])
        p=path()
        p.insert(2,dict(p[0],name="lost",stream="quality",t_us=10000))
        self.assertIsNone(metrics(p)["efficiency"])
        self.assertIsNone(metrics(p)["duration_s"])

    def test_stability_and_release(self):
        rows=demo("Cylinder",fault="drop")
        m=metrics(rows)
        self.assertEqual(m["drop_events"],1)
        self.assertEqual(m["stable_s"],.35)
        self.assertEqual(m["depth_mm"],.8)
        self.assertEqual(m["penetration_s"],.1)
        self.assertAlmostEqual(m["slip_mm"],3.5)
        next(r for r in rows if r.get("name")=="drop")["intentional"]=True
        self.assertEqual(metrics(rows)["drop_events"],0)
        self.assertEqual(metrics(demo())["drop_events"],0)
        p=[r for r in rows if not (r["stream"]=="relative" and r["seq"]==3)]
        self.assertIsNone(metrics(p)["slip_mm"])
        self.assertIsNone(metrics(p)["penetration_s"])
        self.assertIsNone(metrics(path())["slip_mm"])

    def test_calibrated(self):
        p=path()
        for r,v in zip(p[1:4],[15,25,9]):
            r.update(axis_definition="elbow_x",angle_deg=v)
        self.assertIsNone(metrics(p)["rom_deg"])
        for r in p[1:4]:
            r["calibration_id"]="C1"
        m=metrics(p)
        self.assertEqual(m["rom_R_elbow_x_preset_C1"],16)
        self.assertIsNone(m["trunk_compensation"])

    def test_assistance_separate(self):
        v=analyse(path())["metrics"]
        a=list(summarize(v+[dict(m,assist="fixed_wrist") for m in v]))
        self.assertEqual(len(a),2*len(v))


class Gate(unittest.TestCase):
    def test_negative_suite(self):
        cases=rule_table()
        self.assertGreaterEqual(len(cases),22)
        self.assertTrue(all(r["passed"] for r in cases))

    def test_independent_modes(self):
        rows=demo()
        for mode,request in (("E","CLOSE"),("G","SELECT"),("EG","CLOSE"),("EGH","CLOSE")):
            out=run(rows,mode)
            self.assertTrue(all(d["preview_only"] for d in out))
            self.assertEqual(out[-1]["command"],request)
            self.assertEqual(out[-1]["t_us"],780000 if mode=="E" else 800000)
            self.assertEqual(out[-1]["target_id"],None if mode=="E" else "cupA")
        for r in rows:
            if r["kind"]=="gaze":
                r["clock"]="unknown"
        self.assertEqual(run(rows,"E")[0]["command"],"CLOSE")
        self.assertEqual(run(rows,"EG")[0]["reason"],"clock_unmapped")

    def test_no_lookahead(self):
        rows=demo()
        prefix=[r for r in rows if r["t_us"]<=800000]
        self.assertEqual(run(prefix,"EGH"),run(rows,"EGH"))
        self.assertFalse(outcome([r for r in prefix if r["t_us"]<800000])["confirmed_count"])
        for r in rows:
            if r["kind"]=="event":
                r["outcome"]="Fail"
                r["object_id"]="cupB"
        self.assertEqual(run(prefix,"EGH")[-1]["target_id"],"cupA")

    def test_lateral_evidence(self):
        self.assertEqual(run(demo(fault="missing"),"EGH")[-1]["reason"],"missing_approach")
        rows=demo()
        for r in rows:
            if r["stream"]=="wrist" and r["t_us"]==750000:
                r["p_m"]=[-1,0,0]
        self.assertEqual(run(rows,"EGH")[-1]["reason"],"moving_away")
        self.assertEqual(run(rows,"EG")[-1]["command"],"CLOSE")

    def test_cancel_refs(self):
        d=run(demo(fault="switch"))[-1]
        self.assertEqual(d["reason"],"target_changed")
        self.assertEqual([k[2] for k in d["ref"]],["pred","eye"])

    def test_external_command_only(self):
        p=[dict(r,alignment="unsynced") for r in demo() if r["kind"]=="intent"]
        self.assertEqual(run(p,"E")[0]["state"],"requested")
        self.assertEqual(run(p,"EG")[0]["reason"],"clock_unmapped")

    def test_truth_barrier_and_paired_math(self):
        p=demo()
        label=dict(subject="fixture",synchronized_measured=True,target_id="cupA",command="CLOSE",
                   clock="fixture_us",onset_us=780000,valid_rest_us=[[0,700000]])
        k=(p[0]["session"],p[0]["trial"])
        self.assertFalse(score([p],{k:label}))
        # Exercise the scoring function with mock metadata, never written as a real run.
        rows=[dict(r,source="replay",nature="estimated" if r["kind"]=="intent" else "measured") for r in p]
        self.assertFalse(score([rows],{}))
        self.assertFalse(score([rows],{k:dict(label,synchronized_measured=False)}))
        result={r["mode"]:r for r in score([rows],{k:label})}
        self.assertEqual(result["EGH"]["latency_ms_p95"],20)
        self.assertEqual(result["EG"]["joint_correct"],1)
        self.assertIsNone(result["E"]["first_selection"])
        self.assertIsNone(result["G"]["rest_starts_min"])
        with self.assertRaisesRegex(ValueError,"invalid_rest"):
            score([rows],{k:dict(label,valid_rest_us=[[0,200],[100,300]])})
        with self.assertRaisesRegex(ValueError,"trial_link"):
            score([rows,rows],{k:label})

    def test_no_phantom_actions(self):
        cmds=("REST","CLOSE","CLOSE","HOLD","OPEN","REST","OPEN","REST")
        seed=next(r for r in demo() if r["kind"]=="intent")
        p=[dict(seed,command=c,source="replay",nature="estimated",seq=i,t_us=i*1000000)
           for i,c in enumerate(cmds)]
        label=dict(subject="fixture",synchronized_measured=True,target_id="cupA",command="REST",
                   clock="fixture_us",valid_rest_us=[[0,6000001]])
        result=score([p],{(seed["session"],seed["trial"]):label})[0]
        self.assertAlmostEqual(result["rest_starts_min"],2*60e6/6000001)
        self.assertEqual(result["false_grasp_requests"],1)


class Exchange(unittest.TestCase):
    def setUp(self):
        self.tmp=tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root=Path(self.tmp.name)
        self.src=self.root/"B/outbox/B0"
        self.src.mkdir(parents=True)
        f=self.src/"events.ndjson"
        rows=demo()
        dump(f,rows)
        self.meta=dict(schema="r3/1",producer="B",source_commit="1234abcd",command="mock",
                       batch_id="B0",input_batch_id=None,clock="fixture_us",calibration_generation=None,
                       trials=[dict(session=rows[0]["session"],trial=rows[0]["trial"])],
                       files=[dict(path=f.name,sha256=sha(f),bytes=f.stat().st_size,records=len(rows))])
        write_json(self.src/"manifest.json",self.meta)

    def test_roundtrip(self):
        publish(self.root,"A-test",self.src)
        folder=self.root/"A/outbox/A-test"
        self.assertEqual(reconcile(folder,self.src)["status"],"PASS")
        with self.assertRaisesRegex(ValueError,"duplicate_input"):
            publish(self.root,"A-another",self.src)
        with (folder/"metrics.csv").open("ab") as f:
            f.write(b"extra")
        with self.assertRaisesRegex(ValueError,"digest"):
            verify(folder,"A")

    def test_reject(self):
        with self.assertRaisesRegex(ValueError,"incomplete"):
            verify(self.root/"B0.partial")
        p=path()
        with self.assertRaisesRegex(ValueError,"duplicate_key"):
            audit(p+[p[-1]])
        write_json(self.src/"manifest.json",dict(self.meta,schema="unknown"))
        with self.assertRaisesRegex(ValueError,"manifest_contract"):
            read(self.src)
        write_json(self.src/"manifest.json",dict(self.meta,trials=[]))
        with self.assertRaisesRegex(ValueError,"trial_link"):
            read(self.src)
        self.meta["files"][0]["path"]="../other"
        write_json(self.src/"manifest.json",self.meta)
        with self.assertRaisesRegex(ValueError,"bad_manifest_path"):
            read(self.src)

    def test_ui_default(self):
        out=fresh(self.root/"report")
        build(Namespace(out=out,input=self.src,eeg=None,lsl=None,actions=None))
        page=(out/"index.html").read_text(encoding="utf8")
        self.assertNotIn("/*PAYLOAD*/",page)
        self.assertNotIn("device_ns",page)
        self.assertIsNone(obj(out/"summary.json")["real_fusion"])
        with self.assertRaises(FileExistsError):
            fresh(out)
