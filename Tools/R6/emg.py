"""Causal EMG. Timestamps are milliseconds; no assumed sensor units."""

from pathlib import Path
from collections import deque
from dataclasses import dataclass
import json
import re
import zipfile
import hashlib
import numpy as np
from sklearn.preprocessing import StandardScaler
from sklearn.linear_model import LogisticRegression
from sklearn.pipeline import make_pipeline
from trial import Trial

MAP = json.loads(Path(__file__).with_name("gestures.json").read_text())
GRAB = [*range(16), *range(17, 23), *range(25, 31)]


@dataclass
class Record:
    person: int
    session: int
    name: str
    t: np.ndarray
    x: np.ndarray
    y: np.ndarray
    truncated_tail: bool = False

    def stats(self):
        dt = np.diff(self.t)
        ok = dt[dt > 0]
        return dict(
            truncated_tail=self.truncated_tail,
            person=self.person,
            session=self.session,
            file=self.name,
            n=len(self.t),
            duplicate=int(sum(dt == 0)),
            backwards=int(sum(dt < 0)),
            gap20=int(sum(dt > 20)),
            positive_ms=(
                np.percentile(ok, [0, 50, 95, 100]).tolist() if ok.size else None
            ),
            labels=np.unique(self.y).tolist(),
            channels=self.x.shape[1],
        )


def uci(path):
    seen = set()
    with zipfile.ZipFile(path) as z:
        for f in sorted(z.namelist()):
            m = re.search(r"/(\d\d)/([12])_raw_data.*txt$", f)
            if not m:
                continue
            with z.open(f) as src:
                if src.readline().decode().split() != [
                    "time",
                    *[f"channel{i}" for i in range(1, 9)],
                    "class",
                ]:
                    raise ValueError(f)
                lines = src.readlines()
                truncated = bool(lines and len(lines[-1].split()) != 10)
                if truncated:
                    lines.pop()
                a = np.loadtxt(lines)
            if (
                a.ndim != 2
                or a.shape[1] != 10
                or not np.isfinite(a).all()
                or not np.isin(a[:, 9], range(8)).all()
            ):
                raise ValueError(f)
            h = hashlib.sha256(a[:, 1:9].tobytes()).digest()
            if h in seen:
                raise ValueError("duplicate signal: " + f)
            seen.add(h)
            yield Record(
                int(m[1]),
                int(m[2]),
                f,
                a[:, 0],
                a[:, 1:9],
                a[:, 9].astype(int),
                truncated,
            )


def grab(folder, day, gesture, person=1):
    name = f"session{day}_participant{person}_gesture{gesture}_trial1"
    path = Path(folder) / name
    header = [
        s.split()
        for s in path.with_suffix(".hea").read_text().splitlines()
        if s and not s.startswith("#")
    ]
    if header[0] != [name, "32", "2048", "10240"] or len(header) != 33:
        raise ValueError(name)
    x = np.fromfile(path.with_suffix(".dat"), dtype="<i2").reshape(10240, 32)
    out = []
    for i, ch in enumerate(header[1:]):
        if (
            ch[0] != name + ".dat"
            or ch[1] != "16"
            or int(ch[5]) != x[0, i]
            or x[:, i].sum() % 65536 != int(ch[6]) % 65536
        ):
            raise ValueError(ch)
        if i not in GRAB:
            continue
        j = len(out)
        if ch[-1] != (f"F{j + 1}" if j < 16 else f"W{j - 15}"):
            raise ValueError(ch)
        gain, zero = re.fullmatch(r"([.0-9eE+-]+)\((-?\d+)\)/mV", ch[2]).groups()
        out.append((x[:, i].astype(float) - int(zero)) / float(gain))
    return Record(
        person,
        day,
        name,
        np.arange(10240) * 1000 / 2048,
        np.array(out).T,
        np.full(10240, {16: 2, 17: 1}[gesture]),
    )


def feature(x):
    centered = x - x.mean(0)
    return np.r_[
        np.sqrt((centered**2).mean(0)),
        np.abs(centered).mean(0),
        np.abs(np.diff(centered, axis=0)).sum(0),
    ]


class Window:
    def __init__(self, n=8):
        self.n = n
        self.buf = deque()
        self.last = None

    def feed(self, t, x):
        bad = (
            not np.isfinite(t)
            or t < 0
            or x is None
            or len(x) != self.n
            or not np.isfinite(x).all()
        )
        if (
            bad
            or self.last is not None
            and (t <= self.last or (self.buf and t - self.last > 20))
        ):
            self.buf.clear()
            # Keep a high-water mark: a rollback cannot make stale packets fresh.
            if np.isfinite(t) and t >= 0:
                self.last = max(t, self.last if self.last is not None else t)
            return "invalid" if bad else "clock_or_gap"
        if not self.buf:
            self.due = t + 200
        self.buf.append((t, np.array(x, copy=True)))
        self.last = t
        while self.buf[0][0] <= t - 200:
            self.buf.popleft()
        if t < self.due:
            return None
        self.due += 50
        a = np.array([v for _, v in self.buf])
        if len(a) < 10 or np.any(np.ptp(a, axis=0) == 0):
            self.buf.clear()
            return "flat_or_sparse"
        return feature(a)


