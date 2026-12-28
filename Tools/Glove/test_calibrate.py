import json
from pathlib import Path
import tempfile
import unittest

import calibrate


def fixture():
    # Deliberately synthetic. Only tests dimensional mapping, never physical accuracy.
    p = json.loads(calibrate.TEMPLATE.read_text(encoding="utf-8"))
    p.update(kind="synthetic_fixture", source_ref="synthetic", approval_ref="test-only",
             side="right", size="test", palm_width_mm=81, housing_width_mm=84,
             cuff={"width_mm": 53, "distal_edge_y_mm": 8},
             hose={"diameter_mm": 7, "outlet_xyz_mm": [1, 14, 28]})
    for k, v in p["views"].items():
        v.update(view_ref=k, ruler_mm=50, ruler_px=250)
    for i, k in enumerate(calibrate.DIGITS):
        p["digits"][k].update(length_mm=60+i, rail_width_mm=13+i, rail_thickness_mm=9+i/2)
    return p


class CalibrationTests(unittest.TestCase):
    def test_mapping(self):
        p = fixture()
        p["digits"] = dict(reversed(list(p["digits"].items())))
        fit, scales = calibrate.calibrate(p)
        self.assertEqual(scales["side"], .2)
        self.assertEqual(fit, dict(fingerWidth=[13,14,15,16,17], railHeights=[9,9.5,10,10.5,11],
                                   cuffWidth=53, cuffDistalY=8, hoseDiameter=7,
                                   hoseOutlet=[1,14,28], palmWidth=84))

    def test_invalid_profile(self):
        for path, bad in (("unit","m"), ("side","both"), ("approval_ref",None),
                          ("views.palmar.ruler_px",0), ("views.side.view_ref","dorsal"),
                          ("digits.index.rail_width_mm",True), ("digits.ring.length_mm",float("nan")),
                          ("digits.thumb.rail_thickness_mm",-1), ("hose.outlet_xyz_mm",[0,1])):
            with self.subTest(path=path), self.assertRaises(ValueError):
                p = fixture()
                item = p
                keys = path.split(".")
                for k in keys[:-1]:
                    item = item[k]
                item[keys[-1]] = bad
                calibrate.calibrate(p)

    def test_candidate_only(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder)
            source, target = path / "fixture.json", path / "candidate"
            source.write_text(json.dumps(fixture()), encoding="utf-8")
            with self.assertRaises(ValueError):
                calibrate.prepare(calibrate.TEMPLATE, target)
            self.assertFalse(target.exists())
            calibrate.prepare(source, target)
            audit = json.loads((target / "calibration.json").read_text(encoding="utf-8"))
            self.assertFalse(audit["hardware_authorized"])
            self.assertEqual(audit["dimensions"]["kind"], "synthetic_fixture")
            before = (target / "fit.json").read_bytes()
            with self.assertRaises(FileExistsError):
                calibrate.prepare(source, target)
            self.assertEqual(before, (target / "fit.json").read_bytes())
