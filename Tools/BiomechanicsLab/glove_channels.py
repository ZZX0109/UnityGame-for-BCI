"""B01, B03, B04, B06. Offline glove fixtures. No transport or command interfaces."""

import argparse
import json
from pathlib import Path
from statistics import mean

from elbow import number
from fit_replay import FINGERS
from sync_trials import index

DIMENSIONS = ("palm_width", "strap_length", "strap_width", "wrist_circumference", *FINGERS)
ROLES = ("target", "echo", "sensor", "estimated", "missing")
CLOCK = "bench.s"
STALE_S = 0.100


def template():
    return dict(
        schema="glove-bench/1",
        origin="blank",
        repeat_limit_mm=2.0,
        hands=[
            dict(
                side=s,
                size=None,
                batch=None,
                prototype=None,
                revision=None,
                photo_index=None,
                dimensions_mm={k: dict(value=None, repeat=None, source=None) for k in DIMENSIONS},
            )
            for s in (1, 2)
        ],
        channels=[
            dict(
                side=s,
                finger=f,
                joint="flexion",
                role="missing",
                instrument=None,
                clock=None,
                unit=None,
                samples=[],
            )
            for s in (1, 2)
            for f in FINGERS
        ],
    )


def check_size(hand, tolerance):
    if number(tolerance, "repeat_limit_mm") < 0:
        raise ValueError("negative repeat tolerance")
    if set(hand["dimensions_mm"]) != set(DIMENSIONS):
        raise ValueError("retain missing dimensions as null")
    missing, review, unconfirmed = [], [], []
    for k, r in hand["dimensions_mm"].items():
        a, b = r["value"], r["repeat"]
        if a is None:
            if b is not None:
                raise ValueError("repeat without first measurement")
            missing.append(k)
            continue
        if not isinstance(r["source"], str) or not r["source"].strip():
            raise ValueError("missing measurement source")
        if not 0 < number(a, k) <= 1000 or (b is not None and not 0 < number(b, k) <= 1000):
            raise ValueError("check mm units")
        if b is None:
            unconfirmed.append(k)
        elif abs(a - b) > tolerance:
            review.append(k)
    metadata = [k for k in ("size", "batch", "prototype", "revision", "photo_index") if not hand.get(k)]
    return dict(
        side=hand["side"],
        missing=missing,
        repeat_missing=unconfirmed,
        repeat_review=review,
        missing_metadata=metadata,
        ready=not any((metadata, missing, review, unconfirmed)),
    )


