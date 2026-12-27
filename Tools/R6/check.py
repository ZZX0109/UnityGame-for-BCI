import argparse, sys, subprocess, unittest, csv, re, collections, shutil
from pathlib import Path
from trial import BASE, ROOT, DOC, dump, revision

HERE = Path(__file__).resolve().parent
ASSET = ROOT / "Assets/VirtualHand/Experiments/R6"


def require(ok, msg):
    if not ok:
        raise ValueError(msg)


def git(*args):
    return subprocess.check_output(["git", *args], cwd=ROOT, text=True).strip()


def preflight():
    require(git("branch", "--show-current") == "r6/six-modules", "branch")
    for spec in [[], ["--cached"], [BASE, "HEAD"], [BASE]]:
        git("diff", "--check", *spec)
    paths = set(
        git("diff", "--name-only", BASE).splitlines()
        + git("ls-files", "--others", "--exclude-standard").splitlines()
    )
    for p in paths:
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


def main():
    ap = argparse.ArgumentParser()
    g = ap.add_mutually_exclusive_group(required=True)
    for mode in ["preflight", "integration", "all"]:
        g.add_argument("--" + mode, action="store_true")
    g.add_argument("--module", choices=list("ABCDEF"))
    ap.add_argument("--fixtures", action="store_true")
    ap.add_argument("--report", type=Path)
    a = ap.parse_args()
    if a.preflight or a.all:
        preflight()
    if a.preflight:
        return
    results = {}
    for m in "ABCDEFX" if a.all else a.module or "X":
        suite = unittest.defaultTestLoader.discover(str(HERE), pattern=f"test_{m}.py")
        n = suite.countTestCases()
        require(n > 0, "no tests " + m)
        result = unittest.TextTestRunner(verbosity=2).run(suite)
        results[m] = dict(
            discovered=n,
            run=result.testsRun,
            failed=[t.id() for t, _ in result.failures + result.errors],
            skipped=len(result.skipped),
        )
    if a.report:
        a.report.mkdir(parents=True, exist_ok=True)
        dump(a.report / "tests.json", dict(sha=revision(), tests=results))
    if any(r["failed"] for r in results.values()):
        sys.exit(1)


if __name__ == "__main__":
    main()
