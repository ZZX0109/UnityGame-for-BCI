import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from .capture_audit import audit, mesh_counts


class CaptureAuditTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.folder = Path(tmp.name)
        (self.folder / "captures").mkdir()
        for suffix in ("Left", "Right", "601"):
            (self.folder / "captures" / f"frame-{suffix}.obj").write_text(
                "v 0 0 0\nv 1 0 0\nv 0 1 0\nf 1 2 3\n", encoding="utf8")
        self.rows = [
            dict(schema="hoi/2"),
            dict(kind="input", step=11, receivedS=10, targets=[601]),
            dict(kind="skin", step=11, held=True, generation=1, mask=3, id=601),
            dict(kind="capture_cost", step=11, key="frame", begin=10, end=10.3, meshMs=220),
        ]

    def collect(self):
        (self.folder / "events.ndjson").write_text(
            "\n".join(map(json.dumps, self.rows)), encoding="utf8")
        return audit(self.folder)

    def test_final_snapshot_has_no_inferred_next_sample(self):
        report = self.collect()
        self.assertEqual(report["totals"], dict(meshes=3, vertices=9, faces=3))
        self.assertIsNone(report["captures"][0]["released"])
        self.assertIsNone(report["captures"][0]["next_input_ms"])

    def test_generation_change_with_contact_is_visible(self):
        self.rows.extend([dict(kind="input", step=12, receivedS=10.4, targets=[601]),
                          dict(kind="skin", step=12, held=True, generation=2, mask=7, id=601)])
        capture = self.collect()["captures"][0]
        self.assertAlmostEqual(capture["next_input_ms"], 400)
        self.assertEqual(capture["released"], [(601, 1)])
        self.assertEqual(capture["still_touching"], [601])

    def test_partial_export_is_rejected(self):
        path = self.folder / "captures" / "frame-601.obj"
        for bad in ("", "v nan 1 0\n", "v 1 0 0\nf 1 2 3\n", "v 1 0 0\nf 0 1 1\n"):
            with self.subTest(bad=bad):
                path.write_text(bad, encoding="utf8")
                with self.assertRaises(ValueError):
                    mesh_counts(path)
        path.unlink()
        with self.assertRaises(FileNotFoundError):
            self.collect()
