"""Causal motion prior. Measured landmarks are the only runtime inputs."""

import hashlib
import json
import numpy as np
from sklearn.neural_network import MLPRegressor
from body import MASKS, chain, check_contacts, length, unit
from gait import TravelIK
from mocap import frames, MAP
from trial import DOC

MANIFEST = DOC / "R61/cmu-split.json"
NAMES = tuple(MAP.values())
DELAYS = (0, 5, 12, 24, 42)
SWAP = [NAMES.index(({"L": "R", "R": "L"}.get(k[0], k[0])) + k[1:]) for k in NAMES]


def load_clip(folder, stem):
    values = list(
        frames(folder / (stem.split("_")[0] + ".asf"), folder / (stem + ".amc"))
    )
    return np.array([[v[k] for k in MAP] for v in values])


def files(folder, split):
    records = json.loads(MANIFEST.read_text())["files"]
    seen = set()
    ids = {name[:2] for name, v in records.items() if v["split"] == split}
    if (
        not ids
        or ids & {k[:2] for k, v in records.items() if v["split"] != split}
        or ids & {"01", "11"}
    ):
        raise ValueError("subject split")
    for key, d in sorted(records.items()):
        if d["split"] != split:
            continue
        b = (folder / key).read_bytes()
        sha = hashlib.sha256(b).hexdigest()
        if len(b) != d["size"] or sha != d["sha256"] or sha in seen:
            raise ValueError(key)
        seen.add(sha)
    return [
        k[:-4]
        for k, v in sorted(records.items())
        if v["split"] == split and k.endswith(".amc")
    ]


def features(window):
    """[batch, five lags, visible markers, xyz]. Canonicalize on past wrist baselines."""
    if (
        window.ndim != 4
        or window.shape[2] not in (3, 4)
        or window.shape[1] != len(DELAYS)
    ):
        raise ValueError("visible window")
    center = window[:, 0, 0]
    axis = (window[:, :3, 1] - window[:, :3, 2]).mean(1)
    axis[:, 1] = 0
    width = np.linalg.norm(axis, axis=1)
    axis /= np.maximum(width[:, None], 1e-8)
    axis[width < 1e-8] = [1, 0, 0]
    frame = np.stack(
        [
            axis,
            np.tile([0.0, 1.0, 0.0], (len(axis), 1)),
            np.cross(axis, [0.0, 1.0, 0.0]),
        ],
        axis=2,
    )
    local = (window - center[:, None, None]) @ frame[:, None]
    v = np.zeros((len(window), len(DELAYS), 4, 3))
    v[:, :, : window.shape[2]] = local
    return v.reshape(len(axis), -1), frame, width


def examples(q, n):
    x = q[:, [NAMES.index(k) for k in MASKS[n - 3]]]
    idx = np.maximum(0, np.arange(len(x))[:, None] - np.array(DELAYS))
    v, frame, _ = features(x[idx])
    return v, ((q - x[:, 0:1]) @ frame).reshape(len(x), -1)


class Prior:
    def __init__(self, x, y, epochs=40):
        self.mean = x.mean(0)
        self.std = np.maximum(0.075, x.std(0))
        self.rest = y.mean(0)
        self.span = np.maximum(0.065, y.std(0))
        model = MLPRegressor(
            hidden_layer_sizes=(128, 96),
            activation="tanh",
            max_iter=epochs,
            batch_size=384,
            learning_rate_init=0.002,
            random_state=611,
            n_iter_no_change=epochs,
            alpha=0.01,
        )
        model.fit((x - self.mean) / self.std, (y - self.rest) / self.span)
        self.layers = list(zip(model.coefs_, model.intercepts_))
        self.loss = float(model.loss_)
        self.iterations = model.n_iter_

    def infer(self, x):
        v = np.clip((x - self.mean) / self.std, -4, 4)
        for i, (w, b) in enumerate(self.layers):
            v = v @ w + b
            if i < len(self.layers) - 1:
                v = np.tanh(v)
        return (self.rest + v * self.span).reshape(-1, len(NAMES), 3)


def training_pairs(folder, clips):
    a = []
    count = 0
    for stem in clips:
        q = load_clip(folder, stem)
        count += len(q)
        for motion in (q, q[:, SWAP] * [-1, 1, 1]):
            for mask in (3, 4):
                x, y = examples(motion, mask)
                a.append((x[::2], y[::2]))
    x, y = [np.concatenate(v) for v in zip(*a)]
    return x, y, count


def train(folder, epochs=40):
    clips = files(folder, "train")
    x, y, count = training_pairs(folder, clips)
    return Prior(x, y, epochs), dict(
        inputs=clips,
        augmented=len(x),
        frames=count,
        manifest_sha256=hashlib.sha256(MANIFEST.read_bytes()).hexdigest(),
    )


def bound(v, m):
    return v * min(1.0, m / max(1e-10, length(v)))