def synthetic(seed=0, sequence=(1, 2, 1), length=750):
    rng = np.random.default_rng(seed)
    y = np.repeat(sequence, length)
    scales = np.array(
        [
            [1] * 8,
            [1] * 8,
            [9, 8, 6, 5, 9, 8, 5, 6],
            *[np.roll([12, 10, 2, 1, 1, 1, 1, 1], i) for i in range(5)],
        ]
    )
    x = rng.normal(size=(len(y), 8)) * scales[y] * 1e-5
    return Record(0, seed, "synthetic-" + str(seed), np.arange(len(y)), x, y)


def windows(r):
    w = Window(r.x.shape[1])
    for i, (t, x) in enumerate(zip(r.t, r.x)):
        value = w.feed(t, x)
        if value is not None:
            yield i, value


class Linear:
    def __init__(self, x, y):
        self.channels = x.shape[1] // 3
        self.model = make_pipeline(
            StandardScaler(), LogisticRegression(max_iter=1000, class_weight="balanced")
        ).fit(x, y)
        self.rest, self.active = [
            float(np.median(x[y == c, : self.channels].mean(1))) for c in (1, 2)
        ]
        if not self.active > self.rest:
            raise ValueError("calibration")

    def infer(self, x):
        if x.shape[-1] != 3 * self.channels:
            raise ValueError("incompatible electrode map")
        p = self.model.predict_proba(x)
        return self.model.classes_[p.argmax(1)], p.max(1)


def fit_fixture():
    r = synthetic(310, tuple(range(1, 8)) * 3)
    xy = [(v, r.y[i]) for i, v in windows(r) if i % 750 >= 200]
    x, y = map(np.array, zip(*xy))
    return Linear(x, y)


class Hand:
    def __init__(self, model, stable=True, wrist=True):
        self.model = model
        self.stable = stable
        self.wrist = wrist
        self.closed = 0.0
        self.reset()

    def reset(self):
        self.pending = 0
        self.count = 0
        self.grip = False

    def apply(self, p, confidence, feat):
        level = feat[: self.model.channels].mean()
        amplitude = float(
            np.clip(
                (level - self.model.rest) / (self.model.active - self.model.rest), 0, 1
            )
        )
        label = p if confidence >= 0.60 else 0
        self.count = self.count + 1 if label and self.pending == label else 1
        self.pending = label
        decision = label if self.count >= (2 if self.stable else 1) else 0
        if decision == 2:
            self.grip = amplitude >= (0.30 if self.grip else 0.52)
            if not self.grip:
                decision = 0
        elif decision:
            self.grip = False
        if decision in (1, 2, 7):
            self.closed += float(
                np.clip((amplitude if decision == 2 else 0) - self.closed, -0.14, 0.14)
            )
        action, flex, dev = MAP.get(str(decision), (None, 0, 0))
        return dict(
            proxy=amplitude,
            closure=self.closed,
            action=action,
            decision=int(decision),
            prediction=int(p),
            confidence=float(confidence),
            wrist=[flex, dev] if self.wrist else [0, 0],
        )


def stream(r, model, stable=True, wrist=True):
    hand = Hand(model, stable, wrist)
    if model.channels != r.x.shape[1]:
        raise ValueError("model source")
    for i, v in windows(r):
        if isinstance(v, str):
            hand.reset()
            yield i, dict(stop=v, closure=hand.closed)
        else:
            p, c = model.infer(v[None])
            yield (
                i,
                dict(
                    **hand.apply(int(p[0]), c[0], v), rms=v[: model.channels].tolist()
                ),
            )


def demo(fault=False, baseline=False, seed=1):
    r = synthetic(seed)
    if fault:
        r.x[1150] = np.nan
    tr = Trial("A", r.name, condition="gap" if fault else "normal")
    for i, o in stream(r, fit_fixture(), not baseline):
        tr.log(
            int(r.t[i]),
            o,
            "STOP" if "stop" in o else "window",
            o.get("stop", ""),
            o.get("prediction"),
            o.get("action"),
            "wrist preset",
            obj="hand",
        )
        if tr.stopped:
            break
    if not tr.stopped:
        closed = max(f["state"]["closure"] for f in tr.frames)
        tr.finish(
            (
                "success"
                if closed >= 0.8 and tr.frames[-1]["state"]["closure"] <= 0.05
                else "failed"
            ),
            "incomplete_open_close",
        )
    return tr


if __name__ == "__main__":
    for bad in (False, True):
        for row in demo(bad).frames:
            print(
                row["sample_ms"],
                row["event"],
                row["accepted_action"],
                round(row["state"]["closure"], 2),
            )
