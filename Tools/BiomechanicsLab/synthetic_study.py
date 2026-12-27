"""Reproducible engineering fixtures. Invented signals, never recordings."""

from itertools import product
from math import radians
from random import Random

from cue_review import METHODS, STAGES
from elbow import Arm
from interface_review import template
from sync_trials import STEP_S, STREAMS


def session(subject, condition, split, seed):
    rng = Random(seed)
    day = "2026-02-01" if split == "train" else "2026-02-02"
    sid = f"{subject}-{condition}-{day}"
    trials, features = [], []
    cues = ["close", "open"] * 6 + ["look", "switch", "cancel"] * 2
    rng.shuffle(cues)
    for i, cue in enumerate(["rest"] + cues):
        span = 600 if cue == "rest" else 10
        start = len(features)
        trials.append(dict(id=f"{sid}-{i}", cue=cue, start=start, stop=start + span))
        sign = {"open": -1, "close": 1}.get(cue, 0)
        # The last test case has conflicting features. Keep it in the denominator.
        onset = rng.randint(1, 5)
        base = rng.uniform(0.30, 0.93)
        if sign and split == "test" and i == len(cues):
            sign *= -1
        for j in range(span):
            active = sign if j >= onset else 0
            gaze = rng.uniform(0.8, 1.0) if cue != "rest" else rng.uniform(0.0, 0.15)
            scores = [gaze]
            for mean in (base, (base + 0.5) / 1.5, 0.50 if subject == "S3" else 0.77):
                scores.append(min(1.0, max(-1.0, mean * active + rng.uniform(-0.21, 0.21))))
            features.append(scores)
    n = len(features)
    events = [[f"E{j}", n * STEP_S * j / 4] for j in range(5)]
    streams = {}
    for k, name in enumerate(STREAMS):
        scale = 1 + (k - 1) * 0.000035
        offset = -0.15 - 0.02 * k
        local = [[key, (stamp - offset) / scale] for key, stamp in events]
        data = []
        for seq, values in enumerate(features):
            t = STEP_S * seq
            data.append([seq, (t - offset) / scale, t + 0.015 + k * 0.002, t + 0.065, values[k]])
        streams[name] = dict(kind=name, side=2, session=sid, events=local, packets=data)
    return dict(
        schema="cup-clocks/1",
        origin="synthetic",
        session=sid,
        subject=subject,
        side=2,
        condition=condition,
        day=day,
        split=split,
        trials=trials,
        windows=n,
        events=events,
        streams=streams,
    )


def phases():
    rows = []
    for i, stage in enumerate(STAGES):

        def marker(source, t):
            return dict(
                side=2, session="phase0", clock="aligned", quality="ok", source=source, onset_s=t
            )

        rows.append(
            dict(
                stage=stage,
                side=2,
                session="phase0",
                duration_s=1.0,
                emg=None if i == 1 else marker("rms", 0.1),
                assist=marker("command", 0.25 if i == 2 else False),
                movement=marker("readback", False if i == 0 else 0.32),
                completed=i == 2,
            )
        )
    return rows


def costs():
    return [
        dict(
            method=name,
            subject="S1",
            batch="synthetic-A",
            side=2,
            condition="attempt",
            setup_s=100 + 40 * k,
            recalibrations=k,
            attempts={"T1": True, "T2": k > 0, "T3": None if k == 2 else False},
        )
        for k, name in enumerate(METHODS)
    ]


def glove_rows():
    rows = []
    for side, size, pose, joint, revision in product(
        (1, 2),
        ("S", "M"),
        ("open", "fist", "flex", "extend"),
        ("thumb", "index", "middle", "ring", "little", "strap"),
        (1, 2),
    ):
        base = 68 if joint == "strap" else 23
        margin = (3 if size == "M" else 0) - (2 if pose in ("fist", "flex") else 0)
        extent = base + (1 if side == 2 else 0)
        rows.append(
            dict(
                side=side,
                size=size,
                joint=joint,
                pose=pose,
                prototype=f"fixture-{revision}",
                geometry_id=f"G{len(rows)}",
                source="synthetic",
                hand_extent_mm=extent,
                repeat_extent_mm=extent + (0.4 if rows else 3.0),
                glove_clearance_mm=base + margin + revision,
            )
        )
    rows[-1]["hand_extent_mm"] = None
    return rows