class Hybrid(TravelIK):
    """Use a local learned prior, not an observation, and re-solve the fixed-length limbs."""

    def __init__(self, cfg, model, legs=0.38):
        super().__init__(cfg, stance=False)
        self.model = model
        self.history = []
        self.legs = legs
        self.trunk_weight = 0.50
        self.observed = tuple(cfg["source"])
        if len(self.observed) < 6 and self.seat is None:
            self.p.hand = (0.067 * self.scale,) * 2
        self.previous_ms = None

    def refine_hips(self, joints, prior, trust):
        pass

    def prediction(self, x, samples):
        return self.model.infer(x)[0]

    def root_adjustment(self, residual, trust):
        return trust * bound(residual, 0.15 * self.scale) * 0.70

    def leg_weight(self, trust):
        return self.legs * trust * min(1.0, length(self.vel) / (0.85 * self.scale))

    def solve(self, obs, confidence=1.0):
        prev = self.prev
        t = (
            self.last_ms
            if self.last_ms >= 0
            else (0 if self.previous_ms is None else self.previous_ms + 1000 / 120)
        )
        if self.lost or (self.previous_ms is not None and t - self.previous_ms > 80):
            self.history.clear()
        self.previous_ms = t
        r = super().solve(obs, confidence)
        if (
            not r
            or not r.get("estimated_legs")
            or self.seat is not None
            or sorted(obs) != sorted(self.observed)
        ):
            self.history.clear()
            return r
        mask = MASKS[len(obs) - 3]
        q = np.array([obs[k] for k in mask], float)
        self.history.append((t, q))
        while len(self.history) > 1 and self.history[1][0] < t - 350:
            self.history.pop(0)
        samples = np.array(
            [
                min(self.history, key=lambda v: abs(t - d * 1000 / 120 - v[0]))[1]
                for d in DELAYS
            ]
        )
        x, frame, width = features(samples[None])
        trust = float(np.clip((width[0] - 0.08) / 0.28, 0, 1)) * confidence
        if trust <= 0:
            return r
        learned = self.prediction(x, samples) @ frame[0].T + q[0]
        if not np.isfinite(learned).all():
            r.update(unreachable=True, prior="nonfinite")
            self.history.clear()
            return r
        prior = dict(zip(NAMES, learned))
        j = r["joints"]
        s = self.scale
        if "pelvis" not in obs:
            change = self.root_adjustment(prior["pelvis"] - j["pelvis"], trust)
            for k in (
                "pelvis",
                "spine",
                "Lhip",
                "Rhip",
                "Lknee",
                "Rknee",
                "Lankle",
                "Rankle",
                "Ltoe",
                "Rtoe",
            ):
                j[k] = j[k] + change
        self.refine_hips(j, prior, trust)
        for k in ("chest", "spine", "Lshoulder", "Rshoulder"):
            j[k] += trust * self.trunk_weight * bound(prior[k] - j[k], 0.10 * s)
        drift = 0.0
        for i, side in enumerate("LR"):
            key = lambda name: side + name
            # Supervised elbow pole and shoulder both have bounded influence.
            a, b = self.p.upper[i], self.p.fore[i]
            sh, goal = j[key("shoulder")], obs[key("wrist")]
            gap = goal - sh
            sh += unit(gap) * min(0.045 * s, max(0.0, length(gap) - a - b))
            pole = (
                j[key("elbow")]
                - sh
                + trust * 0.78 * bound(prior[key("elbow")] - j[key("elbow")], 0.22 * s)
            )
            elbow, wrist, res = chain(sh, goal, a, b, pole)
            j[key("elbow")], j[key("wrist")] = elbow, wrist
            r["errors"][key("wrist")] = res
            hand = prior[key("hand")] - prior[key("wrist")]
            direction = unit(wrist - elbow) + trust * unit(hand)
            if length(direction) < 0.01:
                direction = wrist - elbow
            j[key("hand")] = wrist + unit(direction) * 0.067 * s
            # Lower confidence during vertical launches. Do not force opposite leg phases.
            w = self.leg_weight(trust)
            hip = j[key("hip")]
            for k in ("knee", "ankle", "toe"):
                dest = hip + prior[key(k)] - prior[key("hip")]
                j[key(k)] += w * bound(dest - j[key(k)], 0.34 * s)
            knee, ankle, toe = [j[key(k)] for k in ("knee", "ankle", "toe")]
            thigh, shin = self.p.thigh[i], self.p.shin[i]
            knee_goal = hip + unit(knee - hip) * thigh
            end_goal = knee_goal + unit(ankle - knee) * shin
            mid, end, _ = chain(hip, end_goal, thigh, shin, knee_goal - hip)
            j[key("knee")], j[key("ankle")] = mid, end
            j[key("toe")] = end + unit(toe - ankle) * 0.17 * s
            j[key("heel")] = j[key("toe")] - 0.21 * s * np.cross(self.left, [0, 1, 0])
            for anchor, joint, tip, u, v, name in [
                (sh, elbow, wrist, a, b, "elbow"),
                (hip, mid, end, thigh, shin, "knee"),
            ]:
                drift = max(
                    drift, abs(length(joint - anchor) - u), abs(length(tip - joint) - v)
                )
                r["angles"][key(name)] = float(
                    np.degrees(
                        np.arccos(
                            np.clip(unit(joint - anchor) @ unit(tip - joint), -1, 1)
                        )
                    )
                )
        r.update(
            drift=drift,
            flags=check_contacts(j, prev),
            unreachable=max(r["errors"].values()) > 0.02,
            limits=sum(x > 155.00001 for x in r["angles"].values()),
            prior_weight=trust,
        )
        return r
