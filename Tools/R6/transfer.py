"""Single-variable counterexamples and matched coupling checks after R6.1 freeze #1."""

from pathlib import Path
import sys, random, math, csv
import numpy as np
from trial import revision, dump, ROOT
from historical import inputs, pairs, digest
import coupled, unlock, rigid
from exo import Plant, TARGETS
from body import Profile
from temporal import door
from emg import fit_fixture, synthetic, stream


def measure(s, method):
    record = []
    scene = dict(
        target="mid",
        strength=s["strength"],
        scale=s["scale"],
        offset=0.003,
        tilt=3.0,
        phase=0.4,
    )
    outcome = coupled.run(scene, method, trace=record)
    model = Plant(Profile.size(s["scale"]))
    endpoint = model.geometry(np.deg2rad(TARGETS["mid"]))[1]
    rows = []
    for frame in record[::2]:
        wrist = model.geometry(frame["q"])[1] + [s["bias"], 0.0, 0.0]
        rows.append(
            dict(
                wrist=wrist,
                error_mm=1000 * np.linalg.norm(wrist - endpoint),
                tau=frame["aid"],
                work=frame["work"][0],
                chest="fixed model",
                trunk_m=0.0,
            )
        )
    if outcome["reason"] not in ("", "endpoint"):
        raise ValueError(outcome["reason"])
    return outcome, rows


def coupled_trial(
    s,
    method="bounded",
    guide=False,
    fault="",
    regrasp=False,
    trace=None,
    brake=False,
    track_axis=False,
    smooth_move=False,
    ramp=False,
    relief=False,
    loss_tick=162,
):
    r, rows = measure(s, method)
    t = s["onset"] + math.ceil(unlock.evidence() / 20)
    events = {t: "close", 414: "open"}
    # An explicit second pulse only after a visible prompt and a new relaxation.
    prompt = None
    first = next((i for i, f in enumerate(rows) if f["error_mm"] <= 35), None)
    if guide and (first is None or t <= max(85, first + 6)):
        if first is not None:
            prompt = max(85, first + 6, t + 1)
            events.update({prompt + 1: "neutral", prompt + 11: "close"})
    v = unlock.trial(
        s,
        approach=(r, rows),
        fault=fault,
        regrasp=regrasp,
        brake=brake,
        track_axis=track_axis,
        smooth_move=smooth_move,
        ramp=ramp,
        relief=relief,
        loss_tick=loss_tick,
        trace=trace,
        guided=guide,
        signals=events,
    )
    return dict(**v, prompt=prompt, reach_success=r["ok"], reach_end_mm=r["error_mm"])


def vary():
    result = []
    for seed in [65000, 65011, 65020, 65041, 65013, 65002]:
        original = inputs(seed)
        s = dict(
            unlock.scenario(seed), strength=original["strength"], slot=original["slot"]
        )
        for name, q in [
            ("same", s),
            ("later", dict(s, onset=s["onset"] + 14)),
            ("strength", dict(s, strength=1.0)),
            ("wrist", dict(s, bias=0.04)),
        ]:
            x4, rows = unlock.reach(q)
            x5 = unlock.trial(q, approach=(x4, rows), task="X05")
            result.append(dict(seed=seed, change=name, input=q, X04=x4, X05=x5))
    return result


