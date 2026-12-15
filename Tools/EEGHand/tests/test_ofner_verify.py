"""Integrity and atomic publication checks using tiny local archives."""
import hashlib
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest
import zipfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from ofner_verify import verify


class VerifySession(unittest.TestCase):
    def setUp(self):
        temp = TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name)
        self.archive = self.root / "ME.zip"
        self.meta = self.root / "metadata.json"
        self.out = self.root / "verified"
        self.data = {f"motorexecution_subject2_run{i}.gdf": bytes([i]) for i in range(1, 11)}
        files = [dict(key=k, size=1, checksum="md5:" + hashlib.md5(v, usedforsecurity=False).hexdigest())
                 for k, v in self.data.items()]
        self.meta.write_text(json.dumps(dict(doi="10.5281/zenodo.834976", files=files)))

    def pack(self):
        with zipfile.ZipFile(self.archive, "w") as archive:
            for key, data in self.data.items():
                archive.writestr(key, data)

    def test_clean_archive_then_reject_overwrite(self):
        self.pack()
        dest = verify(self.meta, self.archive, self.out, "ME")
        self.assertEqual(len(list(dest.glob("*.gdf"))), 10)
        manifest = json.loads((dest / "provenance.json").read_text())
        self.assertEqual(manifest["files"][0]["sha256"], hashlib.sha256(b"\x01").hexdigest())
        with self.assertRaises(FileExistsError):
            verify(self.meta, self.archive, self.out, "ME")

    def test_verify_loose_files(self):
        for name, payload in self.data.items():
            (self.root / name).write_bytes(payload)
        dest = verify(self.meta, self.root, self.out, "ME")
        self.assertEqual(len(list(dest.glob("*.gdf"))), 10)

    def test_traversal_duplicate_and_wrong_session(self):
        for name in ("../../bad.txt", r"C:\outside.gdf", "sub/motorexecution_subject2_run1.gdf",
                     "motorimagination_subject2_run10.gdf"):
            with self.subTest(name=name):
                self.data[name] = b"A"
                self.pack()
                with self.assertRaises(ValueError):
                    verify(self.meta, self.archive, self.out, "ME")
                self.assertEqual(list(self.out.iterdir()), [])
                del self.data[name]

    def test_incomplete_or_corrupt_runs_publish_nothing(self):
        key = "motorexecution_subject2_run10.gdf"
        del self.data[key]
        self.pack()
        with self.assertRaisesRegex(ValueError, "Missing runs"):
            verify(self.meta, self.archive, self.out, "ME")
        self.data[key] = b"!"
        self.pack()
        with self.assertRaisesRegex(ValueError, "MD5 mismatch"):
            verify(self.meta, self.archive, self.out, "ME")
        self.assertEqual(list(self.out.iterdir()), [])
