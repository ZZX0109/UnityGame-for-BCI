"""Interactive offline bench. Empty line advances a tick, JSON replaces selected inputs."""

import argparse
import uuid
import json
from pathlib import Path
import numpy as np
import fold
from trial import Trial, finite, replay
import body
import mechanism
import soft
import dexterity
import exo
import emg

NAMES = {
    "A": ["hand"],
    "B": list(mechanism.JOINTS),
    "C": ["sponge", "towel", "page", "rope", "fold"],
    "D": list(dexterity.GOAL),
    "E": ["reach"],
    "F": list(exo.TARGETS),
}


class Lab:
    def __init__(
        self,
        module,
        name=None,
        mode="need",
        material=1,
        scale=1.0,
        level=0,
        side="R",
        angle=-60,
    ):
        self.m = module
        self.name = name or NAMES[module][0]
        if self.name not in NAMES[module]:
            raise ValueError(NAMES[module])
        if (
            not finite([scale, angle])
            or side not in ("R", "L")
            or level not in range(3)
            or material not in range(3)
        ):
            raise ValueError("configuration")
        self.config = dict(
            module=module,
            name=self.name,
            mode=mode,
            material=material,
            scale=scale,
            level=level,
            side=side,
            angle=angle,
        )
        self.k = 0
        self.tr = Trial(
            module, self.name, run=uuid.uuid4().hex, condition="interactive", side=side
        )
        self.level = level
        self.finished = False
        self.side = side
        if module == "A":
            self.model = emg.fit_fixture()
            self.hand = emg.Hand(self.model)
            self.window = emg.Window()
        if module == "B":
            self.obj = mechanism.Machine(
                self.name, scale, 1 if side == "R" else -1, mechanism.Key(holder=side)
            )
            self.cmd = mechanism.commands(self.name, self.obj.sign)
        if module == "C":
            self.obj = (
                fold.Cloth()
                if self.name == "fold"
                else soft.Net(self.name, material=material)
            )
        if module == "D":
            self.obj = dexterity.Palm(
                self.name, angle if self.name == "key" else 0, side
            )
        if module == "E":
            self.obj = body.Solver(body.Profile.size(scale))
        if module == "F":
            self.obj = exo.Plant(
                body.Profile.size(scale),
                mode,
                side,
                device_side=side,
                elbow_only=self.name == "lift",
            )
            if self.name == "home":
                self.obj.q = np.deg2rad(exo.TARGETS["mid"])

    def step(self, u):
        if self.finished or self.tr.stopped:
            raise ValueError("terminal; reset")
        k = self.k
        m = self.m
        ev = ""
        reason = ""
        action = None
        pred = None
        assist = None
        observed = estimated = None
        dt = dict(A=50, B=50, C=1000 / 60, D=20, E=20, F=10)[m]
        if not isinstance(u, dict):
            raise ValueError("control object required")
        if not finite(u):
            u = {"valid": False, "invalid_numeric": True}
        if (
            u.get("session", self.tr.identity["run_id"]) != self.tr.identity["run_id"]
            or u.get("ms", k * dt) != k * dt
        ):
            u = dict(u, valid=False, stale=True)
        if not u.get("valid", True) or u.get("cancel"):
            if m == "B":
                self.obj.abort("stop")
            if m == "D":
                self.obj.abort("stop")
            if m == "E":
                self.obj.solve({})
            if m == "C":
                self.obj.clear("stop")
            if m == "F":
                self.obj.freeze("stop")
            if m == "A":
                self.hand.reset()
                self.window = emg.Window()
            return self.tr.log(
                k * dt,
                dict(control=u, config=self.config),
                "STOP",
                "cancel" if u.get("cancel") else "stale" if u.get("stale") else "loss",
            )
        if m == "A":
            label = u.get("gesture", 1 if k < 10 or k >= 30 else 2)
            block = emg.synthetic(123 + k, [label], 50).x
            if u.get("flat"):
                block[:, 2] = 0
            state = dict(closure=self.hand.closed)
            for j, x in enumerate(block):
                value = self.window.feed(k * 50 + j, x)
                if isinstance(value, str):
                    reason = value
                    self.hand.reset()
                    break
                if value is not None:
                    p, c = self.model.infer(value[None])
                    state = self.hand.apply(int(p[0]), c[0], value)
                    state["rms"] = value[:8].tolist()
                    action = state["action"]
                    pred = state["prediction"]
            self.finished = k >= 44
        elif m == "B":
            default = self.cmd[k] if k < len(self.cmd) else dict(grip=True)
            default = dict(
                default,
                side=(
                    ("L" if default.get("side") == "R" else "R")
                    if self.side == "L" and "side" in default
                    else default.get("side", self.side)
                ),
            )
            args = {**default, **u}
            ev = self.obj.step(k, **args)
            state = self.obj.state()
            action = self.obj.owner
            reason = self.obj.stop
            self.finished = self.obj.done
        elif m == "C" and self.name == "fold":
            fold.fold_step(self.obj, k, offset=u.get("offset", 0.0))
            state = dict(self.obj.state(), **self.obj.metrics())
            reason = self.obj.stop
            action = list(self.obj.pins)
            self.finished = k >= 159
            assist = "two corners"
        elif m == "C":
            args = soft.motion(self.obj, k, fold=u.get("fold", False))
            if u.get("release"):
                self.obj.pins.clear()
                args["targets"] = {}
            for key in ("depth", "center", "targets", "capsules", "palm"):
                if key in u:
                    args[key] = u[key]
            self.obj.step(**args)
            state = self.obj.state()
            reason = self.obj.stop
            action = list(self.obj.pins)
            assist = "one-way"
            self.finished = k >= 84
        elif m == "D":
            args = dexterity.input_at(
                self.name, k, self.obj.start, self.side, fault=u.get("fault", "")
            )
            if "speed" in u:
                args["pads"]["thumb"].speed = u["speed"]
            for key in (
                "move",
                "aid",
                "release",
                "table",
                "mu",
                "mass",
                "offset",
                "wrist",
                "cross",
                "support",
                "insert",
            ):
                if key in u:
                    args[key] = u[key]
            ev = self.obj.step(k, **args)
            reason = self.obj.stop
            state = self.obj.state()
            action = ev
            self.finished = k >= (23 if self.name == "button" else 31)
            state["strict"] = self.obj.score()
        elif m == "E":
            j = body.reference(self.obj.p, min(1, k / 30), u.get("route", "combined"))
            obs = {s: j[s] for s in body.MASKS[u.get("level", self.level)]}
            if "wrist" in u:
                obs["Rwrist"] = np.asarray(u["wrist"])
            state = self.obj.solve(obs)
            if state is None:
                reason = "invalid wrist"
                state = {}
            else:
                observed = list(obs)
                estimated = sorted(state["joints"].keys() - obs.keys())
                ev = "unreachable" if state["unreachable"] else "estimate"
            self.finished = k >= 30
        else:
            g, v = exo.schedule(self.obj, self.name, k, u.get("strength", 0.88))
            if "goal" in u:
                g = np.deg2rad(u["goal"])
            self.obj.step(k, g, v, stuck=u.get("jam", False))
            state = self.obj.state(
                self.obj.geometry(np.deg2rad(exo.TARGETS[self.name]))[1]
            )
            reason = self.obj.stop
            assist = self.obj.mode
            self.finished = k >= 300
        self.k += 1
        if k == 0:
            state["config"] = self.config
        state["control"] = u
        return self.tr.log(
            k * dt,
            state,
            "STOP" if reason else ev,
            reason,
            pred,
            action,
            assist,
            observed,
            estimated,
            outcome="end" if self.finished else "running",
        )


