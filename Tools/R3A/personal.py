"""A-only Ofner replay. Fit personal models, score cued and asynchronous use separately."""
from dataclasses import dataclass
import hashlib

import numpy as np
from scipy.signal import butter, sosfilt
from sklearn.discriminant_analysis import LinearDiscriminantAnalysis
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler

from .diagnose import ACTIVE, verify
from .experiment import FS, TRAIN, THRESHOLD, File, engine, fingerprint, old

LABELS = ("CLOSE", "OPEN", "REST")
HOP, WINDOW, END = FS//4, 2*FS, 5*FS//2
FAMILIES = ("tangent", "slow", "joint", "short", "multi")
STREAM_FAMILIES = ("tangent", "short", "multi")
FILTERS = [butter(4, band, fs=FS, btype="bandpass", output="sos") for band in ((8, 30), (.3, 3))]


@dataclass
class Recording:
    run: int
    digest: str
    fast: np.ndarray
    slow: np.ndarray
    trials: list

    @property
    def ends(self):
        return [t.sample+END for t in self.trials]


def read_run(root, subject, run):
    path = old.gdf.discover(root, subject, "MI")[run]
    src = File(path, subject, run)
    cues = engine.events(path)
    trials = [old.gdf.Trial(f"{run:03}-{i:03}", s, old.gdf.ACTIONS[code])
              for i, (s, code) in enumerate(cues, 1) if code in old.gdf.ACTIONS]
    verify(len(cues) == 42 and all(sum(t.action == label for t in trials) == 6
                                  for label in LABELS), "trial count")
    valid = np.isfinite(src.data).all(axis=0)
    n = int(valid.sum())
    verify(valid[:n].all() and n >= max(t.sample+END for t in trials), "invalid prefix or gap")
    # All filtering is forward-only. Trim only the known unusable suffix; never join gaps.
    x = src.data[:, :n]
    x = x-x.mean(axis=0, keepdims=True)
    fast = sosfilt(FILTERS[0], x, axis=1)
    slow = sosfilt(FILTERS[1], x[old.prior.INDEX], axis=1)
    return Recording(run, src.sha256, fast, slow, trials)


def windows(signal, ends):
    ends = np.asarray(ends)
    if (ends.ndim != 1 or not len(ends) or ends.dtype.kind not in "iu"
            or ends.min() < WINDOW or ends.max() > signal.shape[-1]):
        raise ValueError("outside clean prefix")
    view = np.lib.stride_tricks.sliding_window_view(signal, WINDOW, axis=-1)
    return np.ascontiguousarray(view[:, ends-WINDOW, :].transpose(1, 0, 2))