def wrist_trials():
    rng = Random(221)
    out = []
    for i in range(56):
        train = i < 40
        identity = f"W{i}"

        def part(instrument, **kwargs):
            return dict(
                trial_id=identity,
                side=2,
                clock="aligned",
                quality="ok",
                instrument=instrument,
                t_s=0.5,
                **kwargs,
            )

        angles = [rng.uniform(0.1, 1.5) for _ in range(5)]
        emg = [rng.uniform(0.1, 0.9) for _ in range(5)]
        wrist = rng.uniform(-0.8, 0.8)
        pads = [6 * u * (1 + 0.2 * a) + rng.uniform(-0.2, 0.2) for u, a in zip(emg, angles)]
        target = sum(pads) + rng.uniform(-1.0, 1.0)
        if i == 55:
            pads[1] = None
        out.append(
            dict(
                origin="synthetic",
                split="train" if train else "test",
                object=f"object-{i % 3 if train else 3 + i % 2}",
                shape=f"shape-{i % 4 if train else 4 + i % 2}",
                trial_id=identity,
                side=2,
                t_s=0.5,
                pose=part("joints", wrist_rad=wrist, finger_rad=angles),
                emg=part("emg", normalized=emg),
                pads=part("tips", force_n=pads),
                reference=part("external", force_n=target, independent=True),
            )
        )
    return out


def finger_prompts():
    rng = Random(803)
    rows = []
    for person in range(6):
        prompts = list(range(5)) * 10
        rng.shuffle(prompts)
        for i, f in enumerate(prompts):

            def window(signal):
                return [rng.gauss(0, 1) + signal * (k == f) for k in range(5)]

            rows.append(
                dict(
                    origin="synthetic",
                    subject=f"F{person}",
                    split="train" if person < 3 else "test",
                    prompt_id=i,
                    randomized=True,
                    finger=f,
                    pre_cue=window(0),
                    visual_only=window(0.45),
                    imagery=window(0.45 if person == 5 else 0.9),
                )
            )
    return rows


def fixtures():
    arm = Arm()
    conditions = product(("S1", "S2", "S3"), ("attempt", "imagery"), ("train", "test"))
    seats = [
        dict(
            parked=True,
            shoulders_m={"1": [0, 0.5, -0.17], "2": [0, 0.5, 0.17]},
            targets_m=dict(
                joystick=[0.30 + d, 0.24, 0.05],
                armrest=[0.2, 0.20 + d, -0.20],
                cup1=[0.4 + d, 0.30, -0.21],
                cup2=[0.45 + d, 0.3, 0],
                cup3=[0.64 + d, 0.3, 0.22],
            ),
        )
        for d in (0.0, 0.11)
    ]
    grid = dict(
        targets=[list(arm.fk(radians(v))) for v in (30, 60, 90, 120)] + [[0.5, 0]],
        support_fractions=[0.25, 0.4, 0.6, 0.8],
        reactions_n=[0, 5, 10, 26],
        payload_kg=0.5,
    )
    return dict(
        schema="engineering-study/1",
        interfaces=template(),
        origin="synthetic",
        elbow={},
        profile={},
        grid=grid,
        seats=seats,
        gloves=glove_rows(),
        prompts=finger_prompts(),
        wrist=wrist_trials(),
        phases=phases(),
        costs=costs(),
        gaze=gaze_trials(),
        sessions=[session(*group, seed=i + 301) for i, group in enumerate(conditions)],
    )


def gaze_trials():
    return [
        dict(
            subject="S1",
            source=source,
            wear=wear,
            cue=cue,
            tracked=k != 3,
            target="cup2",
            first_selected=("cup2", "cup1", None, None)[k],
            time_s=0.31 if k < 2 else None,
        )
        for source, wear, cue, k in product(
            ("raw", "highlight"), ("before", "after"), ("pick", "look", "switch"), range(4)
        )
    ]
