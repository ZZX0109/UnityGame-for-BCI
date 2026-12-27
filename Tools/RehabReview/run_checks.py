"""Run the three branches in separate trusted working trees, without Unity or network calls."""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import time
from inventory import git


def specs(grip, goose, arm):
    py = [sys.executable, "-B"]
    tests = py + ["-m", "unittest", "discover", "-v"]
    g = grip/"Tools"/"GripReview"
    game = goose/"Tools"/"GooseCove"
    bio = arm/"Tools"/"BiomechanicsLab"
    yield "review-python", grip/"Tools"/"RehabReview", tests
    yield "observation-csharp", grip/"Tools"/"RehabReview", ["bash", "check-session.sh"]
    yield "grip-python", g, tests
    yield "grip-csharp", g, ["bash", "check-core.sh"]
    yield "entry-python", goose/"Tools"/"EntryReview", tests
    yield "motor-python", arm/"Tools"/"MotorReview", tests
    yield "workshop-csharp", game, ["bash", "tests/check-workshop.sh"]
    yield "game-python", game, tests + ["-s", "tests"]
    yield "game-rules", game, ["node", "--test", *sorted(str(p.relative_to(game)) for p in
                                                      (game/"tests").glob("*.test.mjs"))]
    yield "game-models", game, py + ["pack_models.py"]
    yield "game-csharp", game, ["bash", "tests/check-core.sh"]
    yield "arm-python", bio, tests
    yield "arm-drive-csharp", bio, py + ["probe_pinch.py"]
    yield "arm-physics", bio, py + ["-c", "import mujoco,numpy;print(mujoco.__version__,numpy.__version__)"]


def classify(name, code, output):
    if code:
        return "failed"
    if name == "r4-regression":
        if (not re.search(r"\b[1-9]\d* passed", output) or "skipped=" in output
                or re.search(r"\b[1-9]\d* skipped", output) or len(re.findall(r"Ran [1-9]\d* tests?",output)) < 6):
            return "incomplete"
    if name=="observation-csharp" and not re.search(r"\b[1-9]\d* W02 session checks passed",output):
        return "incomplete"
    if name=="arm-drive-csharp":
        try:
            probe=json.loads(output)
            if (probe.get("matched_frames")!=1200 or probe.get("unity_executed") is not False
                    or not re.fullmatch(r"[a-f0-9]{64}",probe.get("drive_sha256",""))):
                return "incomplete"
        except (ValueError,TypeError,AttributeError):
            return "incomplete"
    if name == "r4-csharp" and not re.search(r"\b[1-9]\d* checks passed",output):
        return "incomplete"
    if name.endswith("-python"):
        n = re.search(r"Ran (\d+) tests?", output)
        if not n or not int(n[1]) or "skipped=" in output or "expected failures=" in output:
            return "incomplete"
    if name == "game-rules":
        n = re.search(r"tests (\d+)\s*$", output, re.M)
        if not n or not int(n[1]) or re.search(r"(?:skipped|todo) [1-9]", output):
            return "incomplete"
    return "passed"


def run(name, folder, command, timeout):
    start = time.monotonic()
    try:
        p = subprocess.run(command, cwd=folder, capture_output=True, text=True, errors="replace",
                           timeout=timeout, env={**os.environ, "NO_COLOR": "1", "DOTNET_NOLOGO": "1",
                                                "DOTNET_CLI_TELEMETRY_OPTOUT": "1"})
        message = p.stdout + p.stderr
        status = classify(name, p.returncode, message)
    except (OSError, subprocess.TimeoutExpired) as exc:
        message, status = str(exc), "incomplete"
    print(f"\n[{name}] {status}\n{message}", flush=True)
    return dict(name=name, status=status, seconds=round(time.monotonic()-start, 3))


def gate(results, r4):
    missing = ["unity", "windows", "pico", "hardware"]
    if not r4:
        missing += ["r4"]
    complete = bool(results) and all(r["status"] == "passed" for r in results)
    return dict(notRun=missing, offlinePassed=complete, releaseBlocked=bool(missing) or not complete)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--grip", type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument("--goose", type=Path, required=True)
    parser.add_argument("--arm", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True, help="new summary JSON file")
    parser.add_argument("--timeout", type=int, default=120, help="per check, in seconds")
    parser.add_argument("--r4", type=Path, help="Optional independent R4 checkout")
    parser.add_argument("--r4-python", default=sys.executable, help="Interpreter for R4 dependencies")
    parser.add_argument("--urdf", type=Path, help="Pinned right-hand URDF for the R4 tests")
    args = parser.parse_args()
    if bool(args.r4) != bool(args.urdf):
        parser.error("supply --r4 and --urdf together")
    if args.out.exists() or args.timeout <= 0:
        parser.error("choose a new file and positive timeout")
    work = [p.resolve() for p in (args.grip, args.goose, args.arm)]
    tasks = list(specs(*work))
    if args.r4:
        work.append(args.r4.resolve())
        tasks.extend([("r4-regression", work[-1], [args.r4_python,"-B","Tools/BCIMotorLab/regression.py",
                                                   "--urdf",str(args.urdf.resolve())]),
                      ("r4-csharp", work[-1], [args.r4_python,"-B","Tools/BCIMotorLab/run_csharp.py"])])
    revisions = {}
    for label, root in zip(("grip","goose","arm","r4"),work):
        try:
            revisions[label] = dict(commit=git(root,"rev-parse","HEAD"),
                                    dirty=bool(git(root,"status","--porcelain")))
        except (OSError,subprocess.CalledProcessError):
            revisions[label] = None
    results = [run(*task, args.timeout) for task in tasks]
    state = gate(results, args.r4)
    with args.out.open("x", encoding="utf-8") as output:
        json.dump(dict(schema="rehab-checks/1", results=results, revisions=revisions,
                       seeds={"protocolExample":107, "r4Demo":42}, **state), output, indent=2)
    return 0 if all(r["status"] == "passed" for r in results) else 1


if __name__ == "__main__":
    sys.exit(main())
