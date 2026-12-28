"""Verify evidence shape, provenance and scoring, including negative results."""

import unittest
import csv
import json
from trial import ROOT, DOC, finite
from paired import compare
from check import ASSET


class Evidence(unittest.TestCase):
    def test_budgets(self):
        for folder, start in [("pairs", 62000), ("confirm", 63000)]:
            for phase, n in [("dev", 20), ("test", 100)]:
                files = list((DOC / folder).glob(phase + "-*.json"))
                self.assertEqual(len(files), 11)
                for f in files:
                    v = json.loads(f.read_text())
                    self.assertEqual(len(v["rows"]), n)
                    self.assertEqual(v["summary"], compare(v["rows"]))
                    self.assertTrue(finite(v))
                    if phase == "test":
                        self.assertEqual(v["first_seed"], start)
        for name, n in [("dev", 20), ("test", 100)]:
            self.assertEqual(
                len(json.loads((DOC / "C" / (name + ".json")).read_text())["pairs"]), n
            )
            with (DOC / "D" / (name + ".csv")).open() as f:
                rows = list(csv.DictReader(f))
            self.assertEqual(len(rows), 12 * n)
            for a, b in zip(rows[::2], rows[1::2]):
                for key in (
                    "seed",
                    "mass_g",
                    "mu",
                    "width_mm",
                    "mode",
                    "shape",
                    "condition",
                ):
                    self.assertEqual(a[key], b[key])
                self.assertEqual((a["arm"], b["arm"]), ("original", "adaptive"))
                self.assertFalse(b["stop"] and int(b["accepted"]))

    def test_source(self):
        a = json.loads((DOC / "A/UCI.json").read_text())
        self.assertEqual(len(a["stats"]), 72)
        self.assertEqual(a["without7"], 34)
        for key in ["[1, 2]", "[1, 2, 3, 4, 5, 6, 7]"]:
            for row in a[key]["test"].values():
                cm = row["confusion_true_by_prediction_reject_first"]
                self.assertEqual(sum(sum(x) for x in cm), row["windows"])
                self.assertEqual(sum(x[0] for x in cm), row["rejected"])
                self.assertEqual(row["subjects"], 6)
        self.assertTrue(
            (ROOT / "ProjectSettings/ProjectVersion.txt")
            .read_text()
            .startswith("m_EditorVersion: 2022.3.62f3c1")
        )
        names = {
            json.loads(f.read_text(encoding="utf-8-sig"))["name"]
            for f in (ROOT / "Assets/VirtualHand/Experiments").rglob("*.asmdef")
        }
        # The optical adapter spans the runtime and the embedded core package.
        # Verify both concrete definitions, not a string exception to the graph.
        runtime = ROOT / "Assets/VirtualHand/Scripts/VirtualHand.Runtime.asmdef"
        core = ROOT / (
            "Packages/com.neuralife.upper-limb-core/Runtime/"
            "Neuralife.UpperLimb.Core.asmdef"
        )
        for path in (runtime, core):
            spec = json.loads(path.read_text(encoding="utf-8-sig"))
            self.assertNotIn(spec["name"], names)
            self.assertFalse(spec["includePlatforms"])
            self.assertFalse(spec["excludePlatforms"])
            names.add(spec["name"])
        dependencies = json.loads(runtime.read_text(encoding="utf-8-sig"))["references"]
        self.assertIn(json.loads(core.read_text(encoding="utf-8-sig"))["name"], dependencies)
        # The unified builder isolates desktop XR startup via Unity's package.
        # Check installed definitions and the lock, never whitelist missing names.
        packages = ROOT / "Packages"
        package = "com.unity.xr.management"
        version = json.loads((packages / "manifest.json").read_text())["dependencies"][package]
        lock = json.loads((packages / "packages-lock.json").read_text())["dependencies"][package]
        self.assertEqual((lock["version"], lock["depth"]), (version, 0))
        cache = ROOT / "Library/PackageCache" / f"{package}@{version}"
        self.assertTrue(cache.is_dir(), "Resolve locked packages in Unity before --all")
        metadata = json.loads((cache / "package.json").read_text(encoding="utf-8-sig"))
        self.assertEqual((metadata["name"], metadata["version"]), (package, version))
        for folder, assembly, platforms in (
            ("Runtime", "Unity.XR.Management", []),
            ("Editor", "Unity.XR.Management.Editor", ["Editor"]),
        ):
            definition = cache / folder / (assembly + ".asmdef")
            spec = json.loads(definition.read_text(encoding="utf-8-sig"))
            self.assertEqual(spec["name"], assembly)
            self.assertEqual(spec["includePlatforms"], platforms)
            self.assertFalse(spec["excludePlatforms"])
            self.assertNotIn(assembly, names)
            names.add(assembly)
            if platforms:
                self.assertIn("Unity.XR.Management", spec["references"])
        for f in ASSET.rglob("*.asmdef"):
            for dep in json.loads(f.read_text())["references"]:
                self.assertTrue(
                    dep in names
                    or dep in ["UnityEngine.TestRunner", "UnityEditor.TestRunner"],
                    f"{f} references missing assembly {dep}",
                )
        for f in ASSET.rglob("*.cs"):
            self.assertNotRegex(
                f.read_text(),
                r"SerialPort|System.Net|DllImport|UnityWebRequest|SendHaptic",
            )

    def test_chain_denominators(self):
        for split, seeds in [("dev", range(200, 220)), ("test", range(65000, 65100))]:
            rows = [
                r
                for f in sorted((DOC / "X").glob(split + "-*.json"))
                for r in json.loads(f.read_text())["rows"]
            ]
            self.assertEqual([r["seed"] for r in rows], list(seeds))
            for r in rows:
                for k in ("x01", "x02", "x03", "x04", "x05"):
                    self.assertEqual(len(r[k]), 2)
                    for v in r[k]:
                        self.assertFalse(v["stop"] and v["ok"])
                        if v["ok"] and k == "x02":
                            self.assertTrue(v["regrasp"] and v["insert"])
                        if v["ok"] and k == "x03":
                            self.assertTrue(v["cut"])
                        if v["ok"] and k == "x05":
                            self.assertEqual(
                                set(v["phases"]),
                                {"reach", "grip", "roll", "release", "done"},
                            )
