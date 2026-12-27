"""Paired, offline-only use of the pinned R4 sim32 classifier and transport."""
from dataclasses import replace

import numpy as np
from scipy.optimize import minimize_scalar
from scipy.signal import lfilter
from scipy.special import softmax

from r4 import protocol, sources, synthetic

HZ = 250
# R4 train_sim uses exactly range(1000, 1012). Keep full streams together.
TRAIN = tuple(range(1000, 1012))
CALIBRATION = tuple(range(2000, 2012))
TEST = tuple(range(3000, 3024))
TIMING_TEST = tuple(range(5000, 5048))
CLASSES = ("CLOSE", "OPEN", "REST")
CHANNELS = synthetic.CHANNELS_32
POLICIES = ("raw", "temperature", "persistent")


def require(ok, why):
    if not ok:
        raise AssertionError(why)


def stream(subject, pair=False, duration_test=None):
    """Each synthetic identity has fixed channel gains, AR noise and line frequency."""
    rng = np.random.default_rng([422, subject])
    gain = np.exp(rng.normal(0, .16, len(CHANNELS)))
    rho = rng.uniform(.72, .97)
    amplitude = rng.uniform(1, 5)
    line = int(rng.choice([50, 60]))
    # Integer 100 ms durations, so the reference has unambiguous sample boundaries.
    rests, acts = (2., 2.) if pair else rng.integers(15, 28, 2) / 10
    if duration_test is not None:
        require(subject in TIMING_TEST and duration_test in ("rest", "grip"), "invalid timing cohort")
        rests, acts = (1. if duration_test == "grip" else 10.), 2.
    # Different realizations for task stress tests and continuous evaluation.
    seed = subject + (100000 if pair else 0)
    seconds = 12 if duration_test else 10 if pair else 32
    x, ok, events, _ = synthetic.synthesize(seconds, HZ, seed, 2., line, 10., 0.,
                                            float(rests), float(acts))
    innovations = np.random.default_rng([155, seed]).normal(size=x.shape)
    colored = lfilter([amplitude * np.sqrt(1 - rho * rho)], [1., -rho], innovations, axis=0)
    return x * gain + colored, ok, events


def target_at(events, ms):
    # State at the LAST included sample, not the state at the next sample boundary.
    sample = round(ms * HZ / 1000) - 1
    for e in events:
        if round(e.onset_s * HZ) <= sample < round((e.onset_s + e.duration_s) * HZ):
            return e.state
    raise ValueError(f"reference gap at {ms}")


def scale(scores, temperature):
    return softmax(np.log(np.clip(scores, 1e-15, 1.)) / temperature, axis=1)


class ScoreTap:
    """Only transform scores. R4 still owns windows, features, labels and wire decisions."""
    def __init__(self, classifier, temperature):
        self.classifier = classifier
        self.temperature = temperature
        self.classes_ = classifier.classes_
        self.outputs = []

    def predict_proba(self, features):
        scores = self.classifier.predict_proba(features)
        result = scores if self.temperature == 1. else scale(scores, self.temperature)
        self.outputs.extend(result)
        return result


def decode(model, x, ok, temperature, session, chunk=37):
    tap = ScoreTap(model.classifier, temperature)
    blocks = sources.arrays(x, ok, HZ, CHANNELS, "synthetic", size=chunk)
    rows = list(protocol.decode(blocks, "synthetic", replace(model, classifier=tap),
                                session=session))
    # The top-class projection must agree with the original transport on every decision.
    order = [list(tap.classes_).index(c) for c in CLASSES]
    scores = np.asarray(tap.outputs).reshape((-1, 3))[:, order]
    for row, score in zip((p for p in rows if p["decision"]), scores, strict=True):
        require(row["prediction"] == CLASSES[score.argmax()] and row["score"] == score.max(),
                "class order or score mismatch")
    require(rows[-1]["command"] == "STOP", "unterminated stream")
    return rows, scores


def labels(events, rows):
    return np.array([CLASSES.index(target_at(events, r["tMs"])) for r in rows if r["decision"]])


def nll(scores, y):
    return float(-np.log(np.clip(scores[np.arange(len(y)), y], 1e-15, 1)).mean())


