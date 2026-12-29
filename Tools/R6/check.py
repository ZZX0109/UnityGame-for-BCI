import argparse
import os
import sys
import subprocess
import unittest
import csv
import re
import collections
from pathlib import Path
from trial import BASE, ROOT, DOC, dump, revision

HERE = Path(__file__).resolve().parent
ASSET = ROOT / "Assets/VirtualHand/Experiments/R6"


def require(ok, msg):
    if not ok:
        raise ValueError(msg)


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT, text=True).strip()


UNIFIED = "integration/neuralife-unified-20261228"
DUAL = "feature/exo-okr-offline"
CANDIDATE = "optimization/hands-unified-1228"
OPT_BASE = "124675aca33d347b528a9bea15e7c6fc8dc71f4b"
VERIFIED = "dd37fb1dfa4c0840642c12521e3835feb44036b8"


def verify_branch(unified):
    branch = git("branch", "--show-current")
    if unified:
        require(branch in (UNIFIED, DUAL, CANDIDATE), "integration branch")
        if branch == CANDIDATE:
            git("merge-base", "--is-ancestor", OPT_BASE, "HEAD")
        if branch in (DUAL, CANDIDATE):
            git("merge-base", "--is-ancestor", VERIFIED, "HEAD")
        git("merge-base", "--is-ancestor", "b7ca171d8aab6c891db053ed36ee9f601c17c6dd", "HEAD")
    else:
        require(branch == "r6/six-modules", "branch")


def preflight(unified=False):
    verify_branch(unified)
    for spec in [[], ["--cached"], [BASE, "HEAD"], [BASE]]:
        git("diff", "--check", *spec, *(["--", "Assets/VirtualHand/Experiments/R6*", "Tools/R6", "Docs/R6"] if unified else []))
    paths = set(
        git("diff", "--name-only", BASE).splitlines()
        + git("ls-files", "--others", "--exclude-standard").splitlines()
    )
    for p in paths:
        if unified and not p.startswith(("Tools/R6/", "Docs/R6/", "Assets/VirtualHand/Experiments/R6")):
            route = re.fullmatch(
                r"evidence/Wheelchair/(?:Docking|Indoor3)/[0-9a-f]{32}/(?:drive\.csv|events\.csv|session\.json)", p)
            if route:
                # Only byte-identical upstream regression vectors. No local driving logs.
                expected = dict(row.split() for row in (HERE / "wheelchair.blobs").read_text().splitlines())
                require(git("hash-object", "--", p) == expected.get(p), p)
            else:
                require((p == "ProjectSettings/EditorBuildSettings.asset" or p.startswith(
                    ("Assets/", "Docs/Integration/", "Docs/BCIMotorLab/", "Docs/R4Interaction/",
                     "Tools/", "Tests/", "Packages/"))) and not re.search(r"Game0[123]", p, re.I), p)
            asset = ROOT / p
            if asset.is_file():
                require(asset.suffix.lower() not in {".edf", ".gdf", ".apk", ".exe", ".key", ".keystore", ".pem", ".dll", ".dat", ".pkl"}, p)
                require(asset.stat().st_size < 100 * 1024 * 1024, p)
                require(not re.search(rb"^version https://git-lfs|-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----|gh[pousr]_[A-Za-z0-9]{32,}|sk-[A-Za-z0-9_-]{38,}", asset.read_bytes()), p)
            continue
        require(
            p == "Assets/VirtualHand/Experiments/R6.meta"
            or p.startswith(
                ("Tools/R6/", "Docs/R6/", "Assets/VirtualHand/Experiments/R6/")
            ),
            p,
        )
        f = ROOT / p
        if f.is_file():
            require(
                f.stat().st_size < 2000000
                and f.suffix
                not in [".zip", ".dat", ".hea", ".amc", ".asf", ".pkl", ".dll"],
                p,
            )
            b = f.read_bytes()
            require(
                not b.startswith(b"version https://git-lfs")
                and not re.search(
                    rb"-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----|gh[pousr]_[A-Za-z0-9]{32,}|sk-[A-Za-z0-9_-]{38,}",
                    b,
                ),
                p,
            )
    pattern = re.compile("^guid: ([0-9a-f]{32})$", re.M)
    cnt = collections.Counter(
        g
        for f in (ROOT / "Assets").rglob("*.meta")
        for g in pattern.findall(f.read_text(errors="ignore"))
    )
    for f in [ASSET, *ASSET.rglob("*")]:
        if f.suffix == ".meta":
            require(f.with_suffix("").exists(), f)
            continue
        m = Path(str(f) + ".meta")
        ids = pattern.findall(m.read_text())
        require(len(ids) == 1 and cnt[ids[0]] == 1, f)
    rows = list(csv.DictReader((DOC / "STATUS.csv").open(encoding="utf8")))
    require(
        len(rows) == 65
        and {r["ID"] for r in rows}
        == {
            f"{m}{i:02d}"
            for m in "PABCDEFXQ"
            for i in range(int(m != "P"), 6 if m in "PX" else 7 if m == "Q" else 9)
        },
        "inventory",
    )
    print(revision(), len(paths), "paths scoped, inventory and GUIDs OK", flush=True)