def low_features(x):
    # Same 8 bins and central derivations as R2 slow_lda, all ending before decision time.
    return x.reshape(len(x), len(old.prior.INDEX), 8, WINDOW//8).mean(axis=-1).reshape(len(x), -1)


def fit(train):
    verify(tuple(sorted(train)) == TRAIN and all(k == r.run for k, r in train.items()),
           "fit restricted to R01-06")
    verify(len({r.digest for r in train.values()}) == len(TRAIN), "duplicate training run")
    epochs = {k: old.gdf.Epochs(windows(r.fast, r.ends), r.trials) for k, r in train.items()}
    tangent = old.prior.fit_model("tangent", epochs, TRAIN)
    x = np.concatenate([low_features(windows(train[k].slow, train[k].ends)) for k in TRAIN])
    y = [t.action for k in TRAIN for t in train[k].trials]
    slow = make_pipeline(StandardScaler(), LinearDiscriminantAnalysis(
        solver="lsqr", shrinkage="auto", priors=[1/3]*3)).fit(x, y)
    verify(tuple(tangent[1].classes_) == tuple(slow.classes_) == LABELS, "label order")
    # Equal weight per trial. All one-second crops start on or after the cue.
    crops = {}
    for k, r in train.items():
        offsets = (FS, FS+FS//2, 2*FS, END)
        x = np.stack([r.fast[:, t.sample+d-FS:t.sample+d] for t in r.trials for d in offsets])
        crops[k] = old.gdf.Epochs(x, [t for t in r.trials for _ in offsets])
    short = old.prior.fit_model("tangent", crops, TRAIN)
    verify(tuple(short[1].classes_) == LABELS, "short label order")
    return tangent, slow, short


def identities(models):
    tangent, slow, short = models
    h = hashlib.sha256()
    for values in (slow[0].mean_, slow[0].scale_, slow[1].coef_, slow[1].intercept_):
        h.update(np.ascontiguousarray(values, dtype="<f8").tobytes())
    return {"tangent": fingerprint(tangent, "tangent"), "slow": h.hexdigest(),
            "short": fingerprint(short, "tangent")}


def predict(models, fast, slow):
    """No events, targets or future samples. Return uncalibrated scores in LABELS order."""
    (_, net, ref), low, (_, short, ref2) = models
    p = net.predict_proba(old.prior.tangent_features(old.prior.covariances(fast), ref))
    q = low.predict_proba(low_features(slow))
    s = short.predict_proba(old.prior.tangent_features(old.prior.covariances(fast[:, :, -FS:]), ref2))
    return {"tangent": p, "slow": q, "joint": (p+q)/2, "short": s, "multi": (p+s)/2}


def batches(record, models, ends, batch_size=32):
    chunks = []
    for start in range(0, len(ends), batch_size):
        ts = ends[start:start+batch_size]
        chunks.append(predict(models, windows(record.fast, ts), windows(record.slow, ts)))
    return {k: np.concatenate([x[k] for x in chunks]) for k in chunks[0]}


class Confirm:
    """No latch, refractory period or command persistence. Reject on the first weak hop."""
    def __init__(self, count=1, threshold=THRESHOLD):
        if type(count) is not int or count < 1 or not 0 <= threshold <= 1:
            raise ValueError("bad policy")
        self.count, self.threshold = count, threshold
        self.clear()

    def clear(self):
        self.last = self.end = None
        self.streak = 0

    def step(self, end, label, score, valid=True):
        if self.end is not None and end != self.end+HOP:
            if end <= self.end:
                self.clear()
                return "REJECT"
            self.clear()
        if (not valid or label not in LABELS or not np.isfinite(score)
                or not self.threshold <= score <= 1):
            self.clear()
            return "REJECT"
        self.end = end
        if label == "REST":
            self.last, self.streak = None, 0
            return "REST"
        self.streak = self.streak+1 if self.last == label else 1
        self.last = label
        return label if self.streak >= self.count else "REJECT"


def stream(ends, scores, count, threshold):
    controller = Confirm(count, threshold)
    labels = np.argmax(scores, axis=1)
    return [(int(end), controller.step(int(end), LABELS[j], float(p[j])))
            for end, j, p in zip(ends, labels, scores, strict=True)]


def cued(probs, trials, threshold):
    rows = []
    for p, t in zip(probs, trials, strict=True):
        j = int(np.argmax(p))
        label, score = LABELS[j], float(p[j])
        rows.append(dict(trial=t.trial_id, sample=t.sample+END, actual=t.action,
                         prediction=label, score=score, command=label if score >= threshold else "REJECT",
                         **{k: float(f) for k, f in zip(LABELS, p, strict=True)}))
    return rows


def score_cued(rows):
    m = np.zeros((3, 4), dtype=int)
    for row in rows:
        m[LABELS.index(row["actual"]), (LABELS+("REJECT",)).index(row["command"])] += 1
    n, hits, rejected = len(rows), int(m.trace()), int(m[:, 3].sum())
    counts = m.sum(axis=1)
    verify(counts.min() > 0, "missing reference class")
    return dict(n=n, correct=hits, accuracy=hits/n, balanced=float(np.mean(m.diagonal()/counts)),
                accepted_accuracy=hits/(n-rejected) if n > rejected else None,
                rejected=rejected, reject_rate=rejected/n, open_tp=int(m[1,1]),
                open_fp=int(m[0,1]+m[2,1]), close_tp=int(m[0,0]),
                rest_active=int(m[2,:2].sum()), matrix=m.tolist())


def score_stream(trace, trials):
    """Retain the frozen exposure. Count carry-in in active time, never as a new entry."""
    entries, details = [], []
    previous = None
    for stop, cmd in trace:
        entries.append((stop, cmd, previous not in (None, "REJECT", "REST"),
                        previous in ("REJECT", "REST") and cmd in ACTIVE))
        previous = cmd
    for trial in trials:
        start = trial.sample+FS//2
        segment = [r for r in entries if start < r[0] <= trial.sample+END]
        verify(len(segment) == WINDOW//HOP and
               all(b[0]-a[0] == HOP for a, b in zip(segment, segment[1:])), "incomplete exposure")
        hits = [s for s, cmd, _, _ in segment if cmd == trial.action]
        rises = [(s, cmd) for s, cmd, _, rising in segment if rising]
        details.append(dict(trial=trial.trial_id, actual=trial.action,
                            active=sum(cmd in ACTIVE for _, cmd, _, _ in segment),
                            correct_hops=len(hits), hit=bool(hits), carry_in=segment[0][2],
                            opposite=any(cmd in ACTIVE and cmd != trial.action for _, cmd, _, _ in segment),
                            entries=len(rises), correct_start=any(cmd == trial.action for s, cmd in rises),
                            first_hit_ms=(hits[0]-trial.sample)*1000/FS if hits else None,
                            starts="|".join(f"{s}-{cmd}" for s, cmd in rises),
                            commands="|".join(cmd for _,cmd,_,_ in segment)))
    return details


def stream_stats(rows):
    rest = [r for r in rows if r["actual"] == "REST"]
    moves = [r for r in rows if r["actual"] in ACTIVE]
    verify(rest and moves, "need labelled rest and movement")
    n = sum(r["entries"] for r in rest)
    seconds = len(rest)*WINDOW/FS
    times = [r["first_hit_ms"] for r in moves if r["hit"]]
    return dict(rest_s=seconds, entries=n, per_min=n*60/seconds,
                rest_hops=sum(r["active"] for r in rest),
                rest_trials_active=sum(r["active"] > 0 for r in rest),
                actions=len(moves), hits=len(times),
                correct_start=sum(r["correct_start"] for r in moves),
                opposite=sum(r["opposite"] for r in moves),
                correct_hops=sum(r["correct_hops"] for r in moves),
                hit_latency_ms=float(np.median(times)) if times else None)