def fit_temperature(model):
    values, targets = [], []
    for subject in CALIBRATION:
        x, ok, events = stream(subject)
        rows, scores = decode(model, x, ok, 1., f"C{subject}")
        values.append(scores)
        targets.append(labels(events, rows))
    raw, y = np.concatenate(values), np.concatenate(targets)
    fit = minimize_scalar(lambda log_t: nll(scale(raw, np.exp(log_t)), y),
                          bounds=(np.log(.2), np.log(8)), method="bounded")
    require(fit.success and fit.fun <= nll(raw, y) + 1e-6, "calibration failed")
    return float(np.exp(fit.x)), len(y)


def calibration(scores, y):
    highest = scores.max(axis=1)
    right = scores.argmax(axis=1) == y
    ece = 0.
    bins = []
    bucket = np.minimum((10 * highest).astype(int), 9)
    for i in range(10):
        mask = bucket == i
        if mask.any():
            gap = right[mask].mean() - highest[mask].mean()
            ece += float(mask.mean() * abs(gap))
            bins.append([i, int(mask.sum()), int(right[mask].sum()), round(float(highest[mask].mean()), 6)])
    return dict(nll=round(nll(scores, y), 6), ece10=round(ece, 6),
                brier=round(float(np.square(scores - np.eye(3)[y]).sum(axis=1).mean()), 6),
                bins=bins)


def actions(rows, persistent):
    # An optional downstream *analysis* policy, never rewrite a packet or infer from cues.
    prev = None
    for row in rows:
        if not row["decision"]:
            continue
        cmd = row["command"]
        skip = persistent and cmd in ("CLOSE", "OPEN") and prev != cmd
        prev = cmd
        yield "REJECT" if skip else cmd


def measure(y, output):
    """Count command rising edges, including re-entry after REST or rejection."""
    matrix = np.zeros((3, 4), dtype=int)
    prev = None
    onsets = false_close = 0
    for label, cmd in zip(y, output, strict=True):
        matrix[label, (*CLASSES, "REJECT").index(cmd)] += 1
        if CLASSES[label] == "REST" and cmd in ("CLOSE", "OPEN") and cmd != prev:
            onsets += 1
            false_close += int(cmd == "CLOSE")
        prev = cmd
    return matrix, onsets, false_close


def summarize(records):
    matrix = np.sum([x[0] for x in records], axis=0)
    rest_ms = int(matrix[2].sum()) * 200
    false = sum(x[1] for x in records)
    n, rejected = int(matrix.sum()), int(matrix[:, 3].sum())
    return dict(n=n, correct=int(np.trace(matrix)), rejected=rejected, accepted=n - rejected,
                matrix=matrix.tolist(), rest_ms=rest_ms, idle_onsets=false,
                idle_close=sum(x[2] for x in records),
                idle_onsets_per_min=round(false * 60000 / rest_ms, 5) if rest_ms else None)


def audit(model, temperature):
    """Negative controls on the stream API plus electrodes and transport clocks."""
    require(len(set(TRAIN + CALIBRATION + TEST + TIMING_TEST)) == len(TRAIN + CALIBRATION + TEST + TIMING_TEST),
            "split overlap")
    x, ok, events = stream(4000)
    reference, _ = decode(model, x, ok, temperature, "check")
    changed = [replace(e, state="CLOSE" if e.state != "CLOSE" else "OPEN") for e in events]
    replay, _ = decode(model, x, ok, temperature, "check", chunk=113)
    require(np.all(labels(changed, replay) != labels(events, reference)) and replay == reference,
            "annotation or chunk leakage")
    patched = x.copy()
    patched[8 * HZ:] *= -3.
    after, _ = decode(model, patched, ok, temperature, "check")
    require([p for p in reference if p["tMs"] <= 8000] == [p for p in after if p["tMs"] <= 8000],
            "future prefix leakage")
    for names in (CHANNELS[::-1], CHANNELS[:-1]):
        try:
            list(protocol.decode(sources.arrays(x, ok, HZ, names, "synthetic"), "synthetic", model))
        except ValueError:
            continue
        raise AssertionError("montage mismatch accepted")
    results = {}
    for fault, expected, when in (("flat_c3", "flat_channel", 2200),
                                  ("nan_c4", "invalid_signal", 1204),
                                  ("lost_sample", "invalid_signal", 1204)):
        data, valid = x.copy(), ok.copy()
        if fault == "flat_c3":
            data[300:, CHANNELS.index("C3")] = 0
        elif fault == "nan_c4":
            data[300, CHANNELS.index("C4")] = np.nan
        else:
            valid[300] = False
        rows, _ = decode(model, data, valid, temperature, "fault")
        stop = rows[-1]
        require((stop["reason"], stop["tMs"], stop["quality"]) == (expected, when, "lost"),
                f"electrode fault mismatch {fault}")
        results[fault] = [expected, when]
    return results