def calibrate(channel):
    """Only independent synchronized angular readings. Same held-out poses before/after."""
    if channel["role"] != "sensor":
        return dict(reason=channel["role"], calibration=None)
    if not channel["instrument"] or channel["clock"] != CLOCK or channel["unit"] != "deg":
        return dict(reason="instrument_clock_or_unit", calibration=None)
    pairs = {k: {} for k in ("fit", "before", "redon")}
    last = -1.0
    reference_id = None
    for sample in channel["samples"]:
        ref = sample["reference"]
        phase = sample["phase"]
        if phase not in pairs or sample["pose"] in pairs[phase] or not sample["pose"]:
            raise ValueError("duplicate or unknown posture")
        if ref is None or sample["deg"] is None or ref["deg"] is None:
            return dict(reason="missing_reading", calibration=None)
        t = number(sample["time_s"], "time_s")
        if (
            t < 0
            or t <= last
            or sample["clock"] != CLOCK
            or ref["clock"] != CLOCK
            or number(ref["time_s"], "reference time") != t
            or sample["quality"] != "ok"
            or ref["quality"] != "ok"
            or sample["role"] != "sensor"
            or sample["instrument"] != channel["instrument"]
            or not ref["instrument"]
            or ref["instrument"] == channel["instrument"]
            or ref["independent"] is not True
            or (reference_id and reference_id != ref["instrument"])
            or any(
                index(r["side"], "side") != channel["side"]
                or r["finger"] != channel["finger"]
                or r["joint"] != channel["joint"]
                or r["unit"] != "deg"
                for r in (sample, ref)
            )
        ):
            return dict(reason="invalid_pair", calibration=None)
        last = t
        reference_id = ref["instrument"]
        p = (number(sample["deg"], "readback"), number(ref["deg"], "reference"))
        if any(abs(v) > 360 for v in p):
            raise ValueError("check angle units")
        pairs[phase][sample["pose"]] = p
    train, before, redon = pairs.values()
    if train.keys() & (before.keys() | redon.keys()):
        raise ValueError("held pose also used in calibration")
    if len(train) < 2 or len(before) < 2 or before.keys() != redon.keys():
        return dict(reason="incomplete_holdout", calibration=None)
    x, y = zip(*train.values())
    if set(y) & {v[1] for p in (before, redon) for v in p.values()}:
        raise ValueError("external angle reused from calibration")
    mx, my = mean(x), mean(y)
    variance = sum((v - mx) ** 2 for v in x)
    if variance < 1e-8 or max(y) - min(y) < 1e-6:
        return dict(reason="insufficient_span", calibration=None)
    slope = sum((a - mx) * (b - my) for a, b in train.values()) / variance
    offset = my - mx * slope

    def errors(data):
        return {k: slope * a + offset - b for k, (a, b) in data.items()}

    first, second = errors(before), errors(redon)
    drift = {k: second[k] - first[k] for k in first}
    return dict(
        reason=None,
        calibration=dict(
            slope=slope,
            offset_deg=offset,
            before_mae_deg=mean(map(abs, first.values())),
            redon_mae_deg=mean(map(abs, second.values())),
            drift_deg=drift,
            max_abs_drift_deg=max(map(abs, drift.values())),
        ),
    )


def audit(doc):
    if doc["schema"] != "glove-bench/1" or doc["origin"] not in ("blank", "synthetic"):
        raise ValueError("offline blanks and synthetic fixtures only")
    if sorted(index(h["side"], "side") for h in doc["hands"]) != [1, 2]:
        raise ValueError("one hand record per side")
    checks = [check_size(h, doc["repeat_limit_mm"]) for h in doc["hands"]]
    out, seen = [], set()
    for ch in doc["channels"]:
        identity = index(ch["side"], "side"), ch["finger"], ch["joint"]
        if (
            identity in seen
            or identity[0] not in (1, 2)
            or identity[1] not in FINGERS
            or not identity[2]
            or ch["role"] not in ROLES
        ):
            raise ValueError("invalid channel identity or role")
        seen.add(identity)
        out.append(
            dict(
                side=identity[0],
                finger=identity[1],
                joint=identity[2],
                role=ch["role"],
                **calibrate(ch),
            )
        )
    if not all((s, f, "flexion") in seen for s in (1, 2) for f in FINGERS):
        raise ValueError("retain unsupported channels as missing")
    return dict(sizes=checks, channels=out, output_enabled=False)


def replay(events, side):
    """A fault invalidates the epoch. Reconnect + explicit confirmation + new sample."""
    if index(side, "side") not in (1, 2):
        raise ValueError("invalid side")
    mode, epoch, seq, received, captured = "offline", -1, -1, -1.0, -1.0
    rows = []
    for event in events:
        typ = event["kind"]
        e = index(event["epoch"], "epoch")
        t = number(event["received_s"], "received_s")
        reason = None
        value = None
        if index(event["side"], "side") != side:
            reason = "wrong_side"
        elif t < 0 or t < received:
            reason = "clock_reversal"
        elif typ == "connect" and e > epoch:
            mode, epoch, seq, captured = "pending", e, -1, t
        elif typ == "disconnect":
            reason = "disconnected"
        elif e != epoch or mode == "offline":
            reason = "invalid_epoch"
        elif typ == "confirm" and mode == "pending":
            mode, captured = "confirmed", t
        elif typ == "sample" and mode == "confirmed":
            stamp = number(event["captured_s"], "captured_s")
            current = index(event["seq"], "seq")
            if (
                event["role"] != "sensor"
                or event["clock"] != CLOCK
                or event["quality"] != "ok"
                or event["deg"] is None
            ):
                reason = "no_readback"
            elif current <= seq or stamp <= captured:
                reason = "reordered"
            elif stamp > t or t - stamp > STALE_S + 1e-9:
                reason = "stale"
            else:
                value = number(event["deg"], "deg")
                seq, captured = current, stamp
        else:
            reason = "unexpected_event"
        if reason:
            mode = "offline"
        received = max(t, received)
        rows.append(dict(mode=mode, reason=reason, eligible=value is not None, readback_deg=value))
    return rows


