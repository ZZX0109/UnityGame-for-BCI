"""Synthetic sim32 study. Feature extraction depends only on complete, past EEG windows."""

from dataclasses import dataclass

import numpy as np
import signals
from cohorts import HZ, NAMES, TRAIN
from r4 import decoder, protocol, sources
from scipy.special import softmax
from sklearn.neural_network import MLPClassifier
from sklearn.preprocessing import StandardScaler

LABELS = ("CLOSE", "OPEN", "REST")
ELECTRODES = [NAMES.index(ch) for ch in ("C3", "FC1", "CP1", "Cz", "FC5", "CP5")]
MODES = ("r4", "spatial", "network", "linear_filter", "filtered")
BASIS = {
    n: np.exp(2j * np.pi * np.outer(np.arange(n) / HZ, [10.0, 20.0]))
    for n in (250, 150, 100, 50)
}
# Symmetric with respect to OPEN and CLOSE. No direction, expected action or time in the prior.
PERSISTENCE = 0.95
DIRECT_SWITCH = 0.002
stay = PERSISTENCE
turn = (1 - stay) * DIRECT_SWITCH
via_rest = (1 - stay) * (1 - DIRECT_SWITCH)
TRANSITION = np.array(
    [
        [stay, turn, via_rest],
        [turn, stay, via_rest],
        [(1 - stay) / 2, (1 - stay) / 2, stay],
    ]
)


def features(windows, reference=None, bases=BASIS):
    """Batch version for training, single trailing window in the streaming path.
    4 resolutions x 2 spatial pools x 5 statistics. No absolute phase features.
    """
    nwin = len(windows)
    if windows.shape != (nwin, 6, 250) or not nwin or not np.isfinite(windows).all():
        raise ValueError("invalid EEG window")
    columns = []
    if reference is None:
        reference = {}
    for n, basis in bases.items():
        amplitude = np.abs(windows[:, :, -n:] @ basis) * 2 / n
        for size in (3, 6):
            power = np.maximum(amplitude[:, :size].mean(axis=1), 1e-6)
            key = n, size
            if key not in reference:
                reference[key] = power[0].copy()
            columns.extend(
                [
                    np.log(power),
                    np.log(power[:, 0:1] / power[:, 1:2]),
                    power / reference[key],
                ]
            )
    return np.concatenate(columns, axis=1)


def training_matrix():
    x, y = [], []
    for identity in TRAIN:
        samples, valid, events = signals.stream(identity)
        if not valid.all():
            raise ValueError("training requires complete synthetic data")
        windows = np.lib.stride_tricks.sliding_window_view(
            samples[:, ELECTRODES], 250, axis=0
        )[::50]
        x.append(features(windows))
        # Estimate an evidenced state at a fixed causal lag. Issued commands are never backdated.
        y.extend(
            LABELS.index(signals.target_at(events, 1000 + i * 200 - 200))
            for i in range(len(windows))
        )
    return np.vstack(x), np.array(y)


@dataclass(frozen=True)
class Weights:
    original: object
    linear: object
    scaler: object
    net: object

    def stream(self, mode):
        if mode not in MODES:
            raise ValueError("unknown variant")
        return self.original if mode == "r4" else Online(self, mode)


def fit():
    x, y = training_matrix()
    linear = decoder.classifier(x, y)
    scaler = StandardScaler().fit(x)
    z = scaler.transform(x)
    net = MLPClassifier(hidden_layer_sizes=(32, 16), random_state=52, alpha=0.2)
    for _ in range(50):
        net.partial_fit(z, y, classes=np.arange(3))
    if not np.array_equal(net.classes_, np.arange(3)) or not np.array_equal(
        linear.classes_, net.classes_
    ):
        raise ValueError("class ordering")
    return Weights(decoder.train_sim(), linear, scaler, net)


class Online:
    """One instance per new stream. The sim32 wire identity denotes the synthetic R4 contract.
    Report the specific research estimator separately. Never accept live or recorded input.
    """

    method = "sim32"

    def __init__(self, weights, mode):
        self.weights = weights
        self.mode = mode
        self.reference = {}
        self.posterior = np.ones(3) / 3
        self.log = []

    def check(self, block):
        self.weights.original.check(block)

    def probabilities(self, vector):
        # Avoid per-frame sklearn dispatch. Agreement against both fitted pipelines is tested.
        if self.mode in ("spatial", "linear_filter"):
            scaler, logit = (
                self.weights.linear.steps[0][1],
                self.weights.linear.steps[1][1],
            )
            scores = (
                (vector - scaler.mean_) / scaler.scale_
            ) @ logit.coef_.T + logit.intercept_
        else:
            net = self.weights.net
            scaler = self.weights.scaler
            scores = (vector - scaler.mean_) / scaler.scale_
            for i, (w, b) in enumerate(zip(net.coefs_, net.intercepts_)):
                scores = scores @ w + b
                if i < len(net.coefs_) - 1:
                    scores = np.maximum(scores, 0.0)
        return softmax(scores)

    def vector(self, window):
        return features(window[ELECTRODES][None], self.reference)[0]

    def predict(self, window):
        vector = self.vector(window)
        raw = self.probabilities(vector)
        if self.mode in ("linear_filter", "filtered"):
            weighted = raw * (self.posterior @ TRANSITION)
            self.posterior = weighted / weighted.sum()
        else:
            self.posterior = raw
        i = int(self.posterior.argmax())
        self.log.append(
            (int(raw.argmax()), float(raw.max()), i, float(self.posterior[i]))
        )
        return LABELS[i], float(self.posterior[i])


def predict(weights, mode, samples, valid, chunk=100, session="offline"):
    """Use R4 checked blocks, decoder clock, rejection threshold and signal interlocks verbatim."""
    model = weights.stream(mode)
    blocks = sources.arrays(samples, valid, HZ, NAMES, "synthetic", size=chunk)
    packets = list(protocol.decode(blocks, "synthetic", model, session=session))
    if not packets or packets[-1]["command"] != "STOP":
        raise ValueError("unterminated")
    return packets, getattr(model, "log", [])
