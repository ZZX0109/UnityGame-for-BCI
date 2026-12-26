"""Ofner 2017. Selective reuse of r3/b-eeg-1710 aa6f04bc.
M1 from ofner.py, tangent from mi_validation.py. No cue scheduling in feed().
"""
import hashlib
import time
from dataclasses import dataclass

import mne
import numpy as np
from mne.decoding import CSP
from scipy.signal import butter, sosfilt
from sklearn.discriminant_analysis import LinearDiscriminantAnalysis
from sklearn.linear_model import LogisticRegression
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler

from . import ofner_gdf as gdf
from .ofner_gdf import ACTIONS, DESCRIPTION, EEG, FS
from .sources import gdf_signal
from .synthetic import CHANNELS_32, synthesize

TRAIN = tuple(range(1, 7))
THRESHOLD = .60
CLASSES = tuple(ACTIONS.values())
ATTRIBUTION = {
    "authors": "P. Ofner, A. Schwarz, J. Pereira, G. R. Müller-Putz (2017)",
    "data": "https://doi.org/10.5281/zenodo.834976",
    "description": DESCRIPTION,
    "license": "CC BY 4.0 https://creativecommons.org/licenses/by/4.0/",
    "changes": "Selected right-hand cues and EEG, filtered, epoched and classified.",
}


def fit(epochs, train):
    # Same CSP / shrinkage LDA settings as Tools/eeg_decode.py, with explicit
    # standardization of log powers fitted only on the training runs.
    x = np.concatenate([epochs[r].windows for r in train])
    y = np.array([CLASSES.index(t.action) for r in train for t in epochs[r].trials])
    counts = np.bincount(y, minlength=len(CLASSES))
    if not counts.all():
        raise ValueError("Training windows must include CLOSE, OPEN and REST")
    model = make_pipeline(
        CSP(n_components=6, reg="ledoit_wolf", log=True, norm_trace=False),
        StandardScaler(),
        LinearDiscriminantAnalysis(solver="lsqr", shrinkage="auto", priors=[1 / 3] * 3),
    )
    with mne.use_log_level("ERROR"):
        model.fit(x, y)
    return model, counts


def infer(model, windows):
    """Only the EEG tensor is passed to the classifier. No trial metadata."""
    started = time.perf_counter()
    scores = model.predict_proba(windows)
    seconds = time.perf_counter() - started
    if not np.isfinite(scores).all() or not ((scores >= 0) & (scores <= 1)).all():
        raise ValueError("Invalid class scores")
    best = scores.argmax(axis=1)
    decisions = [(CLASSES[model.classes_[j]], float(row[j]))
                 for j, row in zip(best, scores, strict=True)]
    return decisions, seconds


CENTRAL = "FC5 FC3 FC1 FCz FC2 FC4 FC6 C5 C3 C1 Cz C2 C4 C6 CP5 CP3 CP1 CPz CP2 CP4 CP6".split()
INDEX = [EEG.index(ch) for ch in CENTRAL]


def covariances(x):
    centered = x[:, INDEX, :]
    centered = centered - centered.mean(axis=2, keepdims=True)
    cov = centered @ centered.transpose(0, 2, 1)
    trace = np.trace(cov, axis1=1, axis2=2)
    if not np.isfinite(trace).all() or np.any(trace <= 0):
        raise ValueError("Invalid central-channel covariance")
    return 0.99 * cov / trace[:, None, None] + 0.01 * np.eye(len(INDEX)) / len(INDEX)


def spectral(matrix, function):
    values, axes = np.linalg.eigh(matrix)
    return (axes * function(values)[..., None, :]) @ axes.swapaxes(-1, -2)


def tangent_features(cov, whitening):
    tangent = spectral(whitening @ cov @ whitening.T, np.log)
    i, j = np.triu_indices(len(INDEX))
    return tangent[:, i, j] * np.where(i == j, 1, np.sqrt(2))


@dataclass(frozen=True)
class Model:
    method: str
    classifier: object
    whitening: np.ndarray | None = None
    native: str | None = None

    def check(self, b):
        synthetic = self.method == "sim32"
        names, hz = (CHANNELS_32, 250) if synthetic else (tuple(EEG), FS)
        if ((b.origin == "synthetic") != synthetic or b.names != names or b.hz != hz
                or (b.unit if b.unit.startswith("GDF:") else None) != self.native):
            raise ValueError("incompatible origin, montage, units or sample rate")

    def predict(self, window):
        if self.method == "M1":
            return infer(self.classifier, window[None])[0][0]
        if self.method == "tangent":
            features = tangent_features(covariances(window[None]), self.whitening)
        else:
            features = [sim_features(window)]
        scores = self.classifier.predict_proba(features)[0]
        j = scores.argmax()
        return str(self.classifier.classes_[j]), float(scores[j])


