import json
from pathlib import Path
import tempfile
import unittest

from export06 import publish
from series06 import collect, stage_counts
from test_review06 import records


class ExportTests(unittest.TestCase):
    def setUp(self):
        folder = tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.events = [dict(clock="fixture", step=i, objectId=0, **json.loads(row))
                       for i,row in enumerate(records([
            dict(phase="Ready"), dict(phase="Cue"), dict(phase="Reach"),
            dict(phase="Contact"), dict(phase="Return"),
            dict(phase="End", quality="Pass", detail="Returned", validCount=1)]))]
        self.sample = dict(session="synthetic",trial=1,hand="L",seq=0,time=3,valid=True,p_m=[0,1,0],step=2)

    def run_export(self, events, **changes):
        (self.root/"events.ndjson").write_text("\n".join(map(json.dumps,events)))
        (self.root/"wrist.ndjson").write_text(json.dumps({**self.sample,**changes}))
        publish([self.root], self.root, "Fixture", "test")

    def rejected(self, events, **changes):
        with self.assertRaises(ValueError):
            self.run_export(events, **changes)
        self.assertFalse((self.root/"Fixture").exists())

    def test_identity(self):
        for key,value in [("task","Cup"),("hand","Right"),("source","Tracking"),("lane","Practice")]:
            rows=self.events.copy()
            rows[2]={**rows[2], key:value}
            with self.subTest(key=key):
                self.rejected(rows)

    def test_required_stage(self):
        for i in range(1,5):
            rows=self.events.copy()
            rows[i]=dict(rows[i],phase="LookMissing")
            self.rejected(rows)

    def test_motion_window(self):
        self.rejected(self.events,time=.999)
        self.rejected(self.events,time=6.001)
        self.rejected(self.events,trial=2)
        self.run_export(self.events,time=6)
        self.assertTrue((self.root/"Fixture"/"manifest.json").exists())

    def test_truncated_matrix(self):
        file = self.root/"matrix.csv"
        file.write_text("hand,diameter,repeat,folder\nLeft,40,1,\n")
        with self.assertRaisesRegex(ValueError,"Incomplete"):
            collect(file, matrix30=True)

    def test_cylinder_funnel(self):
        counts=stage_counts([dict(folder=""),dict(folder="a",Acquired=0),dict(folder="b",Acquired=.1,
                             Hold=.2,Lift=.3,Move=.4,Release=.5,Placed=.6,success="True",quality="Fail")])
        self.assertEqual([counts[k] for k in ("planned","started","Acquired","Lift","Placed","success")],
                         [3,2,2,1,1,0])

