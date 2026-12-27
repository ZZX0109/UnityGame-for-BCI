"""Offline paired study. No device, Unity or service calls. Train once; reset on every stream."""

import argparse
import csv
import hashlib
import json
import os
import subprocess
import sys
import tempfile
from concurrent.futures import ProcessPoolExecutor
from multiprocessing import get_context
from pathlib import Path

for key in (
    "OPENBLAS_NUM_THREADS",
    "MKL_NUM_THREADS",
    "OMP_NUM_THREADS",
    "DOTNET_PROCESSOR_COUNT",
):
    os.environ[key] = "1"

HERE = Path(__file__).resolve().parent
LAB = HERE.parent / "IntentLab"
sys.path.insert(0, str(LAB))
import evaluate


def setup(repo, work):
    evaluate.stage(repo, work)
    (work / "Bench.cs").write_bytes((HERE / "Replay.cs.in").read_bytes())
    subprocess.run(["dotnet", "build", "--nologo", "-v:q"], cwd=work, check=True)


def conditions(cohort, i):
    from cohorts import negative, nuisance, paired

    if cohort == "negative":
        yield from negative(i)
    else:
        grip, rest = paired(
            i, shifted=cohort in ("jitter", "drift"), drift_source=cohort == "drift"
        )
        for kind, case in [("grip", grip), ("idle", rest)]:
            yield kind, nuisance(case, i) if cohort == "drift" else case


def decode_job(job):
    from estimator import MODES

    cohort, identity = job
    return decode_cases(cohort, identity, conditions(cohort, identity), WEIGHTS, MODES)


def decode_cases(cohort, identity, cases, weights, modes):
    from estimator import predict

    decoded = []
    for kind, case in cases:
        for mode in modes:
            packets, log = predict(weights, mode, case.samples, case.valid)
            if packets[-1]["reason"] != "end":
                raise ValueError("unexpected termination")
            # No annotation enters the motor stream. Truth and independent identifiers
            # are evaluated here and in Python after C# has processed the packets.
            decisions = [p for p in packets if p["decision"]]
            truth = [case.truth(p["tMs"]) for p in decisions]
            letters = {"CLOSE": "C", "OPEN": "O", "REST": "R", "REJECT": "?"}
            commands = "".join(letters[p["command"]] for p in decisions)
            if len(commands) < 26:
                raise ValueError("too few decisions")
            info = {
                "cohort": cohort,
                "seed": identity,
                "kind": kind,
                "model": mode,
                "commands": commands,
                "reference": "".join(letters[y] for y in truth),
                "close_start": case.close[0],
                "close_end": case.close[1],
                "open_start": case.opened[0],
                "open_end": case.opened[1],
                "score_changes": sum(x != y for x, _, y, _ in log),
                "raw_below_filtered_above": sum(a < 0.6 <= b for _, a, _, b in log),
                "filtered_below_raw_above": sum(b < 0.6 <= a for _, a, _, b in log),
            }
            decoded.append(
                (info, json.dumps(packets, separators=(",", ":"), allow_nan=False))
            )
    return decoded


def score(info, arm, out, offset):
    at = out["actions"]
    placed = out["status"] == "placed"

    def valid(k, ms):
        name = "open" if k % 2 else "close"
        return info[name + "_start"] < ms <= info[name + "_end"]

    wrong = sum(not valid(k, ms) for k, ms in enumerate(at))
    correct = placed and len(at) == 2 and not wrong and info["kind"] == "grip"
    if correct:
        reason = "strict"
    elif placed:
        reason = "placed_wrong"
    elif out["status"] == "rejected_during_grip":
        reason = "held_reject"
    elif not at:
        reason = "no_close"
    elif out["firstContact"] is None:
        reason = "miss"
    else:
        reason = "unfinished"
    return dict(
        **info,
        arm=arm,
        offset_mm=offset,
        outcome=reason,
        strict=int(correct),
        placed=int(placed),
        wrong_actions=wrong,
        actions_ms="|".join(map(str, at)),
        contact_ms=out["firstContact"],
        release_ms=out["firstRelease"],
        halt_ms=out["halt"],
        decisions=out["decisions"],
        rejects=out["rejects"],
    )


def batches(jobs, work, workers, destination, run_job=decode_job):
    # Workers inherit fitted, read-only weights. Every stream receives fresh filter state.
    runner = ["dotnet", str(work / "bin/Debug/net8.0/Bench.dll")]
    with ProcessPoolExecutor(
        max_workers=workers, mp_context=get_context("fork")
    ) as pool:
        # Start workers before opening the runner pipe. A fork must not inherit
        # a duplicate writer which keeps the child waiting for EOF on shutdown.
        results = pool.map(run_job, jobs)
        with (
            subprocess.Popen(
                runner,
                stdin=subprocess.PIPE,
                stdout=subprocess.PIPE,
                text=True,
                bufsize=1,
            ) as proc,
            destination.open("w", newline="", encoding="utf8") as f,
        ):
            writer = None
            for idx, items in enumerate(results, 1):
                for info, packets in items:
                    proc.stdin.write(str(info["seed"]) + "\t" + packets + "\n")
                    reply = proc.stdout.readline()
                    if not reply:
                        raise RuntimeError("missing C# trial result")
                    both = json.loads(reply)
                    for arm in ("off", "fixed50"):
                        row = score(info, arm, both[arm], both["offset"])
                        if writer is None:
                            writer = csv.DictWriter(f, list(row), lineterminator="\n")
                            writer.writeheader()
                        writer.writerow(row)
                if idx % 100 == 0 or idx == len(jobs):
                    print(idx, "/", len(jobs), info["cohort"], flush=True)
                    f.flush()
            proc.stdin.close()
            if proc.wait() != 0:
                raise RuntimeError("C# runner")


def main():
    global WEIGHTS
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("repository", type=Path)
    ap.add_argument("output", type=Path)
    ap.add_argument("--workers", type=int, choices=[1, 2, 3], default=2)
    ap.add_argument(
        "--quick", action="store_true", help="short diagnostic only, no inference"
    )
    ap.add_argument(
        "--cohort",
        choices=["old", "new", "jitter", "drift", "negative"],
        action="append",
    )
    opt = ap.parse_args()
    opt.output.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="r52-") as path:
        work = Path(path)
        setup(opt.repository, work)
        import cohorts as c
        import signals
        from estimator import fit

        # Exact recovery of all original 48 waveforms and their matched idle controls.
        for i in c.OLD:
            for name, trial in zip(("grip", "rest"), c.paired(i)):
                old, mask, _ = signals.stream(i, duration_test=name)
                if not c.np.array_equal(
                    old[750:2300], trial.samples
                ) or not c.np.array_equal(mask[750:2300], trial.valid):
                    raise ValueError("baseline waveform mismatch")
        print("Matched 96 historical inputs. Training from synthetic data.", flush=True)
        WEIGHTS = fit()
        cohorts = {
            "old": c.OLD,
            "new": c.FRESH,
            "jitter": c.SHIFT,
            "drift": c.SHIFT,
            "negative": c.CONTROL,
        }
        jobs = [
            (k, i)
            for k, ids in cohorts.items()
            if not opt.cohort or k in opt.cohort
            for i in (ids[:2] if opt.quick else ids)
        ]
        path = opt.output / (
            "canary.csv" if opt.quick else "part.csv" if opt.cohort else "trials.csv"
        )
        batches(jobs, work, opt.workers, path)
        print("sha256", hashlib.sha256(path.read_bytes()).hexdigest(), flush=True)


if __name__ == "__main__":
    main()
