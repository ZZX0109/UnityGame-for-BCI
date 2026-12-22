"""Training-OOF regularized personal/pool direction fusion for OPEN vs CLOSE."""
from dataclasses import asdict, dataclass
import hashlib

import numpy as np
from scipy.special import expit
from sklearn.linear_model import LogisticRegression
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler

from Tools.R3A import pair_models as base
from Tools.R3A import pair_policy as legacy

from .state_machine import OPEN

FEATURE_SETS = {
    # onset is excluded: it contains the first post-cue 500 ms and is diagnostic only.
    "primary": tuple(range(len(base.BASE) - 1)),
    "compact": (0, 2, 3, 4, 5, 6),
}


@dataclass(frozen=True)
class DirectionConfig:
    c: float = 0.05
    personal_weight: float = 0.5
    features: str = "primary"
    name: str = "oof_shrinkage"

    def validate(self):
        if self.c <= 0 or not 0 <= self.personal_weight <= 1:
            raise ValueError("invalid direction configuration")
        if self.features not in FEATURE_SETS:
            raise ValueError("unknown feature set")
        return self

    def to_dict(self):
        return asdict(self)


def _arrays(oof, subjects, kind):
    xs, ys = [], []
    for subject in subjects:
        item = oof[subject]
        if kind == "cue":
            score, y = item["c"], item["y"]
        else:
            score, y = item["z"], np.repeat(item["y"], 8)
        move = y != 2
        xs.append(score[move])
        ys.append(y[move])
    return np.concatenate(xs), np.concatenate(ys)


def _fit(x, y, c):
    return make_pipeline(
        StandardScaler(),
        LogisticRegression(C=c, class_weight="balanced", max_iter=1000,
                           random_state=7, solver="lbfgs"),
    ).fit(x, y == OPEN)


class DirectionFusion:
    """Blend logits from pooled and personal training-OOF logistic models."""

    def __init__(self, config, kind):
        self.config = config.validate()
        if kind not in ("cue", "stream"):
            raise ValueError("kind must be cue or stream")
        self.kind = kind
        self.columns = FEATURE_SETS[config.features]
        self.pool = None
        self.personal = None

    def fit(self, oof, subject):
        x, y = _arrays(oof, sorted(oof), self.kind)
        own_x, own_y = _arrays(oof, [subject], self.kind)
        self.pool = _fit(x[:, self.columns, 1], y, self.config.c)
        self.personal = _fit(own_x[:, self.columns, 1], own_y, self.config.c)
        return self

    def decision_function(self, raw_scores):
        x = np.asarray(raw_scores)[:, self.columns, 1]
        pooled = self.pool.decision_function(x)
        personal = self.personal.decision_function(x)
        weight = self.config.personal_weight
        return (1 - weight) * pooled + weight * personal

    def predict_open(self, raw_scores):
        return expit(self.decision_function(raw_scores))

    def fingerprint(self):
        digest = hashlib.sha256()
        digest.update(repr(self.config.to_dict()).encode("ascii"))
        digest.update(self.kind.encode("ascii"))
        for model in (self.pool, self.personal):
            for value in (model[0].mean_, model[0].scale_,
                          model[1].coef_, model[1].intercept_):
                digest.update(np.ascontiguousarray(value, dtype="<f8").tobytes())
        return digest.hexdigest()


def smooth_direction(values, memory=.45):
    return .5 + legacy.smooth(np.asarray(values) - .5, memory)


def calibration_metrics(score, actual_open, bins=10):
    """Validation-only diagnostics; scores are not claimed to be calibrated probabilities."""
    score = np.asarray(score, dtype=float)
    truth = np.asarray(actual_open, dtype=float)
    if score.shape != truth.shape or not len(score):
        raise ValueError("calibration shape")
    brier = float(np.mean((score - truth) ** 2))
    ece = 0.0
    edges = np.linspace(0, 1, bins + 1)
    for index in range(bins):
        mask = ((score >= edges[index]) & (score < edges[index + 1])
                if index + 1 < bins else (score >= edges[index]) & (score <= edges[index + 1]))
        if mask.any():
            ece += float(mask.mean()) * abs(float(score[mask].mean()) - float(truth[mask].mean()))
    return {"n": len(score), "brier": brier, "ece10": ece}