def fixture():
    doc = template()
    doc["origin"] = "synthetic"
    for s, hand in enumerate(doc["hands"], 1):
        hand.update(size="M", batch="fixture", prototype="mock", revision="1", photo_index="synthetic")
        for i, d in enumerate(hand["dimensions_mm"].values()):
            v = [81, 175, 24, 160, 54, 70, 77, 72, 54][i]
            d.update(value=v, repeat=v + (3 if i == 0 and s == 2 else 0.5), source="synthetic")
    for i, ch in enumerate(doc["channels"]):
        role = "sensor" if i < 6 else ("target", "echo", "estimated", "missing")[i - 6]
        ch["role"] = role
        if role != "sensor":
            continue
        ch.update(instrument="mock", unit="deg", clock=CLOCK)
        for j, (stage, pose, deg) in enumerate(
            (
                ("fit", "A", 0),
                ("fit", "B", 90),
                ("before", "C", 25),
                ("before", "D", 60),
                ("redon", "C", 25),
                ("redon", "D", 60),
            )
        ):
            meta = dict(
                time_s=j * 0.5,
                side=ch["side"],
                finger=ch["finger"],
                joint=ch["joint"],
                unit="deg",
                quality="ok",
                clock=CLOCK,
            )
            ref = dict(meta, deg=deg, instrument="external", independent=True)
            ch["samples"].append(
                dict(
                    meta,
                    phase=stage,
                    pose=pose,
                    reference=ref,
                    role=role,
                    instrument="mock",
                    deg=(deg - 3) / 1.2 + (2 if stage == "redon" else 0),
                )
            )
    return doc


def fault_fixture():
    def ev(kind, epoch, t, **extra):
        return dict(kind=kind, side=1, epoch=epoch, received_s=t, **extra)

    def sample(epoch, t, seq=1, age=0.01):
        return ev(
            "sample",
            epoch,
            t,
            seq=seq,
            captured_s=t - age,
            clock=CLOCK,
            role="sensor",
            quality="ok",
            deg=30,
        )

    return [
        ev("connect", 1, 0),
        ev("confirm", 1, 0.1),
        sample(1, 0.2),
        sample(1, 0.3),
        ev("connect", 2, 0.4),
        sample(2, 0.5),
        ev("connect", 3, 0.6),
        ev("confirm", 3, 0.7),
        sample(3, 1.0, age=0.2),
        ev("connect", 4, 1.1),
        ev("confirm", 4, 1.2),
        dict(sample(4, 1.3), side=2),
        ev("disconnect", 4, 1.4),
        ev("connect", 5, 1.5),
        ev("confirm", 5, 1.6),
        sample(5, 1.7),
    ]


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--out", required=True, type=Path)
    args = p.parse_args()
    if args.out.exists():
        p.error("use a new output directory")
    doc = fixture()
    events = fault_fixture()
    bundle = {
        "template": template(),
        "synthetic": doc,
        "audit": audit(doc),
        "faults": dict(events=events, observations=replay(events, 1)),
    }
    args.out.mkdir(parents=True)
    for name, value in bundle.items():
        (args.out / (name + ".json")).write_text(
            json.dumps(value, ensure_ascii=False, allow_nan=False, indent=2), encoding="utf-8"
        )


if __name__ == "__main__":
    main()