def classifier(x, y):
    return make_pipeline(StandardScaler(), LogisticRegression(
        C=.1, class_weight="balanced", max_iter=1000, random_state=42)).fit(x, y)


def fit_ofner(records, method="tangent", native=None):
    if set(records) != set(TRAIN):
        raise ValueError("only R01–06 training, all six required")
    if method == "M1":
        return Model(method, fit(records, TRAIN)[0], native=native)
    if method != "tangent":
        raise ValueError("unsupported Ofner recipe")
    x = np.concatenate([records[i].windows for i in TRAIN])
    y = [t.action for i in TRAIN for t in records[i].trials]
    if set(y) != set(CLASSES):
        raise ValueError("missing training class")
    cov = covariances(x)
    whitening = spectral(-.5 * spectral(cov, np.log).mean(axis=0), np.exp)
    return Model(method, classifier(tangent_features(cov, whitening), y), whitening, native)


def train(root, subject, method, evaluation=None):
    # Only this path sees annotations. Check file identity even across renamed GDFs.
    paths = gdf.discover(root, subject, "MI")
    records, seen, unit = {}, set(), None
    if evaluation:
        with evaluation.open("rb") as f:
            seen.add(hashlib.file_digest(f, "sha256").hexdigest())
    for run in TRAIN:
        path = paths[run]
        with path.open("rb") as f:
            digest = hashlib.file_digest(f, "sha256").hexdigest()
        if digest in seen:
            raise ValueError("duplicate training or evaluation recording")
        seen.add(digest)
        with mne.io.read_raw_gdf(path, preload=False, verbose="ERROR") as raw:
            x, u = gdf_signal(raw, path)
            if unit not in (None, u):
                raise ValueError("training units changed")
            unit = u
            events = gdf.cue_events(raw, set(raw.annotations.description))
            audit = {}
            records[run] = gdf.cut_run(x, events, run, audit)
            if (len(records[run].trials) != 18 or
                    np.any(np.ptp(x[:, :audit["usable_prefix_samples"]], axis=1) == 0)):
                raise ValueError("incomplete or flat training run")
    return fit_ofner(records, method, unit if unit.startswith("GDF:") else None)


def sim_features(window):
    # Synthetic-domain only. Measure rhythm amplitudes, never trial phase or labels.
    values = window[[CHANNELS_32.index(n) for n in ("C3", "C4", "Cz")]]
    centered = values - values.mean(axis=1, keepdims=True)
    basis = np.exp(2j*np.pi*np.outer(np.arange(values.shape[1])/250, [.8, 10., 20.]))
    return np.abs(centered @ basis).ravel()/values.shape[1]


def train_sim():
    x, y = [], []
    for seed in range(1000, 1012):
        data, _, training_events, _ = synthesize(48, 250, seed, 2, 50, 5, 0, 2, 2)
        for cue in training_events:
            start = round(cue.onset_s*250)
            for offset in (0, 125, 250):
                x.append(sim_features(data[start+offset:start+offset+250].T))
                y.append(cue.state)
    return Model("sim32", classifier(x, y))


class Decoder:
    """Streaming adaptation of signal_connector.Decoder. One instance per stream."""
    def __init__(self, model, hz):
        self.model = model
        self.length = hz if model.method == "sim32" else 2*hz
        self.sos = None if model.method == "sim32" else butter(
            4, [8., 30.], fs=FS, btype="bandpass", output="sos")
        self.zi = None if self.sos is None else np.zeros((len(self.sos), 61, 2))
        self.history = None

    def feed(self, samples, decide):
        part = np.ascontiguousarray(samples.T)
        if self.sos is not None:
            part, self.zi = sosfilt(self.sos, part-part.mean(axis=0, keepdims=True),
                                    axis=1, zi=self.zi)
        self.history = (part if self.history is None else
                        np.concatenate((self.history, part), axis=1))[:, -self.length:]
        if not decide or self.history.shape[1] < self.length:
            return None
        label, score = self.model.predict(self.history)
        if label not in CLASSES or not 0 <= score <= 1:
            raise ValueError("invalid prediction")
        return label, score
