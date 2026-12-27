import hashlib
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest

from r3c_files import inspect, manifest


class Inventory(unittest.TestCase):
    def test_blank(self):
        with TemporaryDirectory() as path:
            report = inspect(Path(path), "root")
            self.assertEqual(len(report["issues"]), 231)
            self.assertEqual(report["issues"]["bank/S15/10.npz"], "missing_or_link")
            self.assertFalse(report["inventory_complete"])

    def test_two_layouts(self):
        with TemporaryDirectory() as path:
            root = Path(path)
            for kind in ("root", "retest"):
                files = manifest(kind)
                refs = {}
                for name in reversed(files):
                    f = root / name
                    f.parent.mkdir(parents=True, exist_ok=True)
                    f.write_text(json.dumps(refs.get(name, {"test": True})), encoding="utf8")
                    if files[name]:
                        target, *keys = files[name]
                        obj = refs.setdefault(target, {})
                        for key in keys[:-1]:
                            obj = obj.setdefault(key, {})
                        obj[keys[-1]] = hashlib.sha256(f.read_bytes()).hexdigest()
                result = inspect(root, kind)
                self.assertEqual(result["issues"], {})
                self.assertEqual(result["matching_digests"], 212 if kind == "root" else 2)
                self.assertFalse(result["scientific_validation"])
            (root/"trials.csv").write_bytes(b"stale")
            self.assertEqual(inspect(root,"retest")["issues"], {"trials.csv":"changed"})
            (root/"bank/S07/dev.json").write_bytes(b"broken")
            issues = inspect(root,"root")["issues"]
            self.assertEqual(issues["bank/S07/dev.json"], "unreadable_or_invalid")
            self.assertEqual(issues["bank/S07/1.npz"], "no_reference")
            self.assertNotIn("bank/S07/9.npz", issues)