def rerun(rows):
    """Recompute a recorded session. Never feed saved state or labels to the solver."""
    expected = list(replay(rows))
    if not expected:
        raise ValueError("empty session")
    bench = Lab(**expected[0]["state"]["config"])
    bench.tr.identity["run_id"] = expected[0]["run_id"]
    for row in expected:
        actual = bench.step(row["state"]["control"])
        if any(actual[key] != row[key] for key in actual if key != "sha"):
            raise ValueError("result diverged at step " + str(row["sample_index"]))
    return bench.tr


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("module", choices=NAMES, nargs="?")
    p.add_argument("--recompute", type=Path)
    p.add_argument("name", nargs="?")
    p.add_argument("--mode", choices=exo.MODES, default="need")
    p.add_argument("--level", type=int, choices=range(3), default=0)
    p.add_argument("--material", type=int, choices=range(3), default=1)
    p.add_argument("--scale", type=float, default=1.0)
    p.add_argument("--side", choices=["L", "R"], default="R")
    p.add_argument("--angle", type=float, default=-60)
    p.add_argument("--save", type=Path)
    args = vars(p.parse_args())
    src = args.pop("recompute")
    if src:
        tr = rerun(
            json.loads(line) for line in src.read_text(encoding="utf8").splitlines()
        )
        print(
            len(tr.frames),
            "frames reproduced",
            tr.frames[-1]["outcome"],
            tr.identity["sha"],
        )
        return
    if not args["module"]:
        p.error("module or --recompute required")
    dest = args.pop("save")
    lab = Lab(**args)
    index = 0
    print(
        "Enter advances one step | JSON overrides | n 10 | auto | loss | stop | reset | quit"
    )
    while True:
        try:
            cmd = input(f"{lab.name} {lab.k}> ").strip()
        except EOFError:
            cmd = "quit"
        if cmd in ["quit", "reset"]:
            if lab.tr.frames and not lab.tr.terminal:
                lab.step({"cancel": True})
            if dest and lab.tr.frames:
                lab.tr.save(dest.with_name(dest.stem + f"-{index}.jsonl"))
            if cmd == "quit":
                break
            lab = Lab(**args)
            index += 1
            continue
        try:
            if cmd not in ("", "auto", "loss", "stop") and not cmd.startswith(
                ("n ", "{")
            ):
                raise ValueError("unknown command")
            steps = (
                int(cmd.split(maxsplit=2)[1])
                if cmd.startswith("n ")
                else 501 if cmd == "auto" else 1
            )
            if not 1 <= steps <= 501:
                raise ValueError("1..501")
            if cmd.startswith("n "):
                parts = cmd.split(maxsplit=2)
                cmd = parts[2] if len(parts) == 3 else ""
                if cmd and not cmd.startswith("{"):
                    raise ValueError("n steps [JSON]")
            u = (
                {"valid": False}
                if cmd == "loss"
                else (
                    {"cancel": True}
                    if cmd == "stop"
                    else json.loads(cmd) if cmd.startswith("{") else {}
                )
            )
            for _ in range(steps):
                f = lab.step(u)
                if lab.finished or lab.tr.stopped:
                    break
            state = {
                k: v for k, v in f["state"].items() if k not in ["particles", "joints"]
            }
            print(
                f["sample_ms"],
                f["event"],
                f["reason"],
                state,
                "RESET" if lab.finished or lab.tr.stopped else "",
            )
        except (ValueError, TypeError, IndexError, KeyError) as e:
            print("input error", e)


if __name__ == "__main__":
    main()
