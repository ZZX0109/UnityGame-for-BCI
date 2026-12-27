"""Closed-loop C# control of a PyBullet virtual gripper over anonymous pipes.
Physics, horizontal rails, opposed load split and all scoring stay in carriage.py.
"""

import json, sys, subprocess, os
from collections import Counter
from pathlib import Path
import numpy as np
from carriage import Differential, p
import cradle, early_load
from scene import Command
from trial import ROOT, revision, dump


class Remote(Differential):
    def __init__(self, pipe, policy):
        super().__init__()
        self.pipe, self.policy = pipe, policy
        self.sent = 0

    def step(self, k, s, enc):
        if self.sent != k or len(enc) != 5:
            raise ValueError("clock")
        self.sent += 1
        self.pipe.stdin.write(",".join(map(str, [self.policy, k, *s, *enc])) + "\n")
        self.pipe.stdin.flush()
        reply = self.pipe.stdout.readline().strip().split(",")
        if len(reply) != 12 or int(reply[0]) != k:
            raise ValueError(("invalid controller output", reply))
        if self.stop and self.stop != reply[1]:
            raise ValueError("interlock")
        self.stop = reply[1]
        self.stop_tick, self.release = map(int, reply[2:4])
        y = np.asarray(reply[4:], float)
        if not np.isfinite(y).all():
            raise ValueError("nonfinite")
        self.delta = y[2]
        return Command(y[0], tuple(y[3:]), y[1])

    def correction(self, x, k):
        return self.delta


def case(pipe, seed, mode, cond, arm):
    policies = ("braked", "early", "gentle")
    idx = policies.index(arm)
    reference, controlled = [], []
    if arm == "gentle":
        original = cradle.single(seed, mode, cond, arm, reference)
        pad, _, factory, register = cradle.ARMS[arm]
    else:
        original = early_load.single(seed, mode, cond, arm, reference)
        pad, factory, register = "compact", cradle.setup, False
    ctl = Remote(pipe, idx)
    other = cradle.simulate(
        seed, mode, cond, arm, pad, lambda: ctl, factory, register, controlled
    )
    if ctl.sent != 264 or len(reference) != 264 or len(controlled) != 264:
        raise ValueError("length")
    peak = np.zeros(4)
    first = None
    for a, b in zip(reference, controlled):
        err = np.array(
            [
                np.linalg.norm(np.subtract(a[k], b[k])) * 1000
                for k in ("position", "wrist", "target")
            ]
            + [np.max(np.abs(np.subtract(a["motor_limits"], b["motor_limits"])))]
        )
        peak = np.maximum(peak, err)
        if first is None and (
            np.any(err > [1, 1, 1, 1e-4])
            or any(a[k] != b[k] for k in ("stop", "release", "active"))
        ):
            first = dict(
                k=a["k"],
                reference=[a["stop"], a["release"], a["active"]],
                candidate=[b["stop"], b["release"], b["active"]],
                errors=err,
            )
    keys = [
        "strict",
        "refuse",
        "outcome",
        "drop",
        "stop",
        "abort_tick",
        "release",
        "false_hold",
        "stable",
        "supported",
        "opened",
    ]
    diff = [k for k in keys if original[k] != other[k]]
    return dict(
        seed=seed,
        mode=mode,
        condition=cond,
        arm=arm,
        peak=peak,
        first=first,
        diff=diff,
        labels={k: original[k] for k in keys},
        cs={k: other[k] for k in keys} if diff else None,
    )


def run(dest, split):
    folder = Path(dest).resolve()
    if folder.is_relative_to(ROOT):
        raise ValueError("external")
    folder.mkdir(exist_ok=False)
    ids = {
        "dev": [116000, 116003, 110231, 104248],
        "confirm": list(range(125000, 125030)),
    }[split]
    arms = {"reduced": ["braked", "early"], "slick": ["braked", "early", "gentle"]}
    rows = []
    env = dict(os.environ, PYTHONUNBUFFERED="1")
    with subprocess.Popen(
        [sys.executable, "-B", Path(__file__).with_name("core_check.py"), "transfer"],
        stdin=subprocess.PIPE,
        stdout=subprocess.PIPE,
        text=True,
        env=env,
    ) as pipe:
        for line in pipe.stdout:
            if line.strip() == "ready":
                break
            print(line, flush=True)
        else:
            raise ValueError("no controller")
        p.connect(p.DIRECT)
        try:
            for seed in ids:
                for mode in cradle.MODES:
                    for cond, options in arms.items():
                        for arm in options:
                            r = case(pipe, seed, mode, cond, arm)
                            if r["first"] or r["diff"]:
                                print(r, flush=True)
                            rows.append(r)
                print(seed, flush=True)
        finally:
            p.disconnect()
            pipe.stdin.close()
        if pipe.wait(timeout=30):
            raise ValueError("host exited")
    failed = [r for r in rows if r["first"] or r["diff"]]
    summary = dict(
        sha=revision(),
        cmd=sys.argv,
        seeds=ids,
        cases=len(rows),
        steps=264 * len(rows),
        first=failed[:1],
        failed=len(failed),
        peak=np.max([r["peak"] for r in rows], axis=0),
        strict=Counter(
            r["condition"] + "_" + r["arm"] for r in rows if r["labels"]["strict"]
        ),
        terminals=Counter(r["labels"]["stop"] or r["labels"]["outcome"] for r in rows),
    )
    dump(folder / "parity.json", dict(summary=summary, cases=rows))
    print(summary)
    if failed:
        raise ValueError("closed-loop mismatch")


if __name__ == "__main__":
    run(*sys.argv[1:])