def faults():
    s = unlock.scenario(71004)
    choices = {}
    for f in [
        "",
        "profile",
        "single",
        "recover",
        "air",
        "loss",
        "thumb",
        "push",
        "axis",
        "behind",
        "chest",
        "early",
    ]:
        choices[f or "normal"] = unlock.trial(s, fault=f)
    choices["guided"] = unlock.trial(s, fault="early", guided=True)
    choices["regrasp"] = unlock.trial(s, fault="recover", regrasp=True)
    for fault in ("axis", "chest", "far", "cancel"):
        choices["X04_" + fault] = unlock.reach(s, fault=fault)[0]
    source = {}
    for name in ("normal", "rest", "bad", "miss"):
        r = synthetic(71004, (1, 1 if name == "rest" else 2, 1), 1000)
        if name == "bad":
            r.x[1120:1500, 2] = 0
        ev = [
            (float(r.t[i]), -1 if "stop" in z else z["decision"])
            for i, z in stream(r, fit_fixture(), True)
        ]
        source[name] = door(
            ev, offset=0.026 if name == "miss" else 0.001, expected=name != "rest"
        )
    # Direct physical drop, then a fresh grasp at the observed landing, same instance.
    b = rigid.Rigid()
    sessions = []
    for k in range(120):
        if k == 65:
            landing = np.round(b.p, 4)
        p = (
            np.array([0.0, b.rest, 0.0]) + [0.0, 0.0018 * min(30, max(0, k - 6)), 0.0]
            if k < 65
            else landing + [0.0, 0.0018 * min(30, max(0, k - 71)), 0.0]
        )
        hold = k < 38 or k >= 65
        b.step({"R": (rigid.pads(p, 0, b.r, b.kind), 1.0)} if hold else {}, hold)
        if k in (36, 38, 55, 65, 70, 112):
            sessions.append(dict(k=k, id=b.id, y=b.p[1], phase=b.phase, owner=b.owner))
    return dict(
        X=choices,
        X01=source,
        reacquire=sessions,
        transport={
            f: rigid.transport(
                rigid.setup(71004),
                "adaptive",
                0.52,
                fault=f,
                accel=1.65 if f == "accel" else 1,
            )
            for f in ("loss", "push", "eccentric", "air", "handover", "accel")
        },
        coin={
            m: rigid.rolling(71000, m, loss=range(23, 27), kind="coin")
            for m in ("manual", "hint", "plan")
        },
    )


def run(path, split):
    path = Path(path).resolve()
    if path.is_relative_to(ROOT):
        raise ValueError("outside repo")
    path.mkdir(exist_ok=False)
    if split == "diagnostic":
        dump(path / "faults.json", faults())
        dump(path / "vary.json", vary())
        return
    if split not in ("dev", "confirm"):
        raise ValueError("split")
    tab = []
    seen = (
        {digest(unlock.scenario(i)) for i in range(71000, 71020)}
        | {digest(unlock.scenario(i)) for i in range(72000, 72100)}
        if split == "confirm"
        else set()
    )
    for seed in (range(71000, 71020) if split == "dev" else range(75000, 75100)):
        s = unlock.scenario(seed)
        h = digest(s)
        if h in seen:
            raise ValueError("duplicate input")
        seen.add(h)
        m = ["need", "bounded", "prompted", "loss", "regrasp", "early", "early_guided"]
        row = [
            coupled_trial(s, "need"),
            coupled_trial(s),
            coupled_trial(s, guide=True),
            coupled_trial(s, fault="recover"),
            coupled_trial(s, fault="recover", regrasp=True),
            coupled_trial(dict(s, onset=12)),
            coupled_trial(dict(s, onset=12), guide=True),
        ]
        dump(
            path / f"XV-{seed}.json",
            dict(seed=seed, sha=revision(), s=s, input_hash=h, arms=m, rows=row),
        )
        tab.append(row)
        if len(tab) % 10 == 0:
            print(seed, flush=True)
    dump(
        path / "coupling.json",
        dict(
            sha=revision(),
            split=split,
            cmd=sys.argv,
            pairs=pairs(tab, m),
            early_prompts=sum(z[6]["prompt"] is not None for z in tab),
            prompts=sum(z[2]["prompt"] is not None for z in tab),
            reach=[sum(int(r[i]["reach_success"]) for r in tab) for i in (0, 1)],
            work=[np.mean([r[i]["aid"] for r in tab]) for i in (0, 1)],
        ),
    )


def landing(folder, confirm):
    path = Path(folder)
    path.mkdir(exist_ok=False)
    tab = []
    failures = []
    for seed in range(77000, 77100) if confirm else range(71000, 71020):
        s = unlock.scenario(seed)
        rows = [
            coupled_trial(s, fault="recover", regrasp=True, brake=b)
            for b in (False, True)
        ]
        tab.append(rows)
        if not rows[-1]["ok"]:
            failures.append([seed, rows[-1]["reason"], rows[-1]["stage"]])
        dump(
            path / f"land-{seed}.json",
            dict(seed=seed, sha=revision(), s=s, input_hash=digest(s), rows=rows),
        )
        if len(tab) % 10 == 0:
            print(seed, flush=True)
    dump(
        path / "landing.json",
        dict(sha=revision(), pairs=pairs(tab, ["old", "brake"]), failures=failures),
    )


if __name__ == "__main__":
    if sys.argv[2] in ("land-dev", "land-confirm"):
        landing(sys.argv[1], sys.argv[2] == "land-confirm")
    else:
        run(*sys.argv[1:])