def environment():
    import shutil
    import importlib.metadata

    versions = {}
    for pkg in ("numpy", "scipy", "scikit-learn", "playwright", "pybullet"):
        try:
            versions[pkg] = importlib.metadata.version(pkg)
        except importlib.metadata.PackageNotFoundError:
            versions[pkg] = None
    for cmd in ("dotnet", "Unity", "blender", "chromium"):
        versions[cmd] = shutil.which(cmd)
    if os.environ.get("CHROMIUM_PATH"):
        path = Path(os.environ["CHROMIUM_PATH"])
        require(path.is_absolute() and path.is_file(), "Invalid CHROMIUM_PATH")
        versions["chromium"] = str(path)
    return versions


def real(folder, report):
    import hashlib
    import json
    import study
    import mocap

    folder = folder.resolve()
    require(not folder.is_relative_to(ROOT), "external data cache required")
    manifest = json.loads((DOC / "A/manifest.json").read_text())
    manifest.update(json.loads((DOC / "E/motion.json").read_text())["files"])
    for name, (size, sha) in manifest.items():
        f = folder / name
        require(f.is_file(), f"{name} missing. See Docs/R6/DATASETS.md")
        require(
            f.stat().st_size == size
            and hashlib.sha256(f.read_bytes()).hexdigest() == sha,
            name + " checksum",
        )
    study.run(folder, report)
    mocap.run(folder, report / "motion.json")
    for f in ["GRAB", "UCI"]:
        ref = json.loads((DOC / "A" / (f + ".json")).read_text())
        actual = json.loads((report / (f + ".json")).read_text())
        for key in ref:
            if key.startswith("["):
                require(ref[key]["test"] == actual[key]["test"], f + " regression")
    import numpy as np

    ref = json.loads((DOC / "E/motion.json").read_text())
    actual = json.loads((report / "motion.json").read_text())
    for subject in ["01", "11"]:
        require(len(actual[subject]) == 6, "masks")
        for a, b in zip(actual[subject], ref[subject]):
            for metric in (
                "world_m",
                "root_m",
                "wrist_m",
                "max_drift_m",
                "n",
                "hidden",
            ):
                require(
                    np.isclose(a[metric], b[metric], rtol=1e-7, atol=1e-9),
                    "motion regression " + metric,
                )


