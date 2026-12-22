"""Eight executable counterexamples for causal continuous EEG replay."""
import numpy as np

from .state_machine import ACTIVE, CLOSE, OPEN, REST, REJECT, CausalController, Policy


def transitions(output):
    previous = REST
    onsets, rejects = [], 0
    flips = 0
    last_action = None
    for index, command in enumerate(output):
        if previous in (REST, REJECT) and command in ACTIVE:
            # A reject before the very first onset is entry confirmation, not a re-trigger.
            if previous == REJECT and onsets:
                rejects += 1
            onsets.append(index)
        if command in ACTIVE:
            if last_action is not None and command != last_action:
                flips += 1
            last_action = command
        else:
            last_action = None
        previous = command
    return {
        "onsets": len(onsets), "first_onset_index": onsets[0] if onsets else None,
        "retrigger_after_reject": rejects, "active_hops": sum(v in ACTIVE for v in output),
        "direction_flips": flips,
    }


def scenario_specs():
    return {
        "sustained_rest": {
            "raw": [REST] * 8, "confidence": [.9] * 8,
            "expected": {"onsets": 0, "active_hops": 0},
        },
        "short_noise": {
            "raw": [REST, CLOSE, REST, REST, OPEN, REST, REST, REST],
            "confidence": [.9] * 8,
            "expected": {"onsets": 0, "active_hops": 0, "confirmation_delay_ms": None},
        },
        "old_action_into_rest": {
            "raw": [CLOSE, CLOSE, REST, REST, REST, REST, REST, REST],
            "confidence": [.9] * 8,
            "expected": {"onsets": 1, "active_hops": 2, "first_onset_index": 1,
                         "confirmation_delay_ms": 250},
        },
        "same_direction_repeat": {
            "raw": [CLOSE, CLOSE, REJECT, CLOSE, CLOSE, REST, REST, CLOSE, CLOSE, REST],
            "confidence": [.9] * 10,
            "expected": {"onsets": 2, "active_hops": 7, "direction_flips": 0},
        },
        "fast_direction_switch": {
            "raw": [CLOSE, CLOSE, OPEN, OPEN, CLOSE, CLOSE, REST, REST],
            "confidence": [.9] * 8,
            "expected": {"onsets": 1, "active_hops": 6, "direction_flips": 2},
        },
        "single_frame_reject": {
            "raw": [CLOSE, CLOSE, REJECT, CLOSE, CLOSE, REST, REST, REST],
            "confidence": [.9] * 8,
            "expected": {"onsets": 1, "active_hops": 5, "retrigger_after_reject": 0},
        },
        "dropout_recovery": {
            "raw": [CLOSE, CLOSE, CLOSE, REST, REST, REST, REST, REST],
            "samples": [128, 256, 640, 768, 896, 1024, 1152, 1280],
            "confidence": [.9] * 8,
            "expected": {"onsets": 1, "active_hops": 1, "first_onset_index": 1},
        },
        "completely_missing": {
            "raw": [REJECT] * 8, "confidence": [float("nan")] * 8, "valid": [False] * 8,
            "expected": {"onsets": 0, "active_hops": 0},
        },
    }


def run_selftest():
    policy = Policy(enter_threshold=.6, hold_threshold=.4, enter_streak=2,
                    exit_streak=2, direction_streak=2, name="synthetic")
    results = {}
    for name, spec in scenario_specs().items():
        samples = spec.get("samples", [128 * (i + 1) for i in range(len(spec["raw"]))])
        valid = spec.get("valid", [True] * len(spec["raw"]))
        controller = CausalController(policy)
        output = controller.run(samples, spec["raw"], spec["confidence"], valid)
        observed = transitions(output)
        delay = (250 * (policy.enter_streak - 1) if observed["onsets"] else None)
        observed["confirmation_delay_ms"] = delay
        for key, expected in spec["expected"].items():
            if observed[key] != expected:
                raise AssertionError(f"{name}.{key}: {observed[key]} != {expected}; output={output}")
        results[name] = {"input": spec["raw"], "output": output, "expected": spec["expected"],
                         "observed": observed}
    return {"policy": policy.to_dict(), "scenarios": results, "passed": len(results), "failed": 0}
