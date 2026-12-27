"""Offline CLI. Reports are new directories outside the source tree."""

import argparse, sys
from pathlib import Path
from trial import ROOT, dump, revision
from historical import inputs, execute, archived
import unlock


def folder(name):
    path = Path(name).resolve()
    if path.is_relative_to(ROOT):
        raise ValueError("reports must stay outside repository")
    path.mkdir(parents=True, exist_ok=False)
    return path


def replay(a, path):
    row = archived(a.seed)
    for old in (True, False):
        tr = execute(row, a.task.lower(), old)
        dump(
            path / ("control.json" if old else "experiment.json"),
            dict(sha=revision(), inputs=inputs(a.seed), frames=tr.frames, source=row),
        )
        last = tr.frames[-1]
        print(last["outcome"], last["reason"], last["sample_ms"])


def demo(a, path):
    signals = None
    stream = "synthetic"
    if a.source == "grabmyo":
        from temporal import licensed_events, confirmed, monitored, door

        if not a.data:
            raise ValueError("--data must point to authorized GRABMyo records")
        samples = licensed_events(a.data, a.person, a.calibrated, a.rest)
        stream = f"GRABMyo p{a.person} day2 rest={a.rest} day1_calibration={a.calibrated} / monitored / scripted wrist and release"
        print(stream)
        if a.task == "X01":
            result = door(confirmed(samples), expected=not a.rest)
            if path:
                dump(
                    path / "door.json",
                    dict(sha=revision(), source=stream, result=result),
                )
            print(result)
            return
        signals = monitored(samples, pickup=a.pickup_ui)
        if a.pickup_ui:
            stream += " / isolated pick, UI open at 6200 ms"
            print("Isolated pick only. Scripted open at 6200 ms.")
        print("No signal extension at EOF. Synthetic early/retry disabled.")
    if a.task not in ("X05", "X02", "X05_key_unlock"):
        raise ValueError("other tasks: use lab.py")
    n = 0
    print(
        "Enter/run, off, on, push, thumb, early, retry, recover, regrasp, open, stop [tick], reset, quit"
    )
    policy = "both"
    for line in sys.stdin:
        command, _, value = line.strip().partition(" ")
        if command == "quit":
            return
        if command == "reset":
            policy = "both"
            continue
        if command not in (
            "",
            "run",
            "on",
            "off",
            "push",
            "thumb",
            "early",
            "retry",
            "open",
            "stop",
            "loss",
            "single",
            "profile",
            "recover",
            "regrasp",
        ):
            print("unknown command")
            continue
        if signals is not None and command in ("early", "retry"):
            print("recording timing is fixed")
            continue
        if command in ("off", "on"):
            policy = "none" if command == "off" else "both"
        t = []
        s = unlock.scenario(a.seed)
        approach = None
        if a.coupled:
            from transfer import measure

            method = (
                ("settle" if a.settle else "trim" if a.trim else "bounded")
                if policy != "none"
                else "none"
            )
            approach = measure(s, method)
        v = unlock.trial(
            s,
            policy,
            policy != "none",
            a.task,
            (
                "early"
                if command == "retry"
                else "recover" if command == "regrasp" else command
            ),
            t,
            cancel=int(value or 180) if command == "stop" else -1,
            signals=signals,
            stream_id=stream,
            approach=approach,
            brake=a.coupled,
            track_axis=a.track_axis,
            smooth_move=a.ease,
            ramp=a.ramp,
            relief=a.relief,
            loss_tick=a.loss_tick,
            regrasp=command == "regrasp",
            guided=command == "retry",
            force_open=int(value or 165) if command == "open" else -1,
        )
        n += 1
        if path:
            dump(
                path / f"run-{n}.json",
                dict(
                    schema="r6.trial/1",
                    sha=revision(),
                    source=stream,
                    coupled=a.coupled,
                    trim=a.trim,
                    settle=a.settle,
                    command=command,
                    argument=value,
                    track_axis=a.track_axis,
                    smooth_move=a.ease,
                    ramp=a.ramp,
                    relief=a.relief,
                    loss_tick=a.loss_tick,
                    policy=policy,
                    seed=a.seed,
                    inputs=s,
                    frames=t,
                    result=v,
                ),
            )
        print(n, policy, v["stage"], v["reason"] or "success", v["entries"], flush=True)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("command", choices=["demo", "compare", "parity", "replay"])
    p.add_argument("--seed", type=int, default=71004)
    p.add_argument("--source", choices=["synthetic", "grabmyo"], default="synthetic")
    p.add_argument("--data")
    p.add_argument("--person", type=int, choices=range(2, 7), default=2)
    p.add_argument("--rest", action="store_true")
    p.add_argument("--calibrated", action="store_true")
    p.add_argument("--task", default="X05_key_unlock")
    p.add_argument("--report")
    p.add_argument("--config")
    p.add_argument("--coupled", action="store_true")
    p.add_argument(
        "--trim",
        action="store_true",
        help="coupled reach with bounded integral correction",
    )
    p.add_argument(
        "--track-axis",
        action="store_true",
        help="maintain tip centring only in engagement",
    )
    p.add_argument(
        "--net", action="store_true", help="ReLU parity with synthetic weights"
    )
    p.add_argument(
        "--ease", action="store_true", help="ease hand motion at ends of translation"
    )
    p.add_argument(
        "--settle", action="store_true", help="delay bias until goal is stationary"
    )
    p.add_argument(
        "--loss-tick",
        default=162,
        type=int,
        help="missing thumb tick in recover/regrasp",
    )
    p.add_argument(
        "--ramp", action="store_true", help="four-step hand acceleration on translation"
    )
    p.add_argument(
        "--relief", action="store_true", help="reduce indentation of loaded pads"
    )
    p.add_argument(
        "--pickup-ui",
        action="store_true",
        help="separate 6.2 s scripted release for monitored pickup only",
    )
    a = p.parse_args()
    if a.pickup_ui and (
        a.source != "grabmyo" or a.task != "X05" or a.command != "demo"
    ):
        p.error("--pickup-ui requires demo --task X05 --source grabmyo")
    if a.ramp and a.ease:
        p.error("--ramp and --ease are exclusive")
    if a.net and a.command != "parity":
        p.error("--net requires parity")
    if not 0 <= a.loss_tick < 441:
        p.error("loss tick outside scene")
    if a.settle and (a.trim or not a.coupled):
        p.error("settle requires coupled and excludes trim")
    if a.trim and not a.coupled:
        p.error("--trim requires --coupled")
    if (
        a.trim
        or a.track_axis
        or a.settle
        or a.ease
        or a.ramp
        or a.relief
        or a.loss_tick != 162
    ) and a.command != "demo":
        p.error("assistance options require demo")
    if a.source == "grabmyo" and a.command != "demo":
        p.error("GRABMyo is only available in demo")
    if a.source == "synthetic" and (a.rest or a.calibrated or a.data):
        p.error("set --source grabmyo for recorded data")
    if not a.report and a.command != "demo":
        p.error("provide --report")
    path = folder(a.report) if a.report else None
    if a.command == "replay":
        return replay(a, path)
    if a.command == "demo":
        return demo(a, path)
    if a.command == "parity":
        from parity import run

        return run(path, net=a.net)
    from bench import compare

    compare(path, Path(a.config))


if __name__ == "__main__":
    main()