def continuous(model, temperature):
    records = {k: [] for k in POLICIES}
    targets = []
    scores = {"raw": [], "temperature": []}
    failures = {}
    for subject in TEST:
        x, ok, events = stream(subject)
        for policy, temp in (("raw", 1.), ("temperature", temperature)):
            rows, confidence = decode(model, x, ok, temp, f"S{subject}")
            scores[policy].append(confidence)
            y = labels(events, rows)
            if policy == "raw":
                targets.append(y)
            else:
                require(np.array_equal(targets[-1], y), "clock mismatch")
                records["persistent"].append(measure(y, actions(rows, True)))
            records[policy].append(measure(y, actions(rows, False)))
    y = np.concatenate(targets)
    by_policy = {}
    for policy, observations in records.items():
        by_policy[policy] = summarize(observations)
        if policy in scores:
            by_policy[policy]["calibration"] = calibration(np.concatenate(scores[policy]), y)
        failures[policy] = [s for s, r in zip(TEST, observations) if r[1]]
    return by_policy, failures, paired_intervals(records)


def paired_intervals(records):
    """Point-wise percentile intervals. Whole streams are the resampling unit."""
    draws = np.random.default_rng(7842).integers(0, len(TEST), (4000, len(TEST)))

    def bootstrap(policy):
        matrix, starts, _ = zip(*records[policy])
        pooled = np.asarray(matrix)[draws].sum(axis=1)
        count = pooled.sum(axis=(1, 2))
        return {
            "correct_fraction": np.trace(pooled, axis1=1, axis2=2) / count,
            "rejected_fraction": pooled[:, :, 3].sum(axis=1) / count,
            "idle_onsets_per_min": np.asarray(starts)[draws].sum(axis=1) * 300 / pooled[:, 2, :].sum(axis=1)
        }

    delta = {}
    for newer, older in (("temperature", "raw"), ("persistent", "temperature")):
        a, b = bootstrap(newer), bootstrap(older)
        delta[f"{newer}_minus_{older}"] = {
            k: np.quantile(a[k] - b[k], [.025, .975]).round(6).tolist() for k in a
        }
    return delta


def tasks(model, temperature, save):
    """R4 EEG -> unmodified motor/1 -> MotorGate -> Imagery.Tick. No label in any packet."""
    for subject in TEST:
        x, ok, _ = stream(subject, pair=True)
        # At fixed offsets in the R4 2s schedule: REST, OPEN, REST, CLOSE.
        # Join 1 s closed to 1.2 s open for a deliberately fast transition.
        grip = np.concatenate([x[6*HZ:7*HZ], x[2*HZ:2*HZ+300]])
        for kind, trial in (("rest", x[:2*HZ]), ("grip", grip)):
            for policy, temp in (("raw", 1.), ("temperature", temperature)):
                rows, _ = decode(model, trial, ok[:len(trial)], temp, f"T{subject}")
                save(subject, kind, policy, rows)


def duration_tasks(model, temperature, save):
    """Frozen second cohort. Continuous signals, no synthetic sample joins."""
    for subject in TIMING_TEST:
        control, valid, _ = stream(subject, duration_test="rest")
        grip, other_valid, _ = stream(subject, duration_test="grip")
        start, end = 3*HZ, 9*HZ + 50
        require(np.array_equal(valid, other_valid), "different masks")
        require(np.array_equal(grip[start:4*HZ], control[start:4*HZ]), "control prefix drift")
        for policy, temp in (("raw", 1.), ("temperature", temperature)):
            for kind, x in (("grip", grip), ("rest", control)):
                rows, _ = decode(model, x[start:end], valid[start:end], temp, f"D{subject}")
                save(subject, "duration_" + kind, policy, rows)