def main():
    ap = argparse.ArgumentParser()
    g = ap.add_mutually_exclusive_group(required=True)
    for mode in ["preflight", "integration", "all"]:
        g.add_argument("--" + mode, action="store_true")
    g.add_argument("--module", choices=list("ABCDEF"))
    g.add_argument(
        "--real", type=Path, help="external cache with UCI, GRABMyo and motion files"
    )
    ap.add_argument("--fixtures", action="store_true")
    ap.add_argument("--report", type=Path)
    ap.add_argument("--unified",action="store_true",help="Validate the integration branch with the original R6 checks")
    a = ap.parse_args()
    if a.real and a.fixtures:
        ap.error("choose real data or fixtures")
    if a.report:
        require(
            not a.report.resolve().is_relative_to(ROOT),
            "write report outside repository",
        )
        a.report.mkdir(parents=True, exist_ok=True)
    if a.real:
        if not a.report:
            ap.error("--real requires --report")
        real(a.real, a.report)
        print("13 files hashed; A and E metrics reproduced")
        return
    if a.preflight or a.all:
        preflight(a.unified)
    if a.preflight:
        return
    results = {}
    env = environment()
    not_run = [
        "Unity EditMode, PlayMode and Win64 (separate editor gate)",
        "hardware (deferred)",
        "F07 (Zenodo file access)",
        "A/E real inputs (separate --real)",
        "PyBullet rerun (separate Python 3.11)",
        "Blender export (separate command)",
    ]
    if a.all:
        print("Tools", env, flush=True)
    pattern = "test_*.py" if a.all else "test_" + (a.module or "X") + ".py"

    def flatten(suite):
        for test in suite:
            if isinstance(test, unittest.TestSuite):
                yield from flatten(test)
            else:
                yield test

    tests = {}
    for test in flatten(unittest.TestLoader().discover(str(HERE), pattern)):
        tests.setdefault(test.id(), test)
    require(tests, "zero discovery")
    groups = collections.defaultdict(list)
    for name, test in tests.items():
        groups[name.split(".")[0].removeprefix("test_")].append(test)

    class Recorded(unittest.TextTestResult):
        def __init__(self, *a, **kw):
            super().__init__(*a, **kw)
            self.subtests = []
            self.started = []
            self.passed = []

        def startTest(self, test):
            self.started.append(test.id())
            super().startTest(test)

        def addSuccess(self, test):
            self.passed.append(test.id())
            super().addSuccess(test)

        def addSubTest(self, test, subtest, err):
            self.subtests.append([subtest.id(), err is None])
            super().addSubTest(test, subtest, err)

    for m, subset in groups.items():
        result = unittest.TextTestRunner(resultclass=Recorded, verbosity=2).run(
            unittest.TestSuite(subset)
        )
        results[m] = dict(
            discovered=len(subset),
            ids=[t.id() for t in subset],
            run=result.testsRun,
            started=result.started,
            passed=result.passed,
            subtests=result.subtests,
            failed=[
                t.id()
                for t, _ in result.failures + result.errors + result.expectedFailures
            ]
            + [t.id() for t in result.unexpectedSuccesses],
            skipped=len(result.skipped),
            skip_reasons=[(t.id(), r) for t, r in result.skipped],
        )
    if a.all:
        if env["dotnet"] and not a.fixtures:
            subprocess.run(
                [sys.executable, "-B", str(HERE / "core_check.py")], check=True
            )
        else:
            not_run.append("pure C# (.NET SDK required outside fixture mode)")
        if a.report:
            from report import build

            build(a.report / "index.html", a.report / "traces")
            if env["playwright"] and env["chromium"]:
                subprocess.run(
                    [
                        sys.executable,
                        "-B",
                        str(HERE / "browser_test.py"),
                        str(a.report / "index.html"),
                        str(DOC / "A/signal.html"),
                    ],
                    check=True,
                )
            else:
                not_run.append("browser (Playwright and Chromium required)")
        else:
            not_run.append("HTML generation and browser (--report missing)")
        print("Not run by this command:", *not_run, sep="\n")
    if a.report:
        dump(
            a.report / "tests.json",
            dict(sha=revision(), tests=results, environment=env, not_run=not_run),
        )
    if any(
        r["failed"] or r["skipped"] or r["discovered"] != r["run"]
        for r in results.values()
    ):
        sys.exit(1)


if __name__ == "__main__":
    main()
