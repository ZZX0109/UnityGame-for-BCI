import copy
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

import inhand
import transfer
from transfer_signals import local, rigid, stability
from transfer_comparison import pair_summary, quality
from transfer_dynamics import experiments
from transfer_fixture import fixture


class TransferTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        tmp=TemporaryDirectory()
        cls.addClassCleanup(tmp.cleanup)
        cls.path=fixture(Path(tmp.name))
        cls.cfg=transfer.rules(transfer.HERE/"transfer_rules.json")
        cls.report=transfer.analyze(cls.path,cls.cfg)
        cls.runs=transfer.read(cls.path)["runs"]
        cls.trials=cls.report["trials"]

    def test_early_release_and_post_release_dwell(self):
        a,b=self.trials[:2]
        self.assertEqual(a["abort"],"early_release")
        self.assertTrue(b["complete"])
        self.assertEqual([e["kind"] for e in b["events"]],
                         ["contact","held","lift","hold","carry","settle","release","done"])
        self.assertFalse(any(t["complete"] for t in self.trials if t["task"]=="drag"))
        frames=copy.deepcopy(b["frames"])
        frames[44]["gaps"]["objectTable"]=10
        self.assertEqual(transfer.phases(frames,self.runs[1],self.cfg)["abort"],"unsettled")

    def test_keep_windows_and_event_counts_separate(self):
        q=self.trials[0]["quality"]
        self.assertEqual((q["unexpected"],q["carry"],q["broken"]),(2,1,1))
        self.assertEqual(self.trials[4]["quality"]["falseGrab"],1)
        self.assertEqual(self.trials[5]["quality"]["correctReject"],1)
        late=self.trials[6]["quality"]
        self.assertEqual((late["late"],late["openP95Ms"]),(1,160))

    def test_unknown_handoff_and_missing_video(self):
        t=self.trials[12]
        self.assertEqual(t["abort"],"handoff")
        self.assertEqual((t["quality"]["conflicts"],t["quality"]["broken"]),(1,0))
        self.assertFalse(t["frames"][33]["release"])
        q=quality(t["frames"],[{}],self.cfg,False)
        self.assertEqual((q["unknown"],q["carry"]),(1,0))

    def test_assisted_and_lost_tracking(self):
        t=self.trials[10]
        self.assertEqual(t["assistance"],"mixed")
        self.assertFalse(t["frames"][18]["valid"])
        self.assertIsNone(t["frames"][27]["hands"])
        self.assertEqual(t["frames"][18]["supportMs"],0)
        with self.assertRaises(ValueError):
            transfer.phases(t["frames"],dict(self.runs[10],mode="assessment"),self.cfg)

    def test_relative_pose_and_missingness(self):
        a=self.trials[0]
        self.assertEqual(local([1,2,3],[1,2,3],[0,0,0,1]),[0,0,0])
        self.assertEqual(local([1,0,0],[0,0,0],[0,0,1,0]),[-1,0,0])
        self.assertGreater(a["noise"]["positionRmsMm"],0)
        self.assertGreater(a["hold"]["slipP95Mm"],0)
        hold=stability([dict(f,palm=None) for f in a["frames"]],"static")
        self.assertIsNone(hold["slipP95Mm"])
        self.assertIsNone(hold["angleRmsDeg"])
        self.assertIsNotNone(hold["objectRmsMm"])

    def test_soft_tissue_and_independent_surface_channels(self):
        t=self.trials[8]["surfaces"]
        self.assertGreater(len(t["crossings"]),0)
        self.assertEqual(t["depths"]["lip-proxy-before"]["penetrating"],1)
        self.assertEqual(t["depths"]["lip-mesh-after"]["penetrating"],0)
        self.assertEqual(t["depths"]["palm-mesh-after"]["measured"],0)
        self.assertIsNone(t["depths"]["palm-mesh-after"]["fraction"])
        self.assertEqual(t["depths"]["handHand"]["longestObservedMs"],40)
        self.assertIsNone(rigid({}))

    def test_pairing_and_device_change(self):
        self.assertEqual(self.report["orderCounts"],{"AB":4,"BA":4})
        self.assertEqual(len(self.report["missing"]),2)
        self.assertEqual(self.report["pairCounts"]["untested"],1)
        plans=copy.deepcopy(self.runs)
        plans[6]["device"]=2
        pairs,retests=pair_summary(plans,self.trials)
        self.assertEqual(pairs[3]["status"],"unknown")
        self.assertTrue(any(not r["comparable"] and r["deviceChanged"] for r in retests))

    def test_incompatible_annotation_or_log(self):
        data=transfer.read(self.path)
        invalid=self.path.parent/"invalid.json"
        for keys in (("annotation","attempt"),("sha256",)):
            bad=copy.deepcopy(data)
            row=bad["runs"][0]
            for k in keys[:-1]:
                row=row[k]
            row[keys[-1]]=None
            invalid.write_text(json.dumps(bad))
            with self.assertRaises(ValueError):
                transfer.analyze(invalid,self.cfg)

    def test_legacy_preview_does_not_guess_missing_steps(self):
        report=transfer.preview_log(transfer.HERE/"synthetic.ndjson",self.cfg)
        self.assertEqual(report["schema"],"grip-preview/1")
        last=report["trials"][-1]
        self.assertFalse(last["frames"][-1]["release"])
        self.assertIsNone(last["activeMs"])

    def test_independent_spring_controls_and_input_clocks(self):
        e=experiments()
        self.assertEqual(len(e["spring"]),180)
        self.assertEqual(len(e["timing"]),48)
        self.assertTrue(all(t["expectedOrder"] for t in e["timing"]))
        self.assertTrue(any(r["releaseStep"] is not None and r["hitStep"] is not None for r in e["spring"]))
        self.assertEqual(e["spring"][0]["c"],e["spring"][1]["c"])
        self.assertEqual(e["spring"][0]["k"],e["spring"][3]["k"])

    def test_inhand_requires_same_input(self):
        records=list(inhand.demo())
        report=inhand.compare(records)
        self.assertEqual(report["missingTasks"],[])
        self.assertFalse(report["trials"][0]["A"]["contactValid"])
        self.assertTrue(report["trials"][0]["A"]["completed"])
        records[1]["inputMm"][0]=100
        with self.assertRaises(ValueError):
            inhand.compare(records)
