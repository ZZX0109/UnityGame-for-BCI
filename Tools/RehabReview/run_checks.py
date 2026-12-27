"""Run the three branches in separate trusted working trees, without Unity or network calls."""
import argparse
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import time


def specs(grip, goose, arm):
    py = [sys.executable, "-B"]
    tests = py + ["-m", "unittest", "discover", "-v"]
    g = grip/"Tools"/"GripReview"
    game = goose/"Tools"/"GooseCove"
    bio = arm/"Tools"/"BiomechanicsLab"
    yield "review-python", grip/"Tools"/"RehabReview", tests
    yield "grip-python", g, tests
    yield "grip-csharp", g, ["bash", "check-core.sh"]
    yield "game-python", game, tests + ["-s", "tests"]
    yield "game-rules", game, ["node", "--test", *sorted(str(p.relative_to(game)) for p in
                                                      (game/"tests").glob("*.test.mjs"))]
    yield "game-models", game, py + ["pack_models.py"]
    yield "game-csharp", game, ["bash", "tests/check-core.sh"]
    yield "arm-python", bio, tests
    yield "arm-physics", bio, py + ["-c", "import mujoco,numpy;print(mujoco.__version__,numpy.__version__)"]


def classify(name, code, output):
    if code:
        return "failed"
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


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--grip", type=Path, default=Path(__file__).resolve().parents[2])
    parser.add_argument("--goose", type=Path, required=True)
    parser.add_argument("--arm", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True, help="new summary JSON file")
    parser.add_argument("--timeout", type=int, default=120, help="per check, in seconds")
    args = parser.parse_args()
    if args.out.exists() or args.timeout <= 0:
        parser.error("choose a new file and positive timeout")
    work = [p.resolve() for p in (args.grip, args.goose, args.arm)]
    results = [run(*task, args.timeout) for task in specs(*work)]
    with args.out.open("x", encoding="utf-8") as output:
        json.dump(dict(schema="rehab-checks/1", results=results), output, indent=2)
    return 0 if all(r["status"] == "passed" for r in results) else 1


if __name__ == "__main__":
    sys.exit(main())
