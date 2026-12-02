"""GLM-H08-021 rework: DS-H08-001 oracle reference-trace exporter.

Drives the frozen DS-H08-001 ContactOracle over the same deterministic
scenario matrix the C# differential test (FrameContactDifferentialTraceTests)
feeds to the FrameContactAdapter, and writes a machine-readable reference
trace (NDJSON, one event per line). The C# comparator treats this file as
frozen input: any oracle or adapter semantic change shows up as a
comparator failure instead of being silently absorbed.

Synthetic scenario only; no device, patient or clinical claim.
"""
import io
import json
import os
import sys

import importlib.util

_ORACLE_PATH = os.path.join(os.path.dirname(os.path.abspath(__file__)),
                            "..", "..", "ds-h08-contact",
                            "research", "virtual_hand", "contact_oracle.py")
_spec = importlib.util.spec_from_file_location("contact_oracle", _ORACLE_PATH)
_mod = importlib.util.module_from_spec(_spec)
sys.modules["contact_oracle"] = _mod  # dataclass forward refs need the module registered
_spec.loader.exec_module(_mod)
ContactOracle = _mod.ContactOracle
FingerSample = _mod.FingerSample
TRUTH_SYNTHETIC = _mod.TRUTH_SYNTHETIC

# The C# differential test uses EnterThreshold=-0.005 / ExitThreshold=+0.005
# and debounce 2/2. The oracle's distance domain is "positive = outside", so
# the C# frame maps onto the oracle domain with a +0.010 m offset:
#   C# -0.010 (inside)   -> oracle  0.000  (<= down 0.005  -> touch)
#   C# +0.003 (band)     -> oracle  0.013  (hysteresis: > down, < up -> hold)
#   C# +0.050 (outside)  -> oracle  0.060  (> up 0.015 -> release)
ORACLE = dict(down_distance_m=0.005, up_distance_m=0.015,
              down_debounce_frames=2, up_debounce_frames=2,
              loss_cancel_frames=1, emit_contact=False)
_DOMAIN_OFFSET = 0.010


def sample(distance, object_id="cube-1"):
    if distance is None:
        return FingerSample(distance_m=None, valid=False, truth_grade=TRUTH_SYNTHETIC)
    oracle_domain = distance + _DOMAIN_OFFSET
    return FingerSample(distance_m=oracle_domain, valid=True,
                        object_id=object_id, truth_grade=TRUTH_SYNTHETIC)


def run_left_thumb(frames):
    """frames: list of (timestamp, distance-or-None) or
    (timestamp, distance-or-None, object_id) for (left, Thumb)."""
    oracle = ContactOracle(**ORACLE)
    events = []
    for frame in frames:
        ts, dist = frame[0], frame[1]
        object_id = frame[2] if len(frame) > 2 else "cube-1"
        samples = {}
        if dist is not None:
            samples[("left", "Thumb")] = sample(dist, object_id)
        result = oracle.step(float(ts), samples)
        for e in result.events:
            events.append(dict(kind=e.kind, hand=e.hand, finger=e.finger,
                               object_id=e.object_id, t=e.timestamp_s,
                               seq=e.sequence, distance=e.distance_m))
    return events


def main(out_path):
    press = [(1.0, -0.010), (1.1, -0.010), (1.2, -0.010), (1.3, -0.010),
             (1.4, 0.050), (1.5, 0.050)]
    release = [(2.0, -0.010), (2.1, -0.010), (2.2, 0.050), (2.3, 0.050)]
    hysteresis = [(3.0, -0.010), (3.1, -0.010), (3.2, 0.003), (3.3, 0.003),
                  (3.4, 0.050), (3.5, 0.050)]
    loss = [(4.0, -0.010), (4.1, -0.010), (4.2, None), (4.3, None)]
    cross = [(5.0, -0.010), (5.1, -0.010), (5.2, -0.010), (5.3, -0.010)]
    # MSG-H08-CONFIRMED-SWITCH-PARITY: a confirmed Down on object A followed
    # by contact on object B. The oracle cancels the A episode at the first
    # B frame with reason OBJECT_SWITCH; the C# machine must agree.
    switch = [(6.0, -0.010, "cube-1"), (6.1, -0.010, "cube-1"),
              (6.2, -0.010, "cube-2"), (6.3, -0.010, "cube-2")]
    scenario_frames = [
        ("press_hold_release", press),
        ("two_debounce_release", release),
        ("hysteresis_band_hold", hysteresis),
        ("loss_cancel", loss),
        ("single_scenario_channel", cross),
        ("confirmed_switch_parity", switch),
    ]

    out = {
        "oracle": "DS-H08-001 ContactOracle (frozen)",
        "config": ORACLE,
        "channel": "left/Thumb",
        "object_id": "cube-1",
        "scenarios": {
            name: {"inputs": [list(f) for f in frames],
                   "events": run_left_thumb(frames)}
            for name, frames in scenario_frames
        },
    }
    with io.open(out_path, "w", encoding="utf-8") as f:
        json.dump(out, f, ensure_ascii=False, indent=1)
    print("written:", out_path)
    for name, frames in scenario_frames:
        print(" ", name, [e["kind"] for e in out["scenarios"][name]["events"]])


if __name__ == "__main__":
    main(sys.argv[1] if len(sys.argv) > 1 else "oracle_trace.json")
