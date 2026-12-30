"""Protocol unit tests with artificial byte streams. Never generates device evidence."""
import io
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

import summarize as p


def frame(seq, *, hz=90, stamp=None, elapsed=None, visible=1, forced=0, body=0,
          drops=-1, draws=60):
    return p.FRAME.pack(seq, seq*.01 if elapsed is None else elapsed, 10,
                        9, 8, -1, 5, hz, 2, seq if stamp is None else stamp,
                        draws, 120000, 1000000, -1, drops, body, forced, visible, 11, 0)


class ReportTest(unittest.TestCase):
    def setUp(self):
        self.work = TemporaryDirectory()
        self.addCleanup(self.work.cleanup)
        self.folder = Path(self.work.name)
        self.path = self.folder / "frames.bin"
        self.header = p.HEAD.pack(b"H02T",1,104,0)
        self.start = dict(version="ll01-h02.1",status="running",platform="Android",
                          applicationId="com.neuralife.ll01.h02profile", runningDisplay=True,
                          brand="PICO-TEST-FIXTURE", model="fixture", buildGuid="not-a-real-guid",
                          durationSeconds=60, frames=0, sampledSeconds=0, development=False)
        self.write("start",self.start)
        self.path.write_bytes(self.header + frame(1) + frame(2))

    def write(self, stem, data):
        (self.folder / (stem + ".json")).write_text(json.dumps(data), encoding="utf-8")

    def test_duration_and_percentile(self):
        self.assertEqual(p.FRAME.size,104)
        self.assertEqual(p.metric(range(1,21),20)["p95"],19)
        self.assertEqual(p.interval_stats([10,30])["fps"],50)

    def test_interruption_and_missing_metrics(self):
        d = p.summarize(self.folder)
        self.assertEqual(d["frames"],2)
        self.assertEqual(d["steadyFpsIncludingSwitches"],100)
        self.assertEqual(d["source"]["status"],"missing_end")
        self.assertIsNone(d["metrics"]["gpu_frame_ms"]["p95"])
        self.assertEqual(d["metrics"]["xr_app_gpu_ms"]["p95"],5)
        self.assertIsNone(d["xrReportedDrops"])
        self.assertIn("interrupted_or_in_progress",d["limitations"])

    def test_bad_records(self):
        for b in (frame(1),frame(3),frame(2,stamp=0),frame(2,stamp=1),frame(2,hz=0),
                  frame(2,elapsed=.1),frame(2,visible=8),frame(2)[:-1]):
            with self.assertRaises(ValueError):
                list(p.rows(io.BytesIO(self.header + frame(1) + b)))

    def test_lod_transitions_and_missing_counter_coverage(self):
        self.path.write_bytes(self.header+frame(1,visible=1,forced=-1,drops=0)+
                              frame(2,visible=3,forced=-1,drops=2,draws=-1)+
                              frame(3,visible=2,forced=-1,drops=1)+
                              frame(4,visible=4,forced=-1,body=1)+
                              frame(5,visible=1,forced=-1,body=1))
        d = p.summarize(self.folder)
        self.assertEqual(d["xrReportedDrops"],3)
        self.assertIn("partial_xr_drops",d["limitations"])
        for k in ("body0/auto","body1/auto"):
            self.assertEqual(d["levels"][k]["autoSingleLevelChanges"],1)
        first = d["levels"]["body0/auto"]["previousFrameMetrics"]
        self.assertEqual(first["draw_calls"]["samples"],2)
        self.assertEqual(first["draw_calls"]["coverage"],.666667)
        self.assertIsNone(first["allocated_bytes"]["p95"])
        self.assertNotIn("gpu_frame_ms",first)

    def test_no_transition_over_disappearing_avatar(self):
        self.path.write_bytes(self.header+frame(1,visible=1,forced=-1)+
                              frame(2,visible=0,forced=-1)+frame(3,visible=4,forced=-1))
        d = p.summarize(self.folder)
        self.assertEqual(d["levels"]["body0/auto"]["autoSingleLevelChanges"],0)

    def test_early_end(self):
        self.write("end",{**self.start,"frames":2,"sampledSeconds":.02,"status":"complete"})
        with self.assertRaisesRegex(ValueError,"Early stop"):
            p.summarize(self.folder)

    def test_inactive_xr_desktop_or_different_run(self):
        for key,val in [("runningDisplay",False),("brand","Other"),("platform","WindowsEditor")]:
            self.write("start",{**self.start,key:val})
            with self.assertRaises(ValueError):
                p.summarize(self.folder)
        self.write("start",self.start)
        self.write("end",{**self.start,"buildGuid":"different"})
        with self.assertRaisesRegex(ValueError,"Conflicting"):
            p.summarize(self.folder)

    def test_completed_protocol_and_partial_refresh(self):
        self.write("end",{**self.start,"status":"complete","frames":6000,"sampledSeconds":60})
        self.path.write_bytes(self.header+b"".join(frame(i,hz=-1 if i==6 else 90) for i in range(1,6001)))
        d = p.summarize(self.folder)
        self.assertIsNone(d["refreshComparison"])
        self.assertIn("partial_refresh_hz",d["limitations"])
        self.assertIn("no_observed_lod_switch_body0/auto",d["limitations"])
        self.assertTrue(d["measurementOnly"])


if __name__ == "__main__":
    unittest.main()
